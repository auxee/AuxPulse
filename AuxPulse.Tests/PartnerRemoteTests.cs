using AuxPulse.Core.Remote;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class PartnerRemoteTests
{
    private readonly DateTime now = TestData.T0;

    private PartnerRemote Active()
    {
        var partner = new PartnerRemote();
        var join = partner.BuildJoin("abc234", "Me", now);
        Assert.Equal("ABC234", join.Code);
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.JoinPending }, now);
        Assert.Equal(PartnerState.Waiting, partner.State);
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Approved, Session = "s1", Status = new StatusBody { Cap = 0.6 } }, now);
        Assert.Equal(PartnerState.Active, partner.State);
        return partner;
    }

    [Fact]
    public void NoControlUntilApproved()
    {
        var partner = new PartnerRemote();
        partner.BuildJoin("ABC234", "Me", now);
        Assert.Null(partner.NextControl(now));
    }

    [Fact]
    public void ControlSendsOnChangeAndHeartbeat()
    {
        var partner = Active();
        var first = partner.NextControl(now)!;
        Assert.Equal(1, first.Seq);
        Assert.Equal("s1", first.Session);
        Assert.Null(partner.NextControl(now.AddMilliseconds(50)));
        partner.Level = 0.8;
        Assert.Equal(2, partner.NextControl(now.AddMilliseconds(60))!.Seq);
        Assert.NotNull(partner.NextControl(now.AddMilliseconds(60) + PartnerRemote.HeartbeatInterval));
    }

    [Fact]
    public void ControlIsNotSentFasterThanMinInterval()
    {
        var partner = Active();
        Assert.NotNull(partner.NextControl(now));
        partner.Level = 0.5;
        Assert.Null(partner.NextControl(now.AddMilliseconds(10)));
        partner.Level = 0.6;
        Assert.Null(partner.NextControl(now.AddMilliseconds(49)));
        var next = partner.NextControl(now + PartnerRemote.MinSendInterval)!;
        Assert.Equal(0.6, next.Control!.Level, 6);
        Assert.Equal(2, next.Seq);
    }

    [Fact]
    public void StatusFromOtherSessionIsIgnored()
    {
        var partner = Active();
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Status, Session = "other", Status = new StatusBody { Cap = 0.1 } }, now);
        Assert.Equal(0.6, partner.LastStatus!.Cap);
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Status, Session = "s1", Status = new StatusBody { Cap = 0.3 } }, now);
        Assert.Equal(0.3, partner.LastStatus!.Cap);
    }

    [Fact]
    public void SafewordEndsSession()
    {
        var partner = Active();
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Safeword, Session = "s1" }, now);
        Assert.Equal(PartnerState.Ended, partner.State);
        Assert.Null(partner.NextControl(now));
    }

    [Fact]
    public void DeniedEndsJoin()
    {
        var partner = new PartnerRemote();
        partner.BuildJoin("ABC234", "Me", now);
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Denied, Reason = "no" }, now);
        Assert.Equal(PartnerState.Ended, partner.State);
    }

    [Fact]
    public void LeaveSendsEndOnce()
    {
        var partner = Active();
        var leave = partner.Leave(now);
        Assert.Equal(RemoteMessageType.End, leave!.Type);
        Assert.Null(partner.Leave(now));
    }

    [Fact]
    public void NewSessionStartsSilent()
    {
        var partner = new PartnerRemote();
        Assert.Equal(0, partner.Level);
        partner.Level = 0.7;
        partner.Pattern = PatternKind.Heartbeat;
        partner.HoldMax = true;
        partner.BuildJoin("ABC234", "Me", now);
        partner.Apply(new RemoteEnvelope { Type = RemoteMessageType.Approved, Session = "s2" }, now);
        var first = partner.NextControl(now)!.Control!;
        Assert.Equal(0, first.Level);
        Assert.Null(first.Pattern);
        Assert.False(first.HoldMax);
    }

    [Fact]
    public void SilenceDropsStrengthToZero()
    {
        var partner = Active();
        partner.Level = 0.9;
        partner.Pattern = PatternKind.Heartbeat;
        Assert.NotNull(partner.NextControl(now));
        partner.Silence();
        var next = partner.NextControl(now + PartnerRemote.MinSendInterval)!.Control!;
        Assert.Equal(0, next.Level);
        Assert.Null(next.Pattern);
    }

    [Fact]
    public void PatternIsSent()
    {
        var partner = Active();
        partner.Pattern = PatternKind.Heartbeat;
        Assert.Equal(PatternKind.Heartbeat, partner.NextControl(now)!.Control!.Pattern);
    }

    [Fact]
    public void PadFieldsAreOnlySentWhilePadIsOpen()
    {
        var partner = Active();
        var closed = partner.NextControl(now)!;
        Assert.Null(closed.Control!.Pad);
        Assert.Null(closed.Control.PadX);
        Assert.DoesNotContain("pad", RemoteCodec.Serialize(closed));

        partner.PadOpen = true;
        partner.PadX = 0.25;
        partner.PadDown = true;
        var open = partner.NextControl(now + PartnerRemote.MinSendInterval)!.Control!;
        Assert.True(open.Pad);
        Assert.Equal(0.25, open.PadX!.Value, 6);
        Assert.True(open.PadDown);
    }

    [Fact]
    public void PadMovementIsSentAsAChange()
    {
        var partner = Active();
        partner.PadOpen = true;
        Assert.NotNull(partner.NextControl(now));
        partner.PadX = 0.9;
        Assert.NotNull(partner.NextControl(now + PartnerRemote.MinSendInterval));
    }

    [Fact]
    public void SilenceLiftsTheFinger()
    {
        var partner = Active();
        partner.PadOpen = true;
        partner.PadDown = true;
        partner.Level = 0.5;
        partner.Silence();
        Assert.False(partner.PadDown);
        Assert.Equal(0, partner.Level);
    }
}
