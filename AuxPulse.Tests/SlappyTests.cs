using AuxPulse.Core.Slappy;

namespace AuxPulse.Tests;

public class SlappyTests
{
    private sealed class FakeBridge : ISlappyBridge
    {
        public bool Available { get; set; } = true;

        public string? Json { get; set; }

        public bool Throw { get; set; }

        public bool IsAvailable() => Throw ? throw new InvalidOperationException() : Available;

        public string? Poll(long sinceSeq) => Json;
    }

    private static string Event(long seq, string kind, string actor, string target, string phase = "start")
        => $"{{\"seq\":{seq},\"time\":1,\"kind\":\"{kind}\",\"phase\":\"{phase}\",\"actor\":\"{actor}\",\"target\":\"{target}\",\"zone\":\"z\"}}";

    [Fact]
    public void SlappyFeedFormatIsUnderstood()
    {
        var bridge = new FakeBridge { Json = "{\"events\":[]}" };
        var source = new SlappyActionSource(bridge, () => "Me");
        Assert.Empty(source.Poll());
        bridge.Json = "{\"events\":[{\"seq\":1798086816000001,\"time\":1798086816000,\"kind\":\"slap\",\"phase\":\"start\",\"actor\":\"Someone\",\"target\":\"Me\",\"zone\":\"\"},"
            + "{\"seq\":1798086816000002,\"time\":1798086816100,\"kind\":\"dps\",\"phase\":\"tick\",\"actor\":\"Me\",\"target\":\"Someone\",\"zone\":\"\"}]}";
        var actions = source.Poll();
        Assert.Equal(2, actions.Count);
        Assert.Equal("slap", actions[0].Kind);
        Assert.True(actions[0].TargetIsSelf);
        Assert.Equal("dps", actions[1].Kind);
        Assert.Equal("tick", actions[1].Phase);
        Assert.True(actions[1].ActorIsSelf);
        Assert.Equal(1798086816000002, source.LastSeq);
    }

    [Fact]
    public void NotesExplainWhyNothingFired()
    {
        var settings = new FakeSettings();
        var controller = new AuxPulse.Core.PulseController(settings, new AuxPulse.Core.ActivityLog());
        var toMe = new AuxPulse.Core.SlappyAction(1, "slap", "start", "Someone", "Me", false, true);
        var others = new AuxPulse.Core.SlappyAction(2, "slap", "start", "A", "B", false, false);
        Assert.Equal("Slappy slap by Someone on you", SlappyNotes.Describe(toMe));
        Assert.Equal("no rule matched", SlappyNotes.WhyNothing(toMe, controller, settings));
        Assert.Equal("ignored, your name did not match", SlappyNotes.WhyNothing(others, controller, settings));
        settings.TriggersEnabled = false;
        Assert.Equal("ignored, triggers are off", SlappyNotes.WhyNothing(toMe, controller, settings));
    }

    [Fact]
    public void ParserAcceptsArrayAndObject()
    {
        Assert.Single(SlappyEventParser.Parse("[" + Event(1, "Slap", "A", "B") + "]"));
        var wrapped = SlappyEventParser.Parse("{\"events\":[" + Event(1, "Slap", "A", "B") + "]}");
        Assert.Equal("slap", wrapped[0].Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("{\"x\":1}")]
    [InlineData("[{\"seq\":0,\"kind\":\"slap\"},{\"seq\":2},{\"seq\":\"3\",\"kind\":\"hug\"}]")]
    public void ParserSkipsBadInput(string? json)
    {
        Assert.Empty(SlappyEventParser.Parse(json));
    }

    [Fact]
    public void ParserCapsCountAndLength()
    {
        var many = "[" + string.Join(",", Enumerable.Range(1, 400).Select(i => Event(i, "hug", new string('a', 100), "B"))) + "]";
        var events = SlappyEventParser.Parse(many);
        Assert.Equal(SlappyEventParser.MaxEvents, events.Count);
        Assert.Equal(64, events[0].Actor.Length);
    }

    [Fact]
    public void FirstPollPrimesWithoutReplayingHistory()
    {
        var bridge = new FakeBridge { Json = "[" + Event(1, "slap", "A", "Me") + "]" };
        var source = new SlappyActionSource(bridge, () => "Me");
        Assert.Empty(source.Poll());
        Assert.Equal(1, source.LastSeq);

        bridge.Json = "[" + Event(1, "slap", "A", "Me") + "," + Event(2, "kiss", "A", "Me") + "]";
        var actions = source.Poll();
        Assert.Single(actions);
        Assert.Equal("kiss", actions[0].Kind);
        Assert.True(actions[0].TargetIsSelf);
        Assert.False(actions[0].ActorIsSelf);
        Assert.Empty(source.Poll());
    }

    [Fact]
    public void SequenceResetReprimes()
    {
        var bridge = new FakeBridge { Json = "[" + Event(50, "slap", "A", "Me") + "]" };
        var source = new SlappyActionSource(bridge, () => "Me");
        source.Poll();
        bridge.Json = "[" + Event(1, "hug", "A", "Me") + "]";
        Assert.Empty(source.Poll());
        Assert.Equal(1, source.LastSeq);
        bridge.Json = "[" + Event(2, "hug", "A", "Me") + "]";
        Assert.Single(source.Poll());
    }

    [Fact]
    public void SelfMatchIgnoresWorldSuffix()
    {
        var bridge = new FakeBridge { Json = "[]" };
        var source = new SlappyActionSource(bridge, () => "Me Myself");
        source.Poll();
        bridge.Json = "[" + Event(1, "grab", "me myself@Lich", "Other@Odin") + "]";
        var action = Assert.Single(source.Poll());
        Assert.True(action.ActorIsSelf);
        Assert.False(action.TargetIsSelf);
    }

    [Fact]
    public void UnavailableOrFailingFeedReportsStatus()
    {
        var bridge = new FakeBridge { Available = false };
        var source = new SlappyActionSource(bridge, () => "Me");
        Assert.Empty(source.Poll());
        Assert.False(source.Available);
        bridge.Throw = true;
        Assert.Empty(source.Poll());
        Assert.Contains("failed", source.Status);
    }

    [Fact]
    public void NullBridgeIsNeverAvailable()
    {
        var source = new SlappyActionSource(NullSlappyBridge.Instance, () => "Me");
        Assert.Empty(source.Poll());
        Assert.False(source.Available);
    }
}
