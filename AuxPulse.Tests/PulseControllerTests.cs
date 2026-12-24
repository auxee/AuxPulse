using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class PulseControllerTests
{
    private readonly FakeSettings settings = new();
    private readonly PulseController controller;
    private readonly ToyFeature toy = TestData.Vibe();

    public PulseControllerTests()
    {
        controller = new PulseController(settings, new ActivityLog());
    }

    private IReadOnlyList<ToyFeature> Toys => new[] { toy };

    private double Settle(DateTime at)
    {
        controller.Tick(Toys, at.AddMilliseconds(-200));
        controller.Tick(Toys, at.AddMilliseconds(-100));
        controller.Tick(Toys, at);
        return controller.LevelSnapshot()[toy.Key];
    }

    private void FireChat(DateTime at)
    {
        settings.RuleList.Clear();
        settings.RuleList.Add(TestData.ChatRule("pat"));
        controller.HandleChat(TestData.Chat("pat"), at);
    }

    [Fact]
    public void TriggerDrivesToy()
    {
        FireChat(TestData.T0);
        Assert.Equal(0.5, Settle(TestData.T0.AddMilliseconds(500)), 3);
        Assert.Equal(ControlOwner.Triggers, controller.Owner);
    }

    [Fact]
    public void GlobalAndDeviceCapsApply()
    {
        settings.Safety.GlobalCap = 0.4;
        controller.StartManual(1.0, null, null, TestData.T0);
        Assert.Equal(0.4, Settle(TestData.T0.AddMilliseconds(500)), 3);
        settings.Safety.DeviceCaps[toy.DeviceName] = 0.25;
        Assert.Equal(0.25, Settle(TestData.T0.AddMilliseconds(1000)), 3);
    }

    [Fact]
    public void PanicStopsEverythingAndBlocksManual()
    {
        controller.StartManual(0.8, null, null, TestData.T0);
        Settle(TestData.T0.AddMilliseconds(500));
        controller.Panic(TestData.T0.AddMilliseconds(600), "test");
        Assert.Null(controller.Manual);
        Assert.False(controller.StartManual(0.8, null, null, TestData.T0.AddMilliseconds(700)));
        Assert.Equal(0.0, Settle(TestData.T0.AddMilliseconds(900)));
        Assert.Equal(ControlOwner.Panic, controller.Owner);
    }

    [Fact]
    public void TriggersIgnoredDuringPanicUntilReset()
    {
        controller.Panic(TestData.T0, "test");
        FireChat(TestData.T0.AddMilliseconds(10));
        Assert.Empty(controller.Engine.Active);
        controller.ResetPanic(TestData.T0.AddMilliseconds(20));
        FireChat(TestData.T0.AddMilliseconds(30));
        Assert.Single(controller.Engine.Active);
    }

    [Fact]
    public void PauseHaltsOutput()
    {
        FireChat(TestData.T0);
        controller.SetPaused(true, TestData.T0.AddMilliseconds(10));
        Assert.Equal(0.0, Settle(TestData.T0.AddMilliseconds(500)));
        Assert.Equal(ControlOwner.Paused, controller.Owner);
    }

    [Fact]
    public void GameBlockAndFreezeSuspend()
    {
        controller.StartManual(0.5, null, null, TestData.T0);
        controller.SetGameBlock("Loading screen", TestData.T0.AddMilliseconds(10));
        Assert.Equal("Loading screen", controller.SuspendReason);
        Assert.Null(controller.Manual);
        Assert.Equal(0.0, Settle(TestData.T0.AddMilliseconds(500)));
        controller.SetFrozen(true, TestData.T0.AddMilliseconds(600));
        Assert.Equal(PulseController.FrozenReason, controller.SuspendReason);
        controller.SetFrozen(false, TestData.T0.AddMilliseconds(700));
        controller.SetGameBlock(null, TestData.T0.AddMilliseconds(700));
        Assert.Null(controller.SuspendReason);
        Assert.False(controller.Halted);
    }

    [Fact]
    public void ManualOverridesTriggers()
    {
        FireChat(TestData.T0);
        controller.StartManual(0.2, null, null, TestData.T0);
        Assert.Equal(0.2, Settle(TestData.T0.AddMilliseconds(500)), 3);
        Assert.Equal(ControlOwner.Manual, controller.Owner);
    }

    [Fact]
    public void ManualRouteSkipsOtherToys()
    {
        var route = new ToyRoute { AllToys = false };
        route.DeviceNames.Add("Other");
        controller.StartManual(0.7, null, route, TestData.T0);
        Assert.Equal(0.0, Settle(TestData.T0.AddMilliseconds(500)));
    }

    [Fact]
    public void RemoteIsCappedBySessionCap()
    {
        var now = Activate();
        SendControl(now, 1, new ControlBody { Level = 1.0 });
        Assert.Equal(0.6, Settle(now.AddMilliseconds(50)), 3);
        Assert.Equal(ControlOwner.Remote, controller.Owner);
    }

    [Fact]
    public void RemoteTakeoverSilencesTriggersOnlyWhenAllowed()
    {
        var now = Activate();
        FireChat(now);
        SendControl(now, 1, new ControlBody { Level = 0.1, Takeover = true });
        Assert.Equal(0.5, Settle(now.AddMilliseconds(50)), 3);

        settings.Remote.AllowTakeover = true;
        SendControl(now.AddMilliseconds(60), 2, new ControlBody { Level = 0.1, Takeover = true });
        Assert.Equal(0.1, Settle(now.AddMilliseconds(100)), 3);
    }

    [Fact]
    public void RemoteDropsToZeroWhenSignalStops()
    {
        var now = Activate();
        SendControl(now, 1, new ControlBody { Level = 0.5 });
        Assert.Equal(0.5, Settle(now.AddMilliseconds(50)), 3);
        Assert.Equal(0.0, Settle(now.AddMilliseconds(1000)));
    }

    [Fact]
    public void PanicEndsRemoteSessionAndReturnsSafeword()
    {
        var now = Activate();
        var envelope = controller.Panic(now, "key");
        Assert.NotNull(envelope);
        Assert.Equal(RemoteMessageType.Safeword, envelope!.Type);
        Assert.Equal(HostSessionState.Idle, controller.Remote.State);
        Assert.True(controller.Remote.IsBlocked(now.AddSeconds(1)));
    }

    [Fact]
    public void StopCommandsZeroEveryFeature()
    {
        var stroke = TestData.Stroke();
        controller.StartManual(0.5, null, null, TestData.T0);
        var commands = controller.StopCommands(new[] { toy, stroke });
        Assert.Equal(2, commands.Count);
        Assert.All(commands, command => Assert.Equal(0, command.Level));
        Assert.Null(controller.Manual);
        Assert.Equal(LinearStroker.ParkDurationMs, commands.Single(c => c.Feature == stroke).DurationMs);
    }

    [Fact]
    public void TriggersSwitchOffGlobally()
    {
        FireChat(TestData.T0);
        settings.TriggersEnabled = false;
        Assert.Equal(0.0, Settle(TestData.T0.AddMilliseconds(500)));
    }

    private DateTime Activate()
    {
        var now = TestData.T0;
        controller.WithLock(guard =>
        {
            var code = guard.IssueCode(now)!;
            guard.OnJoin(code, "Partner", now);
            return guard.Approve(now);
        });
        return now;
    }

    private void SendControl(DateTime now, long seq, ControlBody body)
    {
        var result = controller.WithLock(guard => guard.OnControl(new RemoteEnvelope
        {
            Type = RemoteMessageType.Control,
            Session = guard.SessionId,
            Seq = seq,
            SentAtMs = RemoteCodec.ToUnixMs(now),
            Control = body,
        }, now));
        Assert.Equal(ControlResult.Accepted, result);
    }
}
