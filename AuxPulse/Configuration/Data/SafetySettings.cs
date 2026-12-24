namespace AuxPulse.Data;

[Serializable]
public sealed class SafetySettings
{
    public double GlobalCap { get; set; } = 0.8;
    public double RampPerSecond { get; set; } = 4.0;
    public Dictionary<string, double> DeviceCaps { get; set; } = new();
    public int PanicKey { get; set; } = 0x23;
    public bool PanicCtrl { get; set; } = true;
    public bool PanicShift { get; set; } = true;
    public bool PanicAlt { get; set; }
    public MixMode MixMode { get; set; } = MixMode.Highest;
}
