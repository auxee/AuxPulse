using AuxPulse.Data;

namespace AuxPulse.Core;

public enum ControlOwner
{
    Idle,
    Panic,
    Suspended,
    Paused,
    Manual,
    Remote,
    RemoteAndTriggers,
    Triggers,
}

public readonly record struct MixResult(double Level, ControlOwner Owner, bool RemoteInvolved);

public static class Mixer
{
    public static MixResult Mix(double trigger, double? manual, double? remote, bool remoteTakeover, MixMode mode)
    {
        if (manual is { } manualLevel)
        {
            return new MixResult(Levels.Clamp01(manualLevel), ControlOwner.Manual, false);
        }

        trigger = Levels.Clamp01(trigger);
        if (remote is { } remoteLevel)
        {
            remoteLevel = Levels.Clamp01(remoteLevel);
            if (remoteTakeover)
            {
                return new MixResult(remoteLevel, ControlOwner.Remote, true);
            }

            var combined = mode == MixMode.Add ? Levels.Clamp01(remoteLevel + trigger) : Math.Max(remoteLevel, trigger);
            return new MixResult(combined, trigger > Levels.Epsilon ? ControlOwner.RemoteAndTriggers : ControlOwner.Remote, true);
        }

        return new MixResult(trigger, trigger > Levels.Epsilon ? ControlOwner.Triggers : ControlOwner.Idle, false);
    }

    public static double Cap(double level, double globalCap, double deviceCap)
    {
        return Math.Min(Levels.Clamp01(level), Math.Min(Levels.Clamp01(globalCap), Levels.Clamp01(deviceCap)));
    }
}

public sealed class RampLimiter
{
    private readonly Dictionary<FeatureKey, (double Level, DateTime At)> last = new();

    public double Apply(FeatureKey key, double target, DateTime now, double ratePerSecond)
    {
        target = Levels.Clamp01(target);
        if (!last.TryGetValue(key, out var previous))
        {
            previous = (0, now);
        }

        double result;
        if (target <= previous.Level)
        {
            result = target;
        }
        else
        {
            var seconds = Math.Clamp((now - previous.At).TotalSeconds, 0, 0.25);
            var step = Bounds.ClampRamp(ratePerSecond) * seconds;
            result = Math.Min(target, previous.Level + step);
        }

        last[key] = (result, now);
        return result;
    }

    public void Reset()
    {
        last.Clear();
    }
}

public sealed class OutputCoalescer
{
    private readonly Dictionary<FeatureKey, int> sent = new();

    public bool ShouldSend(ToyFeature feature, double level)
    {
        var steps = Levels.ToSteps(level, Math.Max(1, feature.StepCount));
        if (sent.TryGetValue(feature.Key, out var previous) && previous == steps)
        {
            return false;
        }

        sent[feature.Key] = steps;
        return true;
    }

    public bool AnyActive => sent.Values.Any(steps => steps > 0);

    public void Forget()
    {
        sent.Clear();
    }

    public void MarkStopped(IEnumerable<ToyFeature> features)
    {
        foreach (var feature in features)
        {
            sent[feature.Key] = 0;
        }
    }
}

public sealed class LinearStroker
{
    public const uint ParkDurationMs = 500;

    private readonly Dictionary<FeatureKey, (DateTime NextAt, bool AtTop, bool Parked)> state = new();

    public static uint StrokeDuration(double level)
    {
        return (uint)Math.Round(1000 - (800 * Levels.Clamp01(level)));
    }

    public OutputCommand? Next(ToyFeature feature, double level, DateTime now)
    {
        level = Levels.Clamp01(level);
        state.TryGetValue(feature.Key, out var current);
        if (!state.ContainsKey(feature.Key))
        {
            current = (DateTime.MinValue, false, true);
        }

        if (level <= Levels.Epsilon)
        {
            if (current.Parked)
            {
                return null;
            }

            state[feature.Key] = (DateTime.MinValue, false, true);
            return new OutputCommand(feature, 0, ParkDurationMs);
        }

        if (!current.Parked && now < current.NextAt)
        {
            return null;
        }

        var duration = StrokeDuration(level);
        var goingUp = current.Parked || !current.AtTop;
        state[feature.Key] = (now.AddMilliseconds(duration), goingUp, false);
        return new OutputCommand(feature, goingUp ? level : 0, duration);
    }

    public void Reset()
    {
        state.Clear();
    }
}
