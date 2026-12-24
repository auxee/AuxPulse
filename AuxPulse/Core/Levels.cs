namespace AuxPulse.Core;

public static class Levels
{
    public const double Epsilon = 0.0005;

    public static double Clamp01(double value)
    {
        if (double.IsNaN(value))
        {
            return 0;
        }

        return Math.Clamp(value, 0, 1);
    }

    public static int ToSteps(double level, int stepCount)
    {
        if (stepCount <= 0)
        {
            return 0;
        }

        var clamped = Clamp01(level);
        var steps = (int)Math.Round(clamped * stepCount, MidpointRounding.AwayFromZero);
        if (steps == 0 && clamped > Epsilon)
        {
            steps = 1;
        }

        return steps;
    }

    public static double FromSteps(int steps, int stepCount)
    {
        return stepCount <= 0 ? 0 : Clamp01(steps / (double)stepCount);
    }
}

public static class Bounds
{
    public const int MinPatternMs = 100;
    public const int MaxPatternMs = 120_000;
    public const int MinPeriodMs = 100;
    public const int MaxPeriodMs = 20_000;
    public const int MaxCooldownMs = 600_000;
    public const int MinDeadManMs = 300;
    public const int MaxDeadManMs = 500;
    public const int MinSessionMinutes = 1;
    public const int MaxSessionMinutes = 240;
    public const int MinSafewordSeconds = 10;
    public const int MaxSafewordSeconds = 3600;
    public const double MinRamp = 0.25;
    public const double MaxRamp = 50;

    public static int ClampDuration(int value) => Math.Clamp(value, MinPatternMs, MaxPatternMs);

    public static int ClampPeriod(int value) => Math.Clamp(value, MinPeriodMs, MaxPeriodMs);

    public static int ClampCooldown(int value) => Math.Clamp(value, 0, MaxCooldownMs);

    public static int ClampDeadMan(int value) => Math.Clamp(value, MinDeadManMs, MaxDeadManMs);

    public static int ClampSessionMinutes(int value) => Math.Clamp(value, MinSessionMinutes, MaxSessionMinutes);

    public static int ClampSafeword(int value) => Math.Clamp(value, MinSafewordSeconds, MaxSafewordSeconds);

    public static double ClampRamp(double value) => double.IsNaN(value) ? MinRamp : Math.Clamp(value, MinRamp, MaxRamp);
}
