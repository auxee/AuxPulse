namespace AuxPulse.Data;

[Serializable]
public sealed class RemoteSettings
{
    public string RelayUrl { get; set; } = string.Empty;
    public double SessionCap { get; set; } = 0.6;
    public int SessionMinutes { get; set; } = 30;
    public bool AllowTakeover { get; set; }
    public int SafewordCooldownSeconds { get; set; } = 120;
    public int DeadManMs { get; set; } = 400;
    public double RampPerSecond { get; set; } = 2.0;
}
