using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using AuxPulse.Core;
using Dalamud.Plugin.Services;

namespace AuxPulse.Services;

public sealed class PulseLoop : IDisposable
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(66);

    private readonly Configuration configuration;
    private readonly PulseController controller;
    private readonly ButtplugLink link;
    private readonly ActivityLog log;
    private readonly IPluginLog pluginLog;
    private readonly ConnectionBackoff backoff = new();
    private readonly ConcurrentQueue<Func<Task>> work = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    private volatile bool wantConnected;
    private volatile bool stopRequested;

    public PulseLoop(Configuration configuration, PulseController controller, ButtplugLink link, ActivityLog log, IPluginLog pluginLog)
    {
        this.configuration = configuration;
        this.controller = controller;
        this.link = link;
        this.log = log;
        this.pluginLog = pluginLog;
        wantConnected = configuration.AutoConnect && configuration.AdultConfirmed && configuration.SlappyToysOffConfirmed;
        Heartbeat.Beat(DateTime.UtcNow);
        loop = Task.Run(RunAsync);
    }

    public Heartbeat Heartbeat { get; } = new();
    public bool WantConnected => wantConnected;
    public DateTime NextRetryAt => backoff.NextAttemptAt;
    public int Failures => backoff.Failures;

    public void Connect()
    {
        wantConnected = true;
        backoff.Reset();
    }

    public void Disconnect()
    {
        wantConnected = false;
        work.Enqueue(async () =>
        {
            await link.DisconnectAsync().ConfigureAwait(false);
            controller.ForgetSent();
            log.Add(DateTime.UtcNow, "Disconnected from Intiface Central");
        });
    }

    public void Reconnect()
    {
        wantConnected = true;
        backoff.Reset();
        work.Enqueue(async () =>
        {
            await StopNowAsync().ConfigureAwait(false);
            await link.DisconnectAsync().ConfigureAwait(false);
            controller.ForgetSent();
        });
    }

    public void SetScanning(bool scan)
    {
        work.Enqueue(() => link.SetScanningAsync(scan, stop.Token));
    }

    public void StopAll()
    {
        stopRequested = true;
    }

    public void Dispose()
    {
        wantConnected = false;
        stop.Cancel();
        try
        {
            loop.Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception)
        {
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var features = link.Features;
            controller.StopCommands(features);
            link.StopAllAsync(timeout.Token).Wait(TimeSpan.FromSeconds(2));
            link.DisconnectAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception exception)
        {
            pluginLog.Warning(exception, "Stopping toys on unload failed");
        }

        stop.Dispose();
    }

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
            {
                try
                {
                    await TickAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    pluginLog.Error(exception, "Pulse loop tick failed");
                    await StopNowAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task TickAsync()
    {
        var now = DateTime.UtcNow;
        while (work.TryDequeue(out var item))
        {
            await item().ConfigureAwait(false);
        }

        if (stopRequested)
        {
            stopRequested = false;
            await StopNowAsync().ConfigureAwait(false);
        }

        if (link.TakeLostFlag())
        {
            controller.ForgetSent();
            if (link.State != LinkState.Connected)
            {
                log.Add(now, link.LastError.Length > 0 ? link.LastError : "Lost Intiface Central", true);
                backoff.Fail(now);
            }
        }

        if (link.State == LinkState.Disconnected && wantConnected && backoff.Due(now))
        {
            if (await link.ConnectAsync(configuration.IntifaceAddress, stop.Token).ConfigureAwait(false))
            {
                backoff.Reset();
                controller.ForgetSent();
                log.Add(now, $"Connected to Intiface Central with {link.DeviceCount} device(s)");
            }
            else
            {
                var wait = backoff.Fail(now);
                log.Add(now, $"{link.LastError}. Retrying in {wait.TotalSeconds:0}s", true);
            }
        }

        controller.SetFrozen(Heartbeat.IsStale(now), now);

        var features = link.Features;
        var commands = controller.Tick(features, now);
        if (link.State != LinkState.Connected)
        {
            return;
        }

        foreach (var command in commands)
        {
            await link.SendAsync(command, stop.Token).ConfigureAwait(false);
        }
    }

    private async Task StopNowAsync()
    {
        var features = link.Features;
        controller.StopCommands(features);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await link.StopAllAsync(timeout.Token).ConfigureAwait(false);
    }
}
