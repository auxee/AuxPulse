using System.Text.RegularExpressions;
using AuxPulse.Data;

namespace AuxPulse.Core;

public sealed class RuleMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);
    private static readonly char[] KeywordSeparators = { ',', '|', '\n' };

    private readonly Dictionary<string, Regex?> regexCache = new(StringComparer.Ordinal);

    public static string? Validate(TriggerRule rule)
    {
        switch (rule.Source)
        {
            case TriggerSource.Chat when rule.MatchMode == MatchMode.Regex:
                if (string.IsNullOrWhiteSpace(rule.Text))
                {
                    return "Enter a regex pattern.";
                }

                try
                {
                    _ = new Regex(rule.Text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                    return null;
                }
                catch (ArgumentException exception)
                {
                    return $"Invalid regex: {exception.Message}";
                }

            case TriggerSource.Chat:
                return Keywords(rule.Text).Length == 0 ? "Enter at least one keyword." : null;
            case TriggerSource.Emote:
                return rule.EmoteIds.Count == 0 ? "Add at least one emote." : null;
            case TriggerSource.Slappy:
                return rule.SlappyKinds.Count == 0 ? "Pick at least one action." : null;
            default:
                return "Unknown source.";
        }
    }

    public static string[] Keywords(string text)
    {
        return text.Split(KeywordSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static bool DirectionMatches(Direction direction, bool fromSelf, bool toSelf)
    {
        return direction switch
        {
            Direction.Incoming => !fromSelf && toSelf,
            Direction.Outgoing => fromSelf,
            _ => true,
        };
    }

    public bool Matches(TriggerRule rule, ChatEvent chat)
    {
        if (!rule.Enabled || rule.Source != TriggerSource.Chat)
        {
            return false;
        }

        if (rule.ChatKinds.Count > 0 && !rule.ChatKinds.Contains(chat.ChatKind))
        {
            return false;
        }

        if (!DirectionMatches(rule.Direction, chat.FromSelf, true))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(rule.SenderFilter)
            && chat.Sender.IndexOf(rule.SenderFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        if (rule.MatchMode == MatchMode.Keyword)
        {
            var keywords = Keywords(rule.Text);
            return keywords.Length > 0 && keywords.Any(keyword => chat.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var regex = GetRegex(rule.Text);
        if (regex is null)
        {
            return false;
        }

        try
        {
            return regex.IsMatch(chat.Message);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public bool Matches(TriggerRule rule, EmoteEvent emote)
    {
        if (!rule.Enabled || rule.Source != TriggerSource.Emote)
        {
            return false;
        }

        if (!rule.EmoteIds.Contains(emote.EmoteId))
        {
            return false;
        }

        if (!emote.InstigatorIsSelf && !emote.TargetIsSelf)
        {
            return false;
        }

        return DirectionMatches(rule.Direction, emote.InstigatorIsSelf, emote.TargetIsSelf) && SenderOk(rule, emote.Instigator, emote.InstigatorIsSelf);
    }

    public bool Matches(TriggerRule rule, SlappyAction action)
    {
        if (!rule.Enabled || rule.Source != TriggerSource.Slappy)
        {
            return false;
        }

        if (!rule.SlappyKinds.Any(kind => string.Equals(kind, action.Kind, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(rule.SlappyPhase))
        {
            if (string.Equals(action.Phase, "stop", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        else if (!string.Equals(rule.SlappyPhase.Trim(), action.Phase, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!action.ActorIsSelf && !action.TargetIsSelf)
        {
            return false;
        }

        return DirectionMatches(rule.Direction, action.ActorIsSelf, action.TargetIsSelf) && SenderOk(rule, action.Actor, action.ActorIsSelf);
    }

    private static bool SenderOk(TriggerRule rule, string instigator, bool instigatorIsSelf)
    {
        if (string.IsNullOrWhiteSpace(rule.SenderFilter) || instigatorIsSelf)
        {
            return true;
        }

        return instigator.IndexOf(rule.SenderFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private Regex? GetRegex(string pattern)
    {
        if (regexCache.TryGetValue(pattern, out var cached))
        {
            return cached;
        }

        Regex? regex;
        try
        {
            regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException)
        {
            regex = null;
        }

        if (regexCache.Count > 256)
        {
            regexCache.Clear();
        }

        regexCache[pattern] = regex;
        return regex;
    }
}
