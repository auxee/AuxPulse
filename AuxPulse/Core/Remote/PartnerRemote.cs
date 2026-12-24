using AuxPulse.Data;

namespace AuxPulse.Core.Remote;

public enum PartnerState
{
    Idle,
    Joining,
    Waiting,
    Active,
    Ended,
}

public sealed class PartnerRemote
{
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan MinSendInterval = TimeSpan.FromMilliseconds(50);

    private long seq;
    private DateTime lastSentAt = DateTime.MinValue;
    private string lastSentSignature = string.Empty;

    public PartnerState State { get; private set; }
    public string SessionId { get; private set; } = string.Empty;
    public string EndReason { get; private set; } = string.Empty;
    public StatusBody? LastStatus { get; private set; }
    public DateTime LastStatusAt { get; private set; } = DateTime.MinValue;

    public double Level { get; set; }
    public PatternKind? Pattern { get; set; }
    public bool HoldMax { get; set; }
    public bool Takeover { get; set; }
    public bool Paused { get; set; }
    public bool PadOpen { get; set; }
    public double PadX { get; set; } = 0.5;
    public bool PadDown { get; set; }

    public RemoteEnvelope BuildJoin(string code, string name, DateTime now)
    {
        State = PartnerState.Joining;
        EndReason = string.Empty;
        SessionId = string.Empty;
        LastStatus = null;
        seq = 0;
        return new RemoteEnvelope
        {
            Type = RemoteMessageType.Join,
            Code = PairingCode.Normalize(code),
            Name = name,
            SentAtMs = RemoteCodec.ToUnixMs(now),
        };
    }

    public void Apply(RemoteEnvelope envelope, DateTime now)
    {
        switch (envelope.Type)
        {
            case RemoteMessageType.JoinPending when State == PartnerState.Joining:
                State = PartnerState.Waiting;
                break;
            case RemoteMessageType.Approved when State is PartnerState.Joining or PartnerState.Waiting:
                State = PartnerState.Active;
                SessionId = envelope.Session;
                Paused = false;
                Takeover = false;
                Silence();
                ApplyStatus(envelope.Status, now);
                break;
            case RemoteMessageType.Status when State == PartnerState.Active && envelope.Session == SessionId:
                ApplyStatus(envelope.Status, now);
                break;
            case RemoteMessageType.Denied:
            case RemoteMessageType.Error when State is PartnerState.Joining or PartnerState.Waiting:
                Finish(envelope.Reason ?? "Declined");
                break;
            case RemoteMessageType.End:
            case RemoteMessageType.Safeword:
                if (string.IsNullOrEmpty(envelope.Session) || envelope.Session == SessionId)
                {
                    Finish(envelope.Type == RemoteMessageType.Safeword ? "Your partner used the safeword" : envelope.Reason ?? "Session ended");
                }

                break;
        }
    }

    public RemoteEnvelope? NextControl(DateTime now)
    {
        if (State != PartnerState.Active)
        {
            return null;
        }

        var signature = $"{Level:0.000}|{Pattern}|{HoldMax}|{Takeover}|{Paused}|{PadOpen}|{PadX:0.000}|{PadDown}";
        var sinceLast = now - lastSentAt;
        if (sinceLast < MinSendInterval || (signature == lastSentSignature && sinceLast < HeartbeatInterval))
        {
            return null;
        }

        lastSentSignature = signature;
        lastSentAt = now;
        return new RemoteEnvelope
        {
            Type = RemoteMessageType.Control,
            Session = SessionId,
            Seq = ++seq,
            SentAtMs = RemoteCodec.ToUnixMs(now),
            Control = new ControlBody
            {
                Level = Levels.Clamp01(Level),
                Pattern = Pattern,
                HoldMax = HoldMax,
                Takeover = Takeover,
                Paused = Paused,
                Pad = PadOpen ? true : null,
                PadX = PadOpen ? Levels.Clamp01(PadX) : null,
                PadDown = PadOpen ? PadDown : null,
            },
        };
    }

    public void Silence()
    {
        Level = 0;
        Pattern = null;
        HoldMax = false;
        PadDown = false;
    }

    public RemoteEnvelope? Leave(DateTime now)
    {
        if (State is PartnerState.Idle or PartnerState.Ended)
        {
            return null;
        }

        var envelope = new RemoteEnvelope
        {
            Type = RemoteMessageType.End,
            Session = SessionId,
            Seq = ++seq,
            SentAtMs = RemoteCodec.ToUnixMs(now),
            Reason = "Partner left",
        };
        Finish("You left the session");
        return envelope;
    }

    public void Disconnected(string reason)
    {
        if (State is not (PartnerState.Idle or PartnerState.Ended))
        {
            Finish(reason);
        }
    }

    private void ApplyStatus(StatusBody? status, DateTime now)
    {
        if (status is null)
        {
            return;
        }

        LastStatus = status;
        LastStatusAt = now;
    }

    private void Finish(string reason)
    {
        State = PartnerState.Ended;
        EndReason = reason;
        SessionId = string.Empty;
        HoldMax = false;
        lastSentSignature = string.Empty;
    }
}
