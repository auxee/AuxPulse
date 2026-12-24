using AuxPulse.Core.Remote;

namespace AuxPulse.Tests;

public class PadHistoryTests
{
    private readonly DateTime now = TestData.T0;

    [Fact]
    public void SamplesCloserThanTheSpacingAreSkipped()
    {
        var history = new PadHistory(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(100));
        history.Add(now, 0.1, 0.2);
        history.Add(now.AddMilliseconds(50), 0.3, 0.4);
        history.Add(now.AddMilliseconds(100), 0.5, 0.6);
        Assert.Equal(2, history.Samples.Count);
        Assert.Equal(0.5, history.Samples[^1].First, 6);
    }

    [Fact]
    public void OldSamplesFallOff()
    {
        var history = new PadHistory(TimeSpan.FromSeconds(1), TimeSpan.Zero);
        history.Add(now, 0.1, 0.1);
        history.Add(now.AddMilliseconds(500), 0.2, 0.2);
        history.Add(now.AddMilliseconds(1200), 0.3, 0.3);
        Assert.Equal(2, history.Samples.Count);
        Assert.Equal(0.2, history.Samples[0].First, 6);
    }

    [Fact]
    public void ValuesAreClamped()
    {
        var history = new PadHistory(TimeSpan.FromSeconds(1), TimeSpan.Zero);
        history.Add(now, 2, double.NaN);
        Assert.Equal(1, history.Samples[0].First);
        Assert.Equal(0, history.Samples[0].Second);
    }
}
