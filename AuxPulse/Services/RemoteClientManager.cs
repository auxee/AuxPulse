using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using AuxPulse.Core;
using AuxPulse.Core.Remote;
using Dalamud.Plugin.Services;

namespace AuxPulse.Services;

public enum RemoteRole
{
    None,
    Host,
    Partner,
}

public sealed class RemoteClientManager : IDisposable
{
    public static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan PadStatusInterval = TimeSpan.FromMilliseconds(150);

    private readonly Configuration configuration;
    private readonly PulseController controller;
    private readonly ButtplugLink link;
    private readonly ActivityLog activity;
    private readonly IPluginLog log;
    private readonly ConcurrentQueue<RemoteEnvelope> inbound = new();
    private Channel<string>? outbound;
    private ClientWebSocket? socket;
    private CancellationTokenSource? session;
    private DateTime nextStatus = DateTime.MinValue;
    private volatile bool connected;
    private int generation;
    private int droppedGeneration = -1;
    private volatile string status = "Not connected";

    public RemoteClientManager(Configuration configuration, PulseController controller, ButtplugLink link, ActivityLog activity, IPluginLog log)
    {
        this.configuration = configuration;
        this.controller = controller;
        this.link = link;
        this.activity = activity;
        this.log = log;
    }

    public PartnerRemote Partner { get; } = new();
    public RemoteRole Role { get; private set; }
    public bool Connected => connected;
    public string Status => status;

    public static string? ValidateRelay(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "No relay address is set yet.";
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return "The relay address is not a valid URL.";
        }

        if (uri.Scheme == "wss")
        {
            return null;
        }

        if (uri.Scheme == "ws" && uri.IsLoopback)
        {
            return null;
        }

