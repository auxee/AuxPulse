using Dalamud.Configuration;
using Dalamud.Plugin;
using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse;

[Serializable]
public sealed class Configuration : IPluginConfiguration, IPulseSettings
{
    public const string DefaultAddress = "ws://127.0.0.1:12345";

    [NonSerialized]
    private IDalamudPluginInterface? pluginInterface;

    [NonSerialized]
    private TriggerRule[] ruleSnapshot = Array.Empty<TriggerRule>();

    public int Version { get; set; } = 1;
    public bool AdultConfirmed { get; set; }
    public string IntifaceAddress { get; set; } = DefaultAddress;
    public bool AutoConnect { get; set; }
    public bool SlappyToysOffConfirmed { get; set; }
    public bool ChatTriggers { get; set; } = true;
    public bool EmoteTriggers { get; set; } = true;
    public bool SlappyTriggers { get; set; }
    public bool TriggersOn { get; set; } = true;
    public List<TriggerRule> Rules { get; set; } = new();
    public SafetySettings Safety { get; set; } = new();
    public RemoteSettings Remote { get; set; } = new();

    IReadOnlyList<TriggerRule> IPulseSettings.Rules => ruleSnapshot;

    bool IPulseSettings.TriggersEnabled => TriggersOn;

    public void Initialize(IDalamudPluginInterface plugin)
    {
        pluginInterface = plugin;
        Rules ??= new List<TriggerRule>();
        Safety ??= new SafetySettings();
        Remote ??= new RemoteSettings();
        Safety.DeviceCaps ??= new Dictionary<string, double>();
        if (string.IsNullOrWhiteSpace(IntifaceAddress))
        {
            IntifaceAddress = DefaultAddress;
        }

        Sanitize();
    }

    public void Sanitize()
    {
        Safety.GlobalCap = Levels.Clamp01(Safety.GlobalCap);
        Safety.RampPerSecond = Bounds.ClampRamp(Safety.RampPerSecond);
        foreach (var key in Safety.DeviceCaps.Keys.ToList())
        {
            Safety.DeviceCaps[key] = Levels.Clamp01(Safety.DeviceCaps[key]);
        }

        Remote.SessionCap = Levels.Clamp01(Remote.SessionCap);
        Remote.SessionMinutes = Bounds.ClampSessionMinutes(Remote.SessionMinutes);
        Remote.SafewordCooldownSeconds = Bounds.ClampSafeword(Remote.SafewordCooldownSeconds);
        Remote.DeadManMs = Bounds.ClampDeadMan(Remote.DeadManMs);
        Remote.RampPerSecond = Bounds.ClampRamp(Remote.RampPerSecond);

        Rules.RemoveAll(rule => rule is null);
        foreach (var rule in Rules)
        {
            rule.Name ??= "Rule";
            rule.Text ??= string.Empty;
            rule.SenderFilter ??= string.Empty;
            rule.SlappyPhase ??= string.Empty;
            rule.ChatKinds ??= new List<int>();
            rule.EmoteIds ??= new List<int>();
            rule.SlappyKinds ??= new List<string>();
            rule.Pattern ??= new PatternSettings();
            rule.Route ??= new ToyRoute();
            rule.Route.DeviceNames ??= new List<string>();
            rule.Route.Kinds ??= new List<OutputKind>();
            rule.CooldownMs = Bounds.ClampCooldown(rule.CooldownMs);
            rule.Pattern.Intensity = Levels.Clamp01(rule.Pattern.Intensity);
            rule.Pattern.DurationMs = Bounds.ClampDuration(rule.Pattern.DurationMs);
            rule.Pattern.PeriodMs = Bounds.ClampPeriod(rule.Pattern.PeriodMs);
        }

        PublishRules();
    }

    public void PublishRules()
    {
        ruleSnapshot = Rules.ToArray();
    }

    public void Save()
    {
        Sanitize();
        pluginInterface?.SavePluginConfig(this);
    }
}
