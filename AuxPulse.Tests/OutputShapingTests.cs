using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class OutputShapingTests
{
    [Fact]
    public void ManualAlwaysWins()
    {
        var mix = Mixer.Mix(0.9, 0.2, 0.8, true, MixMode.Highest);
        Assert.Equal(0.2, mix.Level);
        Assert.Equal(ControlOwner.Manual, mix.Owner);
        Assert.False(mix.RemoteInvolved);
    }

    [Fact]
    public void TakeoverIgnoresTriggers()
    {
        var mix = Mixer.Mix(0.9, null, 0.3, true, MixMode.Highest);
        Assert.Equal(0.3, mix.Level);
        Assert.Equal(ControlOwner.Remote, mix.Owner);
    }

    [Fact]
    public void RemoteAndTriggersCombine()
    {
        Assert.Equal(0.6, Mixer.Mix(0.6, null, 0.3, false, MixMode.Highest).Level, 6);
        Assert.Equal(0.9, Mixer.Mix(0.6, null, 0.3, false, MixMode.Add).Level, 6);
        Assert.Equal(1.0, Mixer.Mix(0.8, null, 0.8, false, MixMode.Add).Level, 6);
        Assert.Equal(ControlOwner.RemoteAndTriggers, Mixer.Mix(0.6, null, 0.3, false, MixMode.Highest).Owner);
    }

    [Fact]
    public void NothingMeansIdle()
    {
        var mix = Mixer.Mix(0, null, null, false, MixMode.Highest);
        Assert.Equal(ControlOwner.Idle, mix.Owner);
        Assert.Equal(0, mix.Level);
    }

    [Fact]
    public void CapUsesTheLowestLimit()
    {
        Assert.Equal(0.4, Mixer.Cap(0.9, 0.4, 0.7));
        Assert.Equal(0.3, Mixer.Cap(0.9, 0.8, 0.3));
        Assert.Equal(0.2, Mixer.Cap(0.2, 0.8, 0.3));
    }

    [Fact]
    public void RampLimitsRisesButDropsInstantly()
    {
        var ramp = new RampLimiter();
        var key = TestData.Vibe().Key;
        Assert.Equal(0, ramp.Apply(key, 1, TestData.T0, 2));
        Assert.Equal(0.2, ramp.Apply(key, 1, TestData.T0.AddMilliseconds(100), 2), 6);
        Assert.Equal(0.4, ramp.Apply(key, 1, TestData.T0.AddMilliseconds(200), 2), 6);
        Assert.Equal(0.1, ramp.Apply(key, 0.1, TestData.T0.AddMilliseconds(210), 2), 6);
    }

    [Fact]
    public void RampStepIsBoundedAfterLongGaps()
    {
        var ramp = new RampLimiter();
        var key = TestData.Vibe().Key;
        ramp.Apply(key, 0, TestData.T0, 2);
        Assert.Equal(0.5, ramp.Apply(key, 1, TestData.T0.AddSeconds(30), 2), 6);
    }

    [Fact]
    public void CoalescerOnlySendsStepChanges()
    {
        var coalescer = new OutputCoalescer();
        var toy = TestData.Vibe(steps: 10);
        Assert.True(coalescer.ShouldSend(toy, 0.5));
        Assert.False(coalescer.ShouldSend(toy, 0.52));
        Assert.True(coalescer.ShouldSend(toy, 0.6));
        Assert.True(coalescer.AnyActive);
        coalescer.MarkStopped(new[] { toy });
        Assert.False(coalescer.AnyActive);
        coalescer.Forget();
        Assert.True(coalescer.ShouldSend(toy, 0));
    }

    [Fact]
    public void StrokerAlternatesAndParks()
    {
        var stroker = new LinearStroker();
        var toy = TestData.Stroke();
        var first = stroker.Next(toy, 0.5, TestData.T0);
        Assert.NotNull(first);
        Assert.Equal(0.5, first!.Level);
        Assert.Equal(LinearStroker.StrokeDuration(0.5), first.DurationMs);
        Assert.Null(stroker.Next(toy, 0.5, TestData.T0.AddMilliseconds(100)));
        var second = stroker.Next(toy, 0.5, TestData.T0.AddMilliseconds(first.DurationMs));
        Assert.Equal(0, second!.Level);
        var park = stroker.Next(toy, 0, TestData.T0.AddSeconds(5));
        Assert.Equal(LinearStroker.ParkDurationMs, park!.DurationMs);
        Assert.Null(stroker.Next(toy, 0, TestData.T0.AddSeconds(6)));
    }

    [Fact]
    public void StrokeGetsFasterWithLevel()
    {
        Assert.True(LinearStroker.StrokeDuration(1) < LinearStroker.StrokeDuration(0.2));
        Assert.Equal(200u, LinearStroker.StrokeDuration(1));
    }

    [Fact]
    public void BackoffGrowsAndCaps()
    {
        var backoff = new ConnectionBackoff();
        Assert.True(backoff.Due(TestData.T0));
        Assert.Equal(TimeSpan.FromSeconds(5), backoff.Fail(TestData.T0));
        Assert.Equal(TimeSpan.FromSeconds(10), backoff.Fail(TestData.T0));
        Assert.Equal(TimeSpan.FromSeconds(20), backoff.Fail(TestData.T0));
        Assert.Equal(TimeSpan.FromSeconds(30), backoff.Fail(TestData.T0));
        Assert.Equal(TimeSpan.FromSeconds(30), backoff.Fail(TestData.T0));
        Assert.False(backoff.Due(TestData.T0.AddSeconds(29)));
        backoff.Reset();
        Assert.Equal(0, backoff.Failures);
        Assert.True(backoff.Due(TestData.T0));
    }

    [Fact]
    public void HeartbeatGoesStale()
    {
        var heartbeat = new Heartbeat();
        heartbeat.Beat(TestData.T0);
        Assert.False(heartbeat.IsStale(TestData.T0.AddMilliseconds(1000)));
        Assert.True(heartbeat.IsStale(TestData.T0.AddMilliseconds(2000)));
    }

    [Fact]
    public void ActivityLogKeepsNewestFirstAndCaps()
    {
        var log = new ActivityLog();
        for (var i = 0; i < ActivityLog.Capacity + 5; i++)
        {
            log.Add(TestData.T0.AddSeconds(i), $"entry {i}");
        }

        var entries = log.Snapshot();
        Assert.Equal(ActivityLog.Capacity, entries.Count);
        Assert.Equal($"entry {ActivityLog.Capacity + 4}", entries[0].Text);
    }
}
