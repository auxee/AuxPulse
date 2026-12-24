namespace AuxPulse.Data;

[Serializable]
public sealed class TriggerRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New rule";
    public bool Enabled { get; set; } = true;
    public TriggerSource Source { get; set; } = TriggerSource.Chat;
    public Direction Direction { get; set; } = Direction.Any;
    public int Priority { get; set; }
    public int CooldownMs { get; set; } = 2000;

    public MatchMode MatchMode { get; set; } = MatchMode.Keyword;
    public string Text { get; set; } = string.Empty;
    public string SenderFilter { get; set; } = string.Empty;
    public List<int> ChatKinds { get; set; } = new();

    public List<int> EmoteIds { get; set; } = new();

    public List<string> SlappyKinds { get; set; } = new();
    public string SlappyPhase { get; set; } = string.Empty;

    public PatternSettings Pattern { get; set; } = new();
    public ToyRoute Route { get; set; } = new();
}
