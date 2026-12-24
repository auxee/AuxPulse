namespace AuxPulse.Core;

public sealed record ActivityEntry(DateTime At, string Text, bool Problem);

public sealed class ActivityLog
{
    public const int Capacity = 60;

    private readonly object gate = new();
    private readonly LinkedList<ActivityEntry> entries = new();

    public void Add(DateTime at, string text, bool problem = false)
    {
        lock (gate)
        {
            entries.AddFirst(new ActivityEntry(at, text, problem));
            while (entries.Count > Capacity)
            {
                entries.RemoveLast();
            }
        }
    }

    public IReadOnlyList<ActivityEntry> Snapshot()
    {
        lock (gate)
        {
            return entries.ToList();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
        }
    }
}
