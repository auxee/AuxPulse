namespace AuxPulse.Core;

public sealed class ConnectionBackoff
{
    public static readonly TimeSpan First = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Max = TimeSpan.FromSeconds(30);

    private TimeSpan current = TimeSpan.Zero;

    public DateTime NextAttemptAt { get; private set; } = DateTime.MinValue;
    public int Failures { get; private set; }

    public bool Due(DateTime now) => now >= NextAttemptAt;

    public TimeSpan Fail(DateTime now)
    {
        Failures++;
        current = current == TimeSpan.Zero ? First : TimeSpan.FromTicks(Math.Min(current.Ticks * 2, Max.Ticks));
        NextAttemptAt = now + current;
        return current;
    }

    public void Reset()
    {
        Failures = 0;
        current = TimeSpan.Zero;
        NextAttemptAt = DateTime.MinValue;
    }
}

public sealed class Heartbeat
{
    public static readonly TimeSpan FreezeLimit = TimeSpan.FromMilliseconds(1500);

    private long lastTicks = DateTime.MinValue.Ticks;

    public void Beat(DateTime now)
    {
        System.Threading.Interlocked.Exchange(ref lastTicks, now.Ticks);
    }

    public bool IsStale(DateTime now)
    {
        var last = new DateTime(System.Threading.Interlocked.Read(ref lastTicks));
        return now - last > FreezeLimit;
    }
}
