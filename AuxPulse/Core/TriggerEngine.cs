using AuxPulse.Data;

namespace AuxPulse.Core;

public sealed record TriggerEffect(Guid RuleId, string RuleName, int Priority, ActivePattern Pattern, ToyRoute Route, long Order);

public sealed class TriggerEngine
{
    public const int MaxActiveEffects = 16;

    private readonly RuleMatcher matcher = new();
    private readonly Dictionary<Guid, DateTime> lastFired = new();
    private readonly List<TriggerEffect> active = new();
    private long order;

    public IReadOnlyList<TriggerEffect> Active => active;

    public IReadOnlyList<TriggerRule> Handle(IReadOnlyList<TriggerRule> rules, ChatEvent chat, DateTime now)
    {
        return Fire(rules.Where(rule => matcher.Matches(rule, chat)), now);
    }

    public IReadOnlyList<TriggerRule> Handle(IReadOnlyList<TriggerRule> rules, EmoteEvent emote, DateTime now)
    {
        return Fire(rules.Where(rule => matcher.Matches(rule, emote)), now);
    }

    public IReadOnlyList<TriggerRule> Handle(IReadOnlyList<TriggerRule> rules, SlappyAction action, DateTime now)
    {
        return Fire(rules.Where(rule => matcher.Matches(rule, action)), now);
    }

    public bool IsCoolingDown(TriggerRule rule, DateTime now)
    {
        return lastFired.TryGetValue(rule.Id, out var last) && (now - last).TotalMilliseconds < Bounds.ClampCooldown(rule.CooldownMs);
    }

    public void Prune(DateTime now)
    {
        active.RemoveAll(effect => effect.Pattern.IsFinished(now));
    }

    public double LevelFor(ToyFeature feature, DateTime now)
    {
        var best = 0.0;
        var bestPriority = int.MinValue;
        foreach (var effect in active)
        {
            if (effect.Pattern.IsFinished(now) || !Routing.Includes(effect.Route, feature))
            {
                continue;
            }

            var level = effect.Pattern.LevelAt(now);
            if (effect.Priority > bestPriority)
            {
                bestPriority = effect.Priority;
                best = level;
            }
            else if (effect.Priority == bestPriority)
            {
                best = Math.Max(best, level);
            }
        }

        return Levels.Clamp01(best);
    }

    public void Clear()
    {
        active.Clear();
    }

    public void ResetCooldowns()
    {
        lastFired.Clear();
    }

    private List<TriggerRule> Fire(IEnumerable<TriggerRule> matches, DateTime now)
    {
        var fired = new List<TriggerRule>();
        foreach (var rule in matches)
        {
            if (IsCoolingDown(rule, now))
            {
                continue;
            }

            lastFired[rule.Id] = now;
            active.RemoveAll(effect => effect.RuleId == rule.Id);
            active.Add(new TriggerEffect(rule.Id, rule.Name, rule.Priority, new ActivePattern(rule.Pattern, now, false), rule.Route.Clone(), order++));
            fired.Add(rule);
        }

        while (active.Count > MaxActiveEffects)
        {
            var oldest = active.MinBy(effect => effect.Order);
            if (oldest is null)
            {
                break;
            }

            active.Remove(oldest);
        }

        return fired;
    }
}
