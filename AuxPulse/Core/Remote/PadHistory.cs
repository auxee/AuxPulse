namespace AuxPulse.Core.Remote;

public readonly record struct PadSample(DateTime At, double First, double Second);

public sealed class PadHistory
{
    private readonly List<PadSample> samples = new();

    public PadHistory(TimeSpan window, TimeSpan spacing)
    {
        Window = window;
        Spacing = spacing;
    }

    public TimeSpan Window { get; }
    public TimeSpan Spacing { get; }
    public IReadOnlyList<PadSample> Samples => samples;

    public void Add(DateTime now, double first, double second)
    {
        Prune(now);
        if (samples.Count > 0 && now - samples[^1].At < Spacing)
        {
            return;
        }

        samples.Add(new PadSample(now, Levels.Clamp01(first), Levels.Clamp01(second)));
    }

    public void Prune(DateTime now)
    {
        var cutoff = now - Window;
        var drop = 0;
        while (drop < samples.Count && samples[drop].At < cutoff)
        {
            drop++;
        }

        if (drop > 0)
        {
            samples.RemoveRange(0, drop);
        }
    }

    public void Clear()
    {
        samples.Clear();
    }
}
