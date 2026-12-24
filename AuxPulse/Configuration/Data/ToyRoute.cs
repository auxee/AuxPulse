namespace AuxPulse.Data;

[Serializable]
public sealed class ToyRoute
{
    public bool AllToys { get; set; } = true;
    public List<string> DeviceNames { get; set; } = new();
    public List<OutputKind> Kinds { get; set; } = new();

    public ToyRoute Clone()
    {
        return new ToyRoute
        {
            AllToys = AllToys,
            DeviceNames = new List<string>(DeviceNames),
            Kinds = new List<OutputKind>(Kinds),
        };
    }
}
