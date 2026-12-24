using System.Threading;
using System.Threading.Tasks;
using AuxPulse.Core;
using AuxPulse.Data;
using Buttplug.Client;
using Buttplug.Core.Messages;

namespace AuxPulse.Services;

public enum LinkState
{
    Disconnected,
    Connecting,
    Connected,
}

public sealed class ButtplugLink : IAsyncDisposable
{
    public const string ClientName = "AuxPulse";

    private static readonly (OutputType Type, OutputKind Kind)[] KindMap =
    {
        (OutputType.Vibrate, OutputKind.Vibrate),
        (OutputType.Rotate, OutputKind.Rotate),
        (OutputType.Oscillate, OutputKind.Oscillate),
        (OutputType.Constrict, OutputKind.Constrict),
        (OutputType.HwPositionWithDuration, OutputKind.Position),
    };

    private readonly object gate = new();
    private ButtplugClient? client;
    private ToyFeature[] features = Array.Empty<ToyFeature>();
    private int lostFlag;

    public LinkState State { get; private set; } = LinkState.Disconnected;
    public bool Scanning { get; private set; }
    public string LastError { get; private set; } = string.Empty;
    public int DeviceCount { get; private set; }

    public IReadOnlyList<ToyFeature> Features
    {
        get
        {
            lock (gate)
            {
                return features;
            }
        }
    }

    public bool TakeLostFlag() => Interlocked.Exchange(ref lostFlag, 0) == 1;

    public async Task<bool> ConnectAsync(string address, CancellationToken token)
    {
        await DisconnectAsync().ConfigureAwait(false);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "ws" && uri.Scheme != "wss"))
        {
            LastError = "The address must start with ws:// or wss://";
            return false;
        }

        State = LinkState.Connecting;
        var fresh = new ButtplugClient(ClientName);
        fresh.DeviceAdded += OnDeviceChanged;
        fresh.DeviceRemoved += OnDeviceChanged;
        fresh.ServerDisconnect += OnServerDisconnect;
        fresh.ScanningFinished += OnScanningFinished;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await fresh.ConnectAsync(new ButtplugWebsocketConnector(uri), timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Detach(fresh);
            await SafeDispose(fresh).ConfigureAwait(false);
            State = LinkState.Disconnected;
            LastError = $"Could not reach Intiface Central: {exception.Message}";
            return false;
        }

        lock (gate)
        {
            client = fresh;
        }

        State = LinkState.Connected;
        LastError = string.Empty;
        Interlocked.Exchange(ref lostFlag, 0);
        RebuildFeatures();
        return true;
    }

    public async Task DisconnectAsync()
    {
        ButtplugClient? old;
        lock (gate)
        {
            old = client;
            client = null;
            features = Array.Empty<ToyFeature>();
            DeviceCount = 0;
        }

        Scanning = false;
        State = LinkState.Disconnected;
        if (old is null)
        {
            return;
        }

        Detach(old);
        try
        {
            if (old.Connected)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await old.StopAllDevicesAsync(timeout.Token).ConfigureAwait(false);
                await old.DisconnectAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
        }

        await SafeDispose(old).ConfigureAwait(false);
    }

    public async Task SetScanningAsync(bool scan, CancellationToken token)
    {
        var current = CurrentClient();
        if (current is null)
        {
            return;
        }

        try
        {
            if (scan)
            {
                await current.StartScanningAsync(token).ConfigureAwait(false);
            }
            else
            {
                await current.StopScanningAsync(token).ConfigureAwait(false);
            }

            Scanning = scan;
        }
        catch (Exception exception)
        {
            LastError = $"Scanning failed: {exception.Message}";
        }
    }

    public async Task StopAllAsync(CancellationToken token)
    {
        var current = CurrentClient();
        if (current is null)
        {
            return;
        }

        try
        {
            await current.StopAllDevicesAsync(token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LastError = $"Stop all failed: {exception.Message}";
        }
    }

    public async Task SendAsync(OutputCommand command, CancellationToken token)
    {
        var current = CurrentClient();
        if (current is null)
        {
            return;
        }

        var device = current.Devices.FirstOrDefault(d => d.Index == command.Feature.DeviceIndex);
        if (device is null || !device.Features.TryGetValue(command.Feature.FeatureIndex, out var feature))
        {
            return;
        }

        var level = Levels.Clamp01(command.Level);
        var output = command.Feature.Kind switch
        {
            OutputKind.Vibrate => DeviceOutput.Vibrate.Percent(level),
            OutputKind.Rotate => DeviceOutput.Rotate.Percent(level),
            OutputKind.Oscillate => DeviceOutput.Oscillate.Percent(level),
            OutputKind.Constrict => DeviceOutput.Constrict.Percent(level),
            OutputKind.Position => DeviceOutput.PositionWithDuration.Percent(level, Math.Max(50u, command.DurationMs)),
            _ => null,
        };

        if (output is null)
        {
            return;
        }

        try
        {
            await feature.RunOutputAsync(output, token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LastError = $"{command.Feature.DeviceName}: {exception.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }

    private ButtplugClient? CurrentClient()
    {
        lock (gate)
        {
            return client is { Connected: true } ? client : null;
        }
    }

    private void RebuildFeatures()
    {
        var current = CurrentClient();
        var list = new List<ToyFeature>();
        var deviceCount = 0;
        if (current is not null)
        {
            foreach (var device in current.Devices.OrderBy(d => d.Index))
            {
                deviceCount++;
                var name = string.IsNullOrWhiteSpace(device.DisplayName) ? device.Name : device.DisplayName;
                foreach (var pair in device.Features.OrderBy(p => p.Key))
                {
                    foreach (var (type, kind) in KindMap)
                    {
                        if (!pair.Value.HasOutput(type))
                        {
                            continue;
                        }

                        var steps = pair.Value.TryGetOutputRange(type, out _, out var max) && max > 0 ? max : 20;
                        var description = string.IsNullOrWhiteSpace(pair.Value.FeatureDescription) ? kind.ToString() : pair.Value.FeatureDescription;
                        list.Add(new ToyFeature(device.Index, name, pair.Key, kind, description, steps));
                    }
                }
            }
        }

        lock (gate)
        {
            features = list.ToArray();
            DeviceCount = deviceCount;
        }
    }

    private void OnDeviceChanged(object? sender, EventArgs args)
    {
        RebuildFeatures();
        Interlocked.Exchange(ref lostFlag, 1);
    }

    private void OnScanningFinished(object? sender, EventArgs args)
    {
        Scanning = false;
    }

    private void OnServerDisconnect(object? sender, EventArgs args)
    {
        lock (gate)
        {
            if (!ReferenceEquals(sender, client))
            {
                return;
            }

            client = null;
            features = Array.Empty<ToyFeature>();
            DeviceCount = 0;
        }

        Scanning = false;
        State = LinkState.Disconnected;
        LastError = "Intiface Central closed the connection";
        Interlocked.Exchange(ref lostFlag, 1);
        if (sender is ButtplugClient old)
        {
            Detach(old);
            _ = SafeDispose(old).AsTask();
        }
    }

    private void Detach(ButtplugClient target)
    {
        target.DeviceAdded -= OnDeviceChanged;
        target.DeviceRemoved -= OnDeviceChanged;
        target.ServerDisconnect -= OnServerDisconnect;
        target.ScanningFinished -= OnScanningFinished;
    }

    private static async ValueTask SafeDispose(ButtplugClient target)
    {
        try
        {
            await target.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }
}
