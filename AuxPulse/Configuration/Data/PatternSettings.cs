namespace AuxPulse.Data;

[Serializable]
public sealed class PatternSettings
{
    public PatternKind Kind { get; set; } = PatternKind.Pulse;
    public double Intensity { get; set; } = 0.5;
    public int DurationMs { get; set; } = 3000;
    public int PeriodMs { get; set; } = 1000;

    public PatternSettings Clone()
    {
        return new PatternSettings
        {
            Kind = Kind,
            Intensity = Intensity,
            DurationMs = DurationMs,
            PeriodMs = PeriodMs,
        };
    }
}
