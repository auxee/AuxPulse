using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse.Tests;

internal sealed class FakeSettings : IPulseSettings
{
    public List<TriggerRule> RuleList { get; } = new();

    public IReadOnlyList<TriggerRule> Rules => RuleList;

    public SafetySettings Safety { get; } = new() { GlobalCap = 1.0, RampPerSecond = Bounds.MaxRamp };

    public RemoteSettings Remote { get; } = new() { SessionCap = 0.6, RampPerSecond = Bounds.MaxRamp };

    public bool TriggersEnabled { get; set; } = true;
}

internal static class TestData
{
    public static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public static ToyFeature Vibe(uint device = 0, string name = "Toy A", uint index = 0, int steps = 20) => new(device, name, index, OutputKind.Vibrate, "Vibrator", steps);

    public static ToyFeature Stroke(uint device = 1, string name = "Stroker") => new(device, name, 0, OutputKind.Position, "Linear", 100);

    public static TriggerRule ChatRule(string text, MatchMode mode = MatchMode.Keyword) => new()
    {
        Name = "chat",
        Source = TriggerSource.Chat,
        MatchMode = mode,
        Text = text,
        CooldownMs = 0,
        Pattern = new PatternSettings { Kind = PatternKind.Steady, Intensity = 0.5, DurationMs = 2000 },
    };

    public static TriggerRule EmoteRule(int id, Direction direction = Direction.Any) => new()
    {
        Name = "emote",
        Source = TriggerSource.Emote,
        Direction = direction,
        EmoteIds = new List<int> { id },
        CooldownMs = 0,
        Pattern = new PatternSettings { Kind = PatternKind.Steady, Intensity = 0.7, DurationMs = 2000 },
    };

    public static TriggerRule SlappyRule(string kind, string phase = "", Direction direction = Direction.Any) => new()
    {
        Name = "slappy",
        Source = TriggerSource.Slappy,
        Direction = direction,
        SlappyKinds = new List<string> { kind },
        SlappyPhase = phase,
        CooldownMs = 0,
        Pattern = new PatternSettings { Kind = PatternKind.Steady, Intensity = 0.4, DurationMs = 2000 },
    };

    public static ChatEvent Chat(string message, string sender = "Other Person", bool fromSelf = false, int kind = 10) => new(kind, sender, message, fromSelf);
}
