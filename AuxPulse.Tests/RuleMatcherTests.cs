using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class RuleMatcherTests
{
    private readonly RuleMatcher matcher = new();

    [Fact]
    public void KeywordMatchesAnyListedWordIgnoringCase()
    {
        var rule = TestData.ChatRule("pat, boop | poke");
        Assert.True(matcher.Matches(rule, TestData.Chat("She gives you a BOOP")));
        Assert.False(matcher.Matches(rule, TestData.Chat("hello there")));
    }

    [Fact]
    public void EmptyKeywordsNeverMatch()
    {
        Assert.False(matcher.Matches(TestData.ChatRule(" , | "), TestData.Chat("anything")));
    }

    [Fact]
    public void RegexMatches()
    {
        var rule = TestData.ChatRule(@"\bpat(s|ted)?\b", MatchMode.Regex);
        Assert.True(matcher.Matches(rule, TestData.Chat("He patted you")));
        Assert.False(matcher.Matches(rule, TestData.Chat("patio")));
    }

    [Fact]
    public void InvalidRegexNeverMatchesAndFailsValidation()
    {
        var rule = TestData.ChatRule("(unclosed", MatchMode.Regex);
        Assert.False(matcher.Matches(rule, TestData.Chat("(unclosed")));
        Assert.NotNull(RuleMatcher.Validate(rule));
    }

    [Fact]
    public void DisabledRuleNeverMatches()
    {
        var rule = TestData.ChatRule("pat");
        rule.Enabled = false;
        Assert.False(matcher.Matches(rule, TestData.Chat("pat")));
    }

    [Fact]
    public void ChatDirectionFilters()
    {
        var incoming = TestData.ChatRule("pat");
        incoming.Direction = Direction.Incoming;
        var outgoing = TestData.ChatRule("pat");
        outgoing.Direction = Direction.Outgoing;

        Assert.True(matcher.Matches(incoming, TestData.Chat("pat", fromSelf: false)));
        Assert.False(matcher.Matches(incoming, TestData.Chat("pat", fromSelf: true)));
        Assert.True(matcher.Matches(outgoing, TestData.Chat("pat", fromSelf: true)));
        Assert.False(matcher.Matches(outgoing, TestData.Chat("pat", fromSelf: false)));
    }

    [Fact]
    public void SenderAndChannelFilters()
    {
        var rule = TestData.ChatRule("pat");
        rule.SenderFilter = "alice";
        rule.ChatKinds.Add(14);
        Assert.True(matcher.Matches(rule, TestData.Chat("pat", "Alice Example", kind: 14)));
        Assert.False(matcher.Matches(rule, TestData.Chat("pat", "Bob Example", kind: 14)));
        Assert.False(matcher.Matches(rule, TestData.Chat("pat", "Alice Example", kind: 10)));
    }

    [Fact]
    public void EmoteMustInvolveSelf()
    {
        var rule = TestData.EmoteRule(112);
        Assert.True(matcher.Matches(rule, new EmoteEvent(112, "Alice", "Me", false, true)));
        Assert.True(matcher.Matches(rule, new EmoteEvent(112, "Me", "Alice", true, false)));
        Assert.False(matcher.Matches(rule, new EmoteEvent(112, "Alice", "Bob", false, false)));
        Assert.False(matcher.Matches(rule, new EmoteEvent(113, "Alice", "Me", false, true)));
    }

    [Fact]
    public void EmoteDirection()
    {
        var incoming = TestData.EmoteRule(112, Direction.Incoming);
        Assert.True(matcher.Matches(incoming, new EmoteEvent(112, "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(incoming, new EmoteEvent(112, "Me", "Alice", true, false)));
        Assert.False(matcher.Matches(incoming, new EmoteEvent(112, "Me", "Me", true, true)));
    }

    [Fact]
    public void EmoteSenderFilterIgnoredForOwnEmotes()
    {
        var rule = TestData.EmoteRule(112);
        rule.SenderFilter = "alice";
        Assert.True(matcher.Matches(rule, new EmoteEvent(112, "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new EmoteEvent(112, "Bob", "Me", false, true)));
        Assert.True(matcher.Matches(rule, new EmoteEvent(112, "Me", "Bob", true, false)));
    }

    [Fact]
    public void SlappyKindPhaseAndSelf()
    {
        var rule = TestData.SlappyRule("slap", "start");
        Assert.True(matcher.Matches(rule, new SlappyAction(1, "SLAP", "start", "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new SlappyAction(2, "slap", "stop", "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new SlappyAction(3, "kiss", "start", "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new SlappyAction(4, "slap", "start", "Alice", "Bob", false, false)));
    }

    [Fact]
    public void SlappyKissStartFiresOnceWithDefaultPhase()
    {
        var rule = TestData.SlappyRule("kiss");
        Assert.True(matcher.Matches(rule, new SlappyAction(1, "kiss", "start", "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new SlappyAction(2, "kiss", "stop", "Alice", "Me", false, true)));
        Assert.False(matcher.Matches(rule, new SlappyAction(3, "dps", "tick", "Me", "Alice", true, false)));
        Assert.True(matcher.Matches(TestData.SlappyRule("kiss", "stop"), new SlappyAction(4, "kiss", "stop", "Me", "Alice", true, false)));
    }

    [Fact]
    public void ValidationExplainsMissingSetup()
    {
        Assert.NotNull(RuleMatcher.Validate(TestData.ChatRule("")));
        Assert.Null(RuleMatcher.Validate(TestData.ChatRule("pat")));
        Assert.NotNull(RuleMatcher.Validate(new TriggerRule { Source = TriggerSource.Emote }));
        Assert.NotNull(RuleMatcher.Validate(new TriggerRule { Source = TriggerSource.Slappy }));
        Assert.Null(RuleMatcher.Validate(TestData.SlappyRule("hug")));
    }
}
