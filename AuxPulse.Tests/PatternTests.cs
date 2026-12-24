using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class PatternTests
{
    [Theory]
    [InlineData(PatternKind.Steady, 0.0, 1.0)]
    [InlineData(PatternKind.Steady, 0.9, 1.0)]
    [InlineData(PatternKind.Pulse, 0.25, 1.0)]
    [InlineData(PatternKind.Pulse, 0.75, 0.0)]
    [InlineData(PatternKind.Wave, 0.0, 0.0)]
    [InlineData(PatternKind.Wave, 0.5, 1.0)]
    [InlineData(PatternKind.Escalate, 0.4, 0.4)]
    [InlineData(PatternKind.Tease, 0.35, 0.3)]
    [InlineData(PatternKind.Tease, 0.75, 1.0)]
    [InlineData(PatternKind.Tease, 0.9, 0.0)]
    [InlineData(PatternKind.Heartbeat, 0.05, 1.0)]
    [InlineData(PatternKind.Heartbeat, 0.15, 0.15)]
    [InlineData(PatternKind.Heartbeat, 0.25, 0.75)]
    [InlineData(PatternKind.Heartbeat, 0.5, 0.0)]
    public void ShapesMatchTheirDefinition(PatternKind kind, double phase, double expected)
    {
        Assert.Equal(expected, PatternMath.Shape(kind, phase), 3);
    }

    [Fact]
    public void ShapeWrapsPhase()
    {
        Assert.Equal(PatternMath.Shape(PatternKind.Pulse, 0.25), PatternMath.Shape(PatternKind.Pulse, 3.25));
    }

    [Fact]
    public void LevelScalesByIntensityAndClamps()
    {
        Assert.Equal(0.5, PatternMath.Level(PatternKind.Steady, 0.5, 1000, 10));
        Assert.Equal(1.0, PatternMath.Level(PatternKind.Steady, 7, 1000, 10));
        Assert.Equal(0.0, PatternMath.Level(PatternKind.Steady, 0.5, 1000, -5));
    }

    [Fact]
    public void FinitePatternEnds()
    {
        var pattern = new ActivePattern(new PatternSettings { Kind = PatternKind.Steady, Intensity = 0.8, DurationMs = 1000 }, TestData.T0, false);
        Assert.Equal(0.8, pattern.LevelAt(TestData.T0.AddMilliseconds(999)), 3);
        Assert.True(pattern.IsFinished(TestData.T0.AddMilliseconds(1000)));
        Assert.Equal(0.0, pattern.LevelAt(TestData.T0.AddMilliseconds(1000)));
    }

    [Fact]
    public void EndlessPatternNeverEnds()
    {
        var pattern = new ActivePattern(new PatternSettings { Kind = PatternKind.Steady, Intensity = 0.3, DurationMs = 1000 }, TestData.T0, true);
        Assert.True(pattern.Endless);
        Assert.False(pattern.IsFinished(TestData.T0.AddHours(5)));
    }

    [Fact]
    public void FiniteEscalateRampsOverWholeDuration()
    {
        var pattern = new ActivePattern(new PatternSettings { Kind = PatternKind.Escalate, Intensity = 1.0, DurationMs = 4000, PeriodMs = 500 }, TestData.T0, false);
        Assert.Equal(0.5, pattern.LevelAt(TestData.T0.AddMilliseconds(2000)), 3);
    }

    [Fact]
    public void SettingsAreClampedIntoBounds()
    {
        var pattern = new ActivePattern(new PatternSettings { Kind = PatternKind.Pulse, Intensity = 2, DurationMs = 5, PeriodMs = 999999 }, TestData.T0, false);
        Assert.Equal(1.0, pattern.Intensity);
        Assert.Equal(Bounds.MinPatternMs, pattern.DurationMs);
        Assert.Equal(Bounds.MaxPeriodMs, pattern.PeriodMs);
    }

    [Theory]
    [InlineData(0.0, 20, 0)]
    [InlineData(0.0001, 20, 0)]
    [InlineData(0.01, 20, 1)]
    [InlineData(0.5, 20, 10)]
    [InlineData(1.0, 20, 20)]
    [InlineData(double.NaN, 20, 0)]
    public void StepsRoundAndKeepTinyLevelsAlive(double level, int steps, int expected)
    {
        Assert.Equal(expected, Levels.ToSteps(level, steps));
    }

    [Fact]
    public void BoundsClampValues()
    {
        Assert.Equal(300, Bounds.ClampDeadMan(10));
        Assert.Equal(500, Bounds.ClampDeadMan(9999));
        Assert.Equal(Bounds.MinRamp, Bounds.ClampRamp(double.NaN));
        Assert.Equal(240, Bounds.ClampSessionMinutes(1000));
    }
}
