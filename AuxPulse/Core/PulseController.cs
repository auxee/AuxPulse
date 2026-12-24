using AuxPulse.Core.Remote;
using AuxPulse.Data;

namespace AuxPulse.Core;

public interface IPulseSettings
{
    IReadOnlyList<TriggerRule> Rules { get; }
    SafetySettings Safety { get; }
    RemoteSettings Remote { get; }
    bool TriggersEnabled { get; }
}

public sealed record ManualState(double Level, PatternKind? Pattern, DateTime StartedAt, ToyRoute Route)
{
    public double LevelAt(DateTime now)
    {
        if (Pattern is not { } pattern)
        {
            return Levels.Clamp01(Level);
        }

        return PatternMath.Level(pattern, Level, RemotePatterns.PeriodFor(pattern), (now - StartedAt).TotalMilliseconds);
    }
}

public sealed class PulseController
{
    public const string FrozenReason = "Game is not responding";

    private readonly object gate = new();
    private readonly IPulseSettings settings;
    private readonly ActivityLog log;
    private readonly RampLimiter ramp = new();
    private readonly OutputCoalescer coalescer = new();
    private readonly LinearStroker stroker = new();
    private Dictionary<FeatureKey, double> levels = new();
    private ManualState? manual;
    private string? gameBlock;
    private bool frozen;

    public PulseController(IPulseSettings settings, ActivityLog log)
    {
        this.settings = settings;
        this.log = log;
        Remote = new HostSessionGuard(() => settings.Remote);
    }

    public TriggerEngine Engine { get; } = new();
    public HostSessionGuard Remote { get; }
    public bool PanicEngaged { get; private set; }
    public string PanicReason { get; private set; } = string.Empty;
    public bool Paused { get; private set; }
    public string? SuspendReason { get; private set; }
    public ControlOwner Owner { get; private set; } = ControlOwner.Idle;
    public double PeakLevel { get; private set; }

    public bool Halted => PanicEngaged || Paused || SuspendReason is not null;

    public ManualState? Manual
    {
        get
        {
            lock (gate)
            {
                return manual;
            }
        }
    }

    public IReadOnlyDictionary<FeatureKey, double> LevelSnapshot()
    {
        lock (gate)
        {
            return new Dictionary<FeatureKey, double>(levels);
        }
    }

    public IReadOnlyList<TriggerRule> HandleChat(ChatEvent chat, DateTime now) => Handle(rules => Engine.Handle(rules, chat, now), now);

    public IReadOnlyList<TriggerRule> HandleEmote(EmoteEvent emote, DateTime now) => Handle(rules => Engine.Handle(rules, emote, now), now);

    public IReadOnlyList<TriggerRule> HandleSlappy(SlappyAction action, DateTime now) => Handle(rules => Engine.Handle(rules, action, now), now);

    public bool StartManual(double level, PatternKind? pattern, ToyRoute? route, DateTime now)
    {
        lock (gate)
        {
            if (PanicEngaged)
            {
                return false;
            }

            manual = new ManualState(Levels.Clamp01(level), pattern, now, route?.Clone() ?? new ToyRoute());
            return true;
        }
    }

    public void StopManual()
    {
        lock (gate)
        {
            manual = null;
        }
    }

    public RemoteEnvelope? Panic(DateTime now, string reason)
    {
        lock (gate)
        {
            PanicEngaged = true;
            PanicReason = reason;
            manual = null;
            Engine.Clear();
            ramp.Reset();
            var envelope = Remote.Safeword(now);
            log.Add(now, $"Panic stop: {reason}", true);
            return envelope;
        }
    }

    public void ResetPanic(DateTime now)
    {
        lock (gate)
        {
            if (!PanicEngaged)
            {
                return;
            }

            PanicEngaged = false;
            PanicReason = string.Empty;
            Engine.ResetCooldowns();
            log.Add(now, "Panic stop cleared");
        }
    }

    public void SetPaused(bool paused, DateTime now)
    {
        lock (gate)
        {
            if (Paused == paused)
            {
                return;
            }

            Paused = paused;
            if (paused)
            {
                Engine.Clear();
            }

            log.Add(now, paused ? "Paused all output" : "Resumed output");
        }
    }

    public void SetGameBlock(string? reason, DateTime now)
    {
        lock (gate)
        {
            gameBlock = reason;
            UpdateSuspend(now);
        }
    }

    public void SetFrozen(bool frozen, DateTime now)
    {
        lock (gate)
        {
            this.frozen = frozen;
            UpdateSuspend(now);
        }
    }

