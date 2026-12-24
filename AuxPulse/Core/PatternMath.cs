using AuxPulse.Data;

namespace AuxPulse.Core;

public static class PatternMath
{
    public static double Shape(PatternKind kind, double phase)
    {
        phase -= Math.Floor(phase);
        return kind switch
        {
            PatternKind.Steady => 1,
            PatternKind.Pulse => phase < 0.5 ? 1 : 0,
            PatternKind.Wave => 0.5 - (0.5 * Math.Cos(2 * Math.PI * phase)),
            PatternKind.Escalate => phase,
            PatternKind.Tease => Tease(phase),
            PatternKind.Heartbeat => Heartbeat(phase),
            _ => 0,
        };
    }

    public static double Level(PatternKind kind, double intensity, int periodMs, double elapsedMs)
    {
        if (elapsedMs < 0)
        {
            return 0;
        }

        var period = Bounds.ClampPeriod(periodMs);
        return Levels.Clamp01(Levels.Clamp01(intensity) * Shape(kind, elapsedMs / period));
    }

    private static double Tease(double phase)
    {
        if (phase < 0.7)
        {
            return 0.6 * (phase / 0.7);
        }

        return phase < 0.8 ? 1 : 0;
    }

    private static double Heartbeat(double phase)
    {
        if (phase < 0.1)
        {
            return 1;
        }

        if (phase < 0.2)
        {
            return 0.15;
        }

        return phase < 0.3 ? 0.75 : 0;
    }
}

public sealed class ActivePattern
{
    public ActivePattern(PatternSettings settings, DateTime startedAt, bool endless)
    {
        Kind = settings.Kind;
        Intensity = Levels.Clamp01(settings.Intensity);
        PeriodMs = Bounds.ClampPeriod(settings.PeriodMs);
        DurationMs = endless ? 0 : Bounds.ClampDuration(settings.DurationMs);
        StartedAt = startedAt;
    }

    public PatternKind Kind { get; }
    public double Intensity { get; }
    public int PeriodMs { get; }
    public int DurationMs { get; }
    public DateTime StartedAt { get; }
    public bool Endless => DurationMs == 0;

    public bool IsFinished(DateTime now)
    {
        return !Endless && (now - StartedAt).TotalMilliseconds >= DurationMs;
    }

    public double LevelAt(DateTime now)
    {
        if (IsFinished(now))
        {
            return 0;
        }

        var elapsed = (now - StartedAt).TotalMilliseconds;
        if (Kind == PatternKind.Escalate && !Endless)
        {
            return Levels.Clamp01(Intensity * Math.Min(1, elapsed / DurationMs));
        }

        return PatternMath.Level(Kind, Intensity, PeriodMs, elapsed);
    }
}
