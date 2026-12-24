using System.Security.Cryptography;
using System.Text;
using AuxPulse.Data;

namespace AuxPulse.Core.Remote;

public enum HostSessionState
{
    Idle,
    CodeIssued,
    PendingApproval,
    Active,
}

public enum JoinResult
{
    Pending,
    NoCode,
    WrongCode,
    CodeExpired,
    Busy,
    Blocked,
}

public enum ControlResult
{
    Accepted,
    NoSession,
    WrongSession,
    Duplicate,
    TooOld,
    Expired,
    Blocked,
}

public sealed record RemoteDesire(double Level, bool Takeover, bool HoldMax, PatternKind? Pattern);

public sealed record PadSnapshot(double X, double Level, bool Down, bool Live);

public sealed class HostSessionGuard
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxMessageLag = TimeSpan.FromSeconds(5);

    private readonly Func<RemoteSettings> settings;
    private ControlBody? latest;
    private DateTime lastControlAt = DateTime.MinValue;
    private DateTime patternSince;
    private PatternKind? patternKind;
    private long lastSeq;
    private double? clockOffsetMs;

    public HostSessionGuard(Func<RemoteSettings> settings)
    {
        this.settings = settings;
    }

    public HostSessionState State { get; private set; }
    public string PairingCode { get; private set; } = string.Empty;
    public DateTime CodeExpiresAt { get; private set; }
    public string PartnerName { get; private set; } = string.Empty;
    public string SessionId { get; private set; } = string.Empty;
    public DateTime SessionExpiresAt { get; private set; }
    public DateTime BlockedUntil { get; private set; } = DateTime.MinValue;
    public bool HostPaused { get; private set; }
    public string LastEvent { get; private set; } = string.Empty;

    public double SessionCap => Levels.Clamp01(settings().SessionCap);

    public bool IsBlocked(DateTime now) => now < BlockedUntil;

    public bool PartnerHasControl(DateTime now) => Desire(now) is not null;

    public bool PartnerPadOpen => State == HostSessionState.Active && latest?.Pad == true;

    public PadSnapshot? Pad(DateTime now)
    {
        if (!PartnerPadOpen || latest is null)
        {
            return null;
        }

        var desire = Desire(now);
        return new PadSnapshot(Levels.Clamp01(latest.PadX ?? 0.5), Levels.Clamp01(latest.Level), latest.PadDown == true, desire is not null);
    }

    public string? IssueCode(DateTime now)
    {
        if (IsBlocked(now))
        {
            LastEvent = "Remote is locked after the safeword.";
            return null;
        }

        if (State is HostSessionState.Active or HostSessionState.PendingApproval)
        {
            LastEvent = "A partner is already connected.";
            return null;
        }

        PairingCode = Remote.PairingCode.Generate();
        CodeExpiresAt = now + CodeLifetime;
        State = HostSessionState.CodeIssued;
        LastEvent = "Pairing code ready.";
        return PairingCode;
    }

    public JoinResult OnJoin(string? code, string? partnerName, DateTime now)
    {
        if (IsBlocked(now))
        {
            return JoinResult.Blocked;
        }

        if (State is HostSessionState.Active or HostSessionState.PendingApproval)
        {
            return JoinResult.Busy;
        }

        if (State != HostSessionState.CodeIssued || PairingCode.Length == 0)
        {
            return JoinResult.NoCode;
        }

        if (now >= CodeExpiresAt)
        {
            ClearCode();
            State = HostSessionState.Idle;
            return JoinResult.CodeExpired;
        }

        if (!FixedTimeEquals(Remote.PairingCode.Normalize(code), PairingCode))
        {
            LastEvent = "Someone tried a wrong code.";
            return JoinResult.WrongCode;
        }

        ClearCode();
        PartnerName = CleanName(partnerName);
        State = HostSessionState.PendingApproval;
        LastEvent = $"{PartnerName} wants to connect.";
        return JoinResult.Pending;
    }

    public RemoteEnvelope? Approve(DateTime now)
    {
        if (State != HostSessionState.PendingApproval || IsBlocked(now))
        {
            return null;
        }

        var remote = settings();
        SessionId = Remote.PairingCode.NewSessionId();
        SessionExpiresAt = now.AddMinutes(Bounds.ClampSessionMinutes(remote.SessionMinutes));
        State = HostSessionState.Active;
        HostPaused = false;
        lastSeq = 0;
        clockOffsetMs = null;
        latest = null;
        lastControlAt = DateTime.MinValue;
        patternKind = null;
        LastEvent = $"{PartnerName} is connected.";
        return new RemoteEnvelope
        {
            Type = RemoteMessageType.Approved,
            Session = SessionId,
            SentAtMs = RemoteCodec.ToUnixMs(now),
            Status = BuildStatus(0, now, false, 0),
        };
    }

    public RemoteEnvelope? Deny(DateTime now)
    {
        if (State != HostSessionState.PendingApproval)
        {
            return null;
        }

        var name = PartnerName;
        Reset();
        LastEvent = $"Declined {name}.";
        return new RemoteEnvelope { Type = RemoteMessageType.Denied, SentAtMs = RemoteCodec.ToUnixMs(now), Reason = "Declined by host" };
    }

    public ControlResult OnControl(RemoteEnvelope envelope, DateTime now)
    {
        if (IsBlocked(now))
        {
            return ControlResult.Blocked;
        }

        if (State != HostSessionState.Active || envelope.Control is null)
        {
            return ControlResult.NoSession;
        }

        if (now >= SessionExpiresAt)
        {
            End("Session expired");
            return ControlResult.Expired;
        }

        if (!FixedTimeEquals(envelope.Session, SessionId))
        {
            return ControlResult.WrongSession;
        }

        if (envelope.Seq <= lastSeq)
        {
            return ControlResult.Duplicate;
        }

        if (envelope.SentAtMs <= 0)
        {
            return ControlResult.TooOld;
        }

        var offsetMs = (now - RemoteCodec.FromUnixMs(envelope.SentAtMs)).TotalMilliseconds;
        var baseline = Math.Min(clockOffsetMs ?? offsetMs, offsetMs);
        if (offsetMs - baseline > MaxMessageLag.TotalMilliseconds)
        {
            return ControlResult.TooOld;
        }

        clockOffsetMs = baseline;
        lastSeq = envelope.Seq;
        latest = envelope.Control;
        lastControlAt = now;
        if (latest.Pattern != patternKind)
        {
            patternKind = latest.Pattern;
            patternSince = now;
        }

        return ControlResult.Accepted;
    }

    public RemoteDesire? Desire(DateTime now)
    {
        if (State != HostSessionState.Active || latest is null || HostPaused || IsBlocked(now) || now >= SessionExpiresAt)
        {
            return null;
        }

        if ((now - lastControlAt).TotalMilliseconds > Bounds.ClampDeadMan(settings().DeadManMs))
        {
            return null;
        }

        if (latest.Paused)
        {
            return new RemoteDesire(0, TakeoverAllowed(latest), false, null);
        }

        var cap = SessionCap;
        double level;
        if (latest.HoldMax)
        {
            level = cap;
        }
        else if (latest.Pattern is { } pattern)
        {
            level = PatternMath.Level(pattern, latest.Level, RemotePatterns.PeriodFor(pattern), (now - patternSince).TotalMilliseconds);
        }
        else
        {
            level = latest.Level;
        }

        return new RemoteDesire(Math.Min(Levels.Clamp01(level), cap), TakeoverAllowed(latest), latest.HoldMax, latest.Pattern);
    }

    public void Tick(DateTime now)
    {
        if (State == HostSessionState.CodeIssued && now >= CodeExpiresAt)
        {
            Reset();
            LastEvent = "Pairing code expired.";
        }

        if (State == HostSessionState.Active && now >= SessionExpiresAt)
        {
            End("Session expired");
        }
    }

    public void SetHostPaused(bool paused)
    {
        HostPaused = paused;
        LastEvent = paused ? "Partner control paused." : "Partner control resumed.";
    }

    public RemoteEnvelope? End(string reason)
    {
        var wasActive = State is HostSessionState.Active or HostSessionState.PendingApproval;
        var session = SessionId;
        Reset();
        LastEvent = reason;
        return wasActive ? new RemoteEnvelope { Type = RemoteMessageType.End, Session = session, Reason = reason } : null;
    }

    public RemoteEnvelope? Safeword(DateTime now)
    {
        var envelope = End("Safeword used");
        BlockedUntil = now.AddSeconds(Bounds.ClampSafeword(settings().SafewordCooldownSeconds));
        LastEvent = "Safeword used. Remote locked for a while.";
        if (envelope is not null)
        {
            envelope.Type = RemoteMessageType.Safeword;
            envelope.SentAtMs = RemoteCodec.ToUnixMs(now);
        }

        return envelope;
    }

    public StatusBody BuildStatus(double appliedLevel, DateTime now, bool panic, int toyCount)
    {
        return new StatusBody
        {
            AppliedLevel = Levels.Clamp01(appliedLevel),
            Cap = SessionCap,
            HostPaused = HostPaused,
            Panic = panic,
            TakeoverAllowed = settings().AllowTakeover,
            TakeoverActive = latest is not null && TakeoverAllowed(latest) && PartnerHasControl(now),
            ExpiresAtMs = State == HostSessionState.Active ? RemoteCodec.ToUnixMs(SessionExpiresAt) : 0,
            ToyCount = toyCount,
        };
    }

    private bool TakeoverAllowed(ControlBody control) => control.Takeover && settings().AllowTakeover;

    private void Reset()
    {
        State = HostSessionState.Idle;
        ClearCode();
        PartnerName = string.Empty;
        SessionId = string.Empty;
        SessionExpiresAt = DateTime.MinValue;
        HostPaused = false;
        latest = null;
        lastSeq = 0;
        clockOffsetMs = null;
        lastControlAt = DateTime.MinValue;
        patternKind = null;
    }

    private void ClearCode()
    {
        PairingCode = string.Empty;
        CodeExpiresAt = DateTime.MinValue;
    }

    private static string CleanName(string? name)
    {
        var cleaned = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length > RemoteCodec.MaxNameLength)
        {
            cleaned = cleaned[..RemoteCodec.MaxNameLength];
        }

        return cleaned.Length == 0 ? "Partner" : cleaned;
    }

    private static bool FixedTimeEquals(string? left, string right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
    }
}