        return "The relay must use wss:// (plain ws:// is only allowed on this PC for testing).";
    }

    public string? StartHosting(DateTime now)
    {
        var problem = ValidateRelay(configuration.Remote.RelayUrl);
        if (problem is not null)
        {
            return problem;
        }

        var code = controller.WithLock(guard => guard.IssueCode(now));
        if (code is null)
        {
            return controller.Remote.LastEvent;
        }

        Open(RemoteRole.Host, new RemoteEnvelope { Type = RemoteMessageType.Host, Code = code, SentAtMs = RemoteCodec.ToUnixMs(now) });
        activity.Add(now, "Waiting for a partner with a new pairing code");
        return null;
    }

    public string? Join(string code, string name, DateTime now)
    {
        var problem = ValidateRelay(configuration.Remote.RelayUrl);
        if (problem is not null)
        {
            return problem;
        }

        if (!PairingCode.IsWellFormed(code))
        {
            return $"The code has {PairingCode.Length} letters or digits.";
        }

        Open(RemoteRole.Partner, Partner.BuildJoin(code, name, now));
        return null;
    }

    public void Approve(DateTime now)
    {
        var envelope = controller.WithLock(guard => guard.Approve(now));
        if (envelope is null)
        {
            return;
        }

        envelope.Status = controller.WithLock(guard => guard.BuildStatus(0, now, controller.PanicEngaged, link.DeviceCount));
        Send(envelope);
        activity.Add(now, $"Approved {controller.Remote.PartnerName}");
    }

    public void Deny(DateTime now)
    {
        var envelope = controller.WithLock(guard => guard.Deny(now));
        if (envelope is not null)
        {
            Send(envelope);
        }

        Close("Declined");
    }

    public void EndSession(string reason, DateTime now)
    {
        if (Role == RemoteRole.Partner)
        {
            var leave = Partner.Leave(now);
            if (leave is not null)
            {
                Send(leave);
            }
        }
        else
        {
            var end = controller.WithLock(guard => guard.End(reason));
            if (end is not null)
            {
                end.SentAtMs = RemoteCodec.ToUnixMs(now);
                Send(end);
            }
        }

        activity.Add(now, $"Remote session ended: {reason}");
        _ = Task.Delay(300).ContinueWith(_ => Close(reason), TaskScheduler.Default);
    }

    public void SendSafeword(RemoteEnvelope? envelope)
    {
        if (envelope is not null)
        {
            Send(envelope);
        }

        _ = Task.Delay(300).ContinueWith(_ => Close("Safeword"), TaskScheduler.Default);
    }

    public void Update(DateTime now)
    {
        if (Role != RemoteRole.None && Volatile.Read(ref droppedGeneration) == Volatile.Read(ref generation))
        {
            Volatile.Write(ref droppedGeneration, -1);
            var reason = status.StartsWith("Relay error", StringComparison.Ordinal) ? status : "Relay connection closed";
            activity.Add(now, reason, true);
            Close(reason);
            return;
        }

        while (inbound.TryDequeue(out var envelope))
        {
            Dispatch(envelope, now);
        }

        if (Role == RemoteRole.Partner)
        {
            var control = Partner.NextControl(now);
            if (control is not null)
            {
                Send(control);
            }
        }
        else if (Role == RemoteRole.Host && controller.Remote.State == HostSessionState.Active && now >= nextStatus)
        {
            nextStatus = now + (controller.Remote.PartnerPadOpen ? PadStatusInterval : StatusInterval);
            var statusBody = controller.WithLock(guard => guard.BuildStatus(controller.PeakLevel, now, controller.PanicEngaged, link.DeviceCount));
            Send(new RemoteEnvelope { Type = RemoteMessageType.Status, Session = controller.Remote.SessionId, SentAtMs = RemoteCodec.ToUnixMs(now), Status = statusBody });
        }
        else if (Role == RemoteRole.Host && controller.Remote.State == HostSessionState.Idle && connected)
        {
            Close(controller.Remote.LastEvent.Length > 0 ? controller.Remote.LastEvent : "Session closed");
        }
    }

    public void Close(string reason)
    {
        var old = session;
        session = null;
        old?.Cancel();
        outbound?.Writer.TryComplete();
        outbound = null;
        var oldSocket = socket;
        socket = null;
        oldSocket?.Abort();
        oldSocket?.Dispose();
        connected = false;
        status = reason;
        if (Role == RemoteRole.Partner)
        {
            Partner.Disconnected(reason);
        }
        else if (Role == RemoteRole.Host)
        {
            controller.WithLock(guard => guard.End(reason));
        }

        Role = RemoteRole.None;
    }

    public void Dispose()
    {
        Close("Plugin unloaded");
    }

    private void Dispatch(RemoteEnvelope envelope, DateTime now)
    {
        if (Role == RemoteRole.Partner)
        {
            Partner.Apply(envelope, now);
            if (Partner.State == PartnerState.Ended)
            {
                Close(Partner.EndReason);
            }

            return;
        }

        if (Role != RemoteRole.Host)
        {
            return;
        }

        switch (envelope.Type)
        {
            case RemoteMessageType.Join:
                var result = controller.WithLock(guard => guard.OnJoin(envelope.Code, envelope.Name, now));
                if (result == JoinResult.Pending)
                {
                    Send(new RemoteEnvelope { Type = RemoteMessageType.JoinPending, SentAtMs = RemoteCodec.ToUnixMs(now) });
                    activity.Add(now, $"{controller.Remote.PartnerName} asks to connect");
                }
                else
                {
                    Send(new RemoteEnvelope { Type = RemoteMessageType.Denied, SentAtMs = RemoteCodec.ToUnixMs(now), Reason = result.ToString() });
                }

                break;
            case RemoteMessageType.Control:
                var control = controller.WithLock(guard => guard.OnControl(envelope, now));
                if (control is ControlResult.Expired or ControlResult.Blocked)
                {
                    Send(new RemoteEnvelope { Type = RemoteMessageType.End, Session = envelope.Session, SentAtMs = RemoteCodec.ToUnixMs(now), Reason = control.ToString() });
                }

                break;
            case RemoteMessageType.End:
                if (envelope.Session == controller.Remote.SessionId || controller.Remote.State == HostSessionState.PendingApproval)
                {
                    controller.WithLock(guard => guard.End("Partner left"));
                    activity.Add(now, "Partner left the session");
                }

                break;
            case RemoteMessageType.Ping:
                Send(new RemoteEnvelope { Type = RemoteMessageType.Pong, SentAtMs = RemoteCodec.ToUnixMs(now) });
                break;
        }
    }

    private void Open(RemoteRole role, RemoteEnvelope first)
    {
        Close("Reconnecting");
        Role = role;
        var cts = new CancellationTokenSource();
        session = cts;
        outbound = Channel.CreateBounded<string>(new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        outbound.Writer.TryWrite(RemoteCodec.Serialize(first));
        var url = configuration.Remote.RelayUrl.Trim();
        var channel = outbound;
        status = "Connecting to relay";
        var current = Interlocked.Increment(ref generation);
        _ = Task.Run(() => RunAsync(url, channel, current, cts.Token));
    }

    private void Send(RemoteEnvelope envelope)
    {
        outbound?.Writer.TryWrite(RemoteCodec.Serialize(envelope));
    }

    private async Task RunAsync(string url, Channel<string> channel, int runGeneration, CancellationToken token)
    {
        var client = new ClientWebSocket();
        socket = client;
        try
        {
            client.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await client.ConnectAsync(new Uri(url), timeout.Token).ConfigureAwait(false);
            }

            connected = true;
            status = "Connected to relay";
            var sender = SendLoopAsync(client, channel, token);
            await ReceiveLoopAsync(client, token).ConfigureAwait(false);
            await sender.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            status = $"Relay error: {exception.Message}";
            log.Warning(exception, "Remote relay connection failed");
        }
        finally
        {
            if (Volatile.Read(ref generation) == runGeneration)
            {
                connected = false;
                Volatile.Write(ref droppedGeneration, runGeneration);
            }
        }
    }

    private static async Task SendLoopAsync(ClientWebSocket client, Channel<string> channel, CancellationToken token)
    {
        try
        {
            await foreach (var message in channel.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (client.State != WebSocketState.Open)
                {
                    break;
                }

                var bytes = Encoding.UTF8.GetBytes(message);
                await client.SendAsync(bytes, WebSocketMessageType.Text, true, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket client, CancellationToken token)
    {
        var buffer = new byte[RemoteCodec.MaxMessageBytes];
        while (!token.IsCancellationRequested && client.State == WebSocketState.Open)
        {
            var count = 0;
            WebSocketReceiveResult result;
            do
            {
                if (count >= buffer.Length)
                {
                    await client.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Too big", token).ConfigureAwait(false);
                    return;
                }

                result = await client.ReceiveAsync(new ArraySegment<byte>(buffer, count, buffer.Length - count), token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                count += result.Count;
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text)
            {
                continue;
            }

            var envelope = RemoteCodec.Deserialize(Encoding.UTF8.GetString(buffer, 0, count));
            if (envelope is not null)
            {
                inbound.Enqueue(envelope);
            }
        }
    }
}