    public IReadOnlyList<OutputCommand> Tick(IReadOnlyList<ToyFeature> features, DateTime now)
    {
        lock (gate)
        {
            Remote.Tick(now);
            Engine.Prune(now);
            var safety = settings.Safety;
            var halted = Halted;
            var desire = halted || manual is not null ? null : Remote.Desire(now);
            var commands = new List<OutputCommand>();
            var next = new Dictionary<FeatureKey, double>();
            var anyTrigger = false;
            var peak = 0.0;

            foreach (var feature in features)
            {
                double target;
                if (halted)
                {
                    target = ramp.Apply(feature.Key, 0, now, safety.RampPerSecond);
                }
                else
                {
                    var trigger = settings.TriggersEnabled ? Engine.LevelFor(feature, now) : 0;
                    anyTrigger |= trigger > Levels.Epsilon;
                    double? manualLevel = manual is not null && Routing.Includes(manual.Route, feature) ? manual.LevelAt(now) : null;
                    var mix = Mixer.Mix(trigger, manualLevel, desire?.Level, desire?.Takeover ?? false, safety.MixMode);
                    var deviceCap = safety.DeviceCaps.TryGetValue(feature.DeviceName, out var cap) ? cap : 1;
                    var capped = Mixer.Cap(mix.Level, safety.GlobalCap, deviceCap);
                    var rate = mix.RemoteInvolved ? Math.Min(Bounds.ClampRamp(safety.RampPerSecond), Bounds.ClampRamp(settings.Remote.RampPerSecond)) : safety.RampPerSecond;
                    target = ramp.Apply(feature.Key, capped, now, rate);
                }

                next[feature.Key] = target;
                peak = Math.Max(peak, target);

                if (feature.Kind == OutputKind.Position)
                {
                    var stroke = stroker.Next(feature, target, now);
                    if (stroke is not null)
                    {
                        commands.Add(stroke);
                    }
                }
                else if (coalescer.ShouldSend(feature, target))
                {
                    commands.Add(new OutputCommand(feature, target, 0));
                }
            }

            levels = next;
            PeakLevel = peak;
            Owner = ResolveOwner(desire, anyTrigger);
            return commands;
        }
    }

    public IReadOnlyList<OutputCommand> StopCommands(IReadOnlyList<ToyFeature> features)
    {
        lock (gate)
        {
            manual = null;
            Engine.Clear();
            ramp.Reset();
            stroker.Reset();
            coalescer.MarkStopped(features);
            levels = features.ToDictionary(feature => feature.Key, _ => 0.0);
            PeakLevel = 0;
            return features.Select(feature => new OutputCommand(feature, 0, feature.Kind == OutputKind.Position ? LinearStroker.ParkDurationMs : 0)).ToList();
        }
    }

    public void ForgetSent()
    {
        lock (gate)
        {
            coalescer.Forget();
            stroker.Reset();
            ramp.Reset();
        }
    }

    public T WithLock<T>(Func<HostSessionGuard, T> action)
    {
        lock (gate)
        {
            return action(Remote);
        }
    }

    private void UpdateSuspend(DateTime now)
    {
        var reason = frozen ? FrozenReason : gameBlock;
        if (SuspendReason == reason)
        {
            return;
        }

        SuspendReason = reason;
        if (reason is not null)
        {
            Engine.Clear();
            manual = null;
            log.Add(now, $"Stopped: {reason}");
        }
    }

    private ControlOwner ResolveOwner(RemoteDesire? desire, bool anyTrigger)
    {
        if (PanicEngaged)
        {
            return ControlOwner.Panic;
        }

        if (SuspendReason is not null)
        {
            return ControlOwner.Suspended;
        }

        if (Paused)
        {
            return ControlOwner.Paused;
        }

        if (manual is not null)
        {
            return ControlOwner.Manual;
        }

        if (desire is not null)
        {
            return desire.Takeover || !anyTrigger ? ControlOwner.Remote : ControlOwner.RemoteAndTriggers;
        }

        return anyTrigger ? ControlOwner.Triggers : ControlOwner.Idle;
    }

    private IReadOnlyList<TriggerRule> Handle(Func<IReadOnlyList<TriggerRule>, IReadOnlyList<TriggerRule>> handler, DateTime now)
    {
        lock (gate)
        {
            if (Halted || !settings.TriggersEnabled)
            {
                return Array.Empty<TriggerRule>();
            }

            var fired = handler(settings.Rules);
            foreach (var rule in fired)
            {
                log.Add(now, $"Rule fired: {rule.Name}");
            }

            return fired;
        }
    }
}
