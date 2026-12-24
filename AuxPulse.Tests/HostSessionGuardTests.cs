using AuxPulse.Core.Remote;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class HostSessionGuardTests
{
    private readonly RemoteSettings settings = new() { SessionCap = 0.6, SessionMinutes = 10, DeadManMs = 400, SafewordCooldownSeconds = 60 };
    private readonly HostSessionGuard guard;
    private readonly DateTime now = TestData.T0;

    public HostSessionGuardTests()
    {
        guard = new HostSessionGuard(() => settings);
    }

    private string Approved()
    {
        var code = guard.IssueCode(now)!;
        Assert.Equal(JoinResult.Pending, guard.OnJoin(code, "Partner", now));
        Assert.NotNull(guard.Approve(now));
        return guard.SessionId;
    }

    private ControlResult Control(long seq, ControlBody body, DateTime at, string? session = null, DateTime? sentAt = null)
    {
        return guard.OnControl(new RemoteEnvelope
        {
            Type = RemoteMessageType.Control,
            Session = session ?? guard.SessionId,
            Seq = seq,
            SentAtMs = RemoteCodec.ToUnixMs(sentAt ?? at),
            Control = body,
        }, at);
    }

    [Fact]
    public void CodeIsSingleUse()
    {
        var code = guard.IssueCode(now)!;
        Assert.Equal(JoinResult.Pending, guard.OnJoin(code, "A", now));
        Assert.Equal(JoinResult.Busy, guard.OnJoin(code, "B", now));
        guard.Deny(now);
        Assert.Equal(JoinResult.NoCode, guard.OnJoin(code, "B", now));
    }

    [Fact]
    public void WrongCodeIsRejectedAndCodeStaysValid()
    {
        var code = guard.IssueCode(now)!;
        Assert.Equal(JoinResult.WrongCode, guard.OnJoin("ZZZZZZ" == code ? "YYYYYY" : "ZZZZZZ", "A", now));
        Assert.Equal(JoinResult.Pending, guard.OnJoin(code.ToLowerInvariant(), "A", now));
    }

    [Fact]
    public void CodeExpires()
    {
        var code = guard.IssueCode(now)!;
        Assert.Equal(JoinResult.CodeExpired, guard.OnJoin(code, "A", now + HostSessionGuard.CodeLifetime));
        Assert.Equal(HostSessionState.Idle, guard.State);
    }

    [Fact]
    public void CannotIssueWhileBusy()
    {
        Approved();
        Assert.Null(guard.IssueCode(now));
    }

    [Fact]
    public void NoControlBeforeApproval()
    {
        var code = guard.IssueCode(now)!;
        guard.OnJoin(code, "A", now);
        Assert.Equal(ControlResult.NoSession, Control(1, new ControlBody { Level = 1 }, now, "x"));
        Assert.Null(guard.Desire(now));
    }

    [Fact]
    public void PartnerNameIsCleaned()
    {
        var code = guard.IssueCode(now)!;
        guard.OnJoin(code, "  Bad\u0007Name" + new string('x', 50), now);
        Assert.DoesNotContain('\u0007', guard.PartnerName);
        Assert.True(guard.PartnerName.Length <= RemoteCodec.MaxNameLength);
    }

    [Fact]
    public void ControlIsCappedBySessionCap()
    {
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.9 }, now));
        Assert.Equal(0.6, guard.Desire(now)!.Level, 6);
    }

    [Fact]
    public void HoldMaxGoesToCap()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.1, HoldMax = true }, now);
        Assert.Equal(0.6, guard.Desire(now)!.Level, 6);
    }

    [Fact]
    public void DuplicateAndOldSequencesAreRejected()
    {
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(5, new ControlBody { Level = 0.2 }, now));
        Assert.Equal(ControlResult.Duplicate, Control(5, new ControlBody { Level = 0.5 }, now));
        Assert.Equal(ControlResult.Duplicate, Control(4, new ControlBody { Level = 0.5 }, now));
        Assert.Equal(0.2, guard.Desire(now)!.Level, 6);
    }

    [Fact]
    public void WrongSessionIsRejected()
    {
        Approved();
        Assert.Equal(ControlResult.WrongSession, Control(1, new ControlBody { Level = 0.2 }, now, "nope"));
    }

    [Fact]
    public void PartnerClockSkewIsTolerated()
    {
        Approved();
        var behind = TimeSpan.FromMinutes(10);
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now - behind));
        Assert.Equal(ControlResult.Accepted, Control(2, new ControlBody { Level = 0.3 }, now.AddMilliseconds(120), null, now.AddMilliseconds(120) - behind));
        Assert.Equal(0.3, guard.Desire(now.AddMilliseconds(120))!.Level, 6);
    }

    [Fact]
    public void PartnerClockAheadIsTolerated()
    {
        Approved();
        var ahead = TimeSpan.FromMinutes(3);
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now + ahead));
        Assert.Equal(ControlResult.Accepted, Control(2, new ControlBody { Level = 0.3 }, now.AddSeconds(1), null, now.AddSeconds(1) + ahead));
    }

    [Fact]
    public void DelayedMessageIsRejectedAgainstSessionBaseline()
    {
        Approved();
        var behind = TimeSpan.FromMinutes(10);
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now - behind));
        var late = now.AddSeconds(8);
        Assert.Equal(ControlResult.TooOld, Control(2, new ControlBody { Level = 0.9 }, late, null, now.AddSeconds(1) - behind));
        Assert.Equal(ControlResult.Accepted, Control(3, new ControlBody { Level = 0.4 }, late, null, late - behind));
        Assert.Equal(0.4, guard.Desire(late)!.Level, 6);
    }

    [Fact]
    public void FasterLaterMessageTightensBaseline()
    {
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now - TimeSpan.FromSeconds(4)));
        Assert.Equal(ControlResult.Accepted, Control(2, new ControlBody { Level = 0.2 }, now.AddSeconds(1), null, now.AddSeconds(1)));
        Assert.Equal(ControlResult.TooOld, Control(3, new ControlBody { Level = 0.2 }, now.AddSeconds(8), null, now.AddSeconds(2)));
    }

    [Fact]
    public void SkewToleranceKeepsReplayProtection()
    {
        Approved();
        var behind = TimeSpan.FromHours(2);
        Assert.Equal(ControlResult.Accepted, Control(4, new ControlBody { Level = 0.2 }, now, null, now - behind));
        Assert.Equal(ControlResult.Duplicate, Control(4, new ControlBody { Level = 0.9 }, now.AddMilliseconds(100), null, now.AddMilliseconds(100) - behind));
        Assert.Equal(ControlResult.Duplicate, Control(3, new ControlBody { Level = 0.9 }, now.AddMilliseconds(100), null, now.AddMilliseconds(100) - behind));
        Assert.Equal(0.2, guard.Desire(now.AddMilliseconds(100))!.Level, 6);
    }

    [Fact]
    public void MissingSendTimeIsRejected()
    {
        Approved();
        Assert.Equal(ControlResult.TooOld, guard.OnControl(new RemoteEnvelope
        {
            Type = RemoteMessageType.Control,
            Session = guard.SessionId,
            Seq = 1,
            SentAtMs = 0,
            Control = new ControlBody { Level = 0.2 },
        }, now));
    }

    [Fact]
    public void ClockBaselineResetsForNewSession()
    {
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now));
        guard.End("done");
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.2 }, now, null, now - TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void DeadManReleasesOutput()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5 }, now);
        Assert.NotNull(guard.Desire(now.AddMilliseconds(399)));
        Assert.Null(guard.Desire(now.AddMilliseconds(401)));
    }

    [Fact]
    public void SessionExpires()
    {
        Approved();
        var late = now.AddMinutes(11);
        Assert.Equal(ControlResult.Expired, Control(1, new ControlBody { Level = 0.5 }, late));
        Assert.Equal(HostSessionState.Idle, guard.State);
    }

    [Fact]
    public void TickEndsExpiredSession()
    {
        Approved();
        guard.Tick(now.AddMinutes(11));
        Assert.Equal(HostSessionState.Idle, guard.State);
    }

    [Fact]
    public void HostPauseAndPartnerPause()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5 }, now);
        guard.SetHostPaused(true);
        Assert.Null(guard.Desire(now));
        guard.SetHostPaused(false);
        Control(2, new ControlBody { Level = 0.5, Paused = true }, now);
        Assert.Equal(0, guard.Desire(now)!.Level);
    }

    [Fact]
    public void TakeoverNeedsHostPermission()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5, Takeover = true }, now);
        Assert.False(guard.Desire(now)!.Takeover);
        settings.AllowTakeover = true;
        Assert.True(guard.Desire(now)!.Takeover);
    }

    [Fact]
    public void PatternIsEvaluatedOnHost()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5, Pattern = PatternKind.Pulse }, now);
        var period = RemotePatterns.PeriodFor(PatternKind.Pulse);
        Control(2, new ControlBody { Level = 0.5, Pattern = PatternKind.Pulse }, now.AddMilliseconds(period * 0.75));
        Assert.Equal(0, guard.Desire(now.AddMilliseconds(period * 0.75))!.Level);
    }

    [Fact]
    public void SafewordEndsAndBlocks()
    {
        Approved();
        var envelope = guard.Safeword(now);
        Assert.Equal(RemoteMessageType.Safeword, envelope!.Type);
        Assert.Equal(HostSessionState.Idle, guard.State);
        Assert.Null(guard.IssueCode(now.AddSeconds(30)));
        Assert.NotNull(guard.IssueCode(now.AddSeconds(61)));
    }

    [Fact]
    public void SafewordBlocksJoinsAndControl()
    {
        var code = guard.IssueCode(now)!;
        guard.Safeword(now);
        Assert.Equal(JoinResult.Blocked, guard.OnJoin(code, "A", now));
        Assert.Equal(ControlResult.Blocked, Control(1, new ControlBody { Level = 1 }, now, "x"));
    }

    [Fact]
    public void EndReturnsEnvelopeOnlyWhenActive()
    {
        Assert.Null(guard.End("x"));
        var session = Approved();
        var end = guard.End("bye");
        Assert.Equal(RemoteMessageType.End, end!.Type);
        Assert.Equal(session, end.Session);
    }

    [Fact]
    public void StatusReportsCapAndExpiry()
    {
        Approved();
        var status = guard.BuildStatus(0.3, now, false, 2);
        Assert.Equal(0.6, status.Cap);
        Assert.Equal(2, status.ToyCount);
        Assert.Equal(RemoteCodec.ToUnixMs(guard.SessionExpiresAt), status.ExpiresAtMs);
    }

    [Fact]
    public void PadIsSeenOnlyWhileThePartnerHasItOpen()
    {
        Approved();
        Assert.Equal(ControlResult.Accepted, Control(1, new ControlBody { Level = 0.3 }, now));
        Assert.False(guard.PartnerPadOpen);
        Assert.Null(guard.Pad(now));

        Assert.Equal(ControlResult.Accepted, Control(2, new ControlBody { Level = 0.9, Pad = true, PadX = 0.2, PadDown = true }, now));
        Assert.True(guard.PartnerPadOpen);
        var pad = guard.Pad(now)!;
        Assert.Equal(0.2, pad.X, 6);
        Assert.Equal(0.9, pad.Level, 6);
        Assert.True(pad.Down);
        Assert.True(pad.Live);
        Assert.Equal(0.6, guard.Desire(now)!.Level, 6);

        Assert.Equal(ControlResult.Accepted, Control(3, new ControlBody { Level = 0.1 }, now));
        Assert.False(guard.PartnerPadOpen);
    }

    [Fact]
    public void PadGoesQuietWhenTheSignalStops()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5, Pad = true, PadX = 0.5 }, now);
        var pad = guard.Pad(now.AddMilliseconds(settings.DeadManMs + 50))!;
        Assert.False(pad.Live);
        Assert.True(guard.PartnerPadOpen);
    }

    [Fact]
    public void PadClosesWhenTheSessionEnds()
    {
        Approved();
        Control(1, new ControlBody { Level = 0.5, Pad = true }, now);
        guard.End("Done");
        Assert.False(guard.PartnerPadOpen);
        Assert.Null(guard.Pad(now));
    }
}
