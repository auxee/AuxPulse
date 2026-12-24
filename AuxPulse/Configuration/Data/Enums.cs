namespace AuxPulse.Data;

public enum OutputKind
{
    Vibrate,
    Rotate,
    Oscillate,
    Constrict,
    Position,
}

public enum PatternKind
{
    Steady,
    Pulse,
    Wave,
    Escalate,
    Tease,
    Heartbeat,
}

public enum TriggerSource
{
    Chat,
    Emote,
    Slappy,
}

public enum MatchMode
{
    Keyword,
    Regex,
}

public enum Direction
{
    Any,
    Incoming,
    Outgoing,
}

public enum MixMode
{
    Highest,
    Add,
}
