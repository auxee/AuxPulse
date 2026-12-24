using AuxPulse.Core.Remote;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class RemoteProtocolTests
{
    [Fact]
    public void EnvelopeRoundTrips()
    {
        var envelope = new RemoteEnvelope
        {
            Type = RemoteMessageType.Control,
            Session = "abc",
            Seq = 7,
            SentAtMs = 1234,
            Control = new ControlBody { Level = 0.4, Pattern = PatternKind.Wave, HoldMax = true },
        };
        var json = RemoteCodec.Serialize(envelope);
        Assert.Contains("\"type\":\"control\"", json);
        Assert.Contains("\"pattern\":\"wave\"", json);
        Assert.DoesNotContain("status", json);

        var back = RemoteCodec.Deserialize(json)!;
        Assert.Equal(RemoteMessageType.Control, back.Type);
        Assert.Equal(7, back.Seq);
        Assert.Equal(PatternKind.Wave, back.Control!.Pattern);
        Assert.True(back.Control.HoldMax);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"v\":2,\"type\":\"control\"}")]
    [InlineData("{\"v\":1,\"type\":\"bogus\"}")]
    [InlineData("{\"v\":1,\"type\":3}")]
    [InlineData("{\"v\":1,\"type\":\"control\",\"control\":{\"pattern\":\"nope\"}}")]
    public void BadInputIsRejected(string json)
    {
        Assert.Null(RemoteCodec.Deserialize(json));
    }

    [Fact]
    public void OversizedMessageIsRejected()
    {
        var json = "{\"v\":1,\"type\":\"join\",\"name\":\"" + new string('a', RemoteCodec.MaxMessageBytes) + "\"}";
        Assert.Null(RemoteCodec.Deserialize(json));
    }

    [Fact]
    public void LevelIsClampedAndNameTruncated()
    {
        var json = "{\"v\":1,\"type\":\"control\",\"name\":\"" + new string('n', 60) + "\",\"control\":{\"level\":9}}";
        var envelope = RemoteCodec.Deserialize(json)!;
        Assert.Equal(1.0, envelope.Control!.Level);
        Assert.Equal(RemoteCodec.MaxNameLength, envelope.Name!.Length);
    }

    [Fact]
    public void UnixTimeRoundTrips()
    {
        var ms = RemoteCodec.ToUnixMs(TestData.T0);
        Assert.Equal(TestData.T0, RemoteCodec.FromUnixMs(ms));
    }

    [Fact]
    public void PairingCodesAreWellFormedAndVary()
    {
        var codes = Enumerable.Range(0, 50).Select(_ => PairingCode.Generate()).ToList();
        Assert.All(codes, code => Assert.True(PairingCode.IsWellFormed(code)));
        Assert.True(codes.Distinct().Count() > 40);
        Assert.All(codes, code => Assert.DoesNotContain(code, c => c is 'O' or '0' or 'I' or '1' or 'L'));
    }

    [Fact]
    public void PairingCodeNormalizes()
    {
        Assert.Equal("ABC234", PairingCode.Normalize(" abc-234 "));
        Assert.True(PairingCode.IsWellFormed("abc 234"));
        Assert.False(PairingCode.IsWellFormed("ABC10O"));
        Assert.False(PairingCode.IsWellFormed("ABC23"));
    }

    [Fact]
    public void SessionIdsAreLongAndRandom()
    {
        var first = PairingCode.NewSessionId();
        Assert.Equal(32, first.Length);
        Assert.NotEqual(first, PairingCode.NewSessionId());
    }

    [Fact]
    public void PadPositionIsClampedOnArrival()
    {
        var back = RemoteCodec.Deserialize("{\"v\":1,\"type\":\"control\",\"control\":{\"level\":0.5,\"pad\":true,\"padX\":3.5,\"padDown\":true}}")!;
        Assert.True(back.Control!.Pad);
        Assert.Equal(1, back.Control.PadX!.Value, 6);
        Assert.True(back.Control.PadDown);
    }

    [Fact]
    public void OlderControlWithoutPadStillReads()
    {
        var back = RemoteCodec.Deserialize("{\"v\":1,\"type\":\"control\",\"control\":{\"level\":0.5}}")!;
        Assert.Null(back.Control!.Pad);
        Assert.Null(back.Control.PadX);
    }
}
