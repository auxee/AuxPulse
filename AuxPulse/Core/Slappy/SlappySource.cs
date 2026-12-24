using System.Text.Json;

namespace AuxPulse.Core.Slappy;

public interface ISlappyBridge
{
    bool IsAvailable();

    string? Poll(long sinceSeq);
}

public sealed class NullSlappyBridge : ISlappyBridge
{
    public static readonly NullSlappyBridge Instance = new();

    public bool IsAvailable() => false;

    public string? Poll(long sinceSeq) => null;
}

public sealed record SlappyRawEvent(long Seq, long Time, string Kind, string Phase, string Actor, string Target, string Zone);

public static class SlappyActionKinds
{
    public static readonly string[] Known =
    {
        "kiss",
        "hug",
        "slap",
        "grab",
        "hands",
        "dps",
        "leash",
    };

    public static readonly string[] Phases =
    {
        "start",
        "stop",
        "tick",
    };
}

public static class SlappyEventParser
{
    public const int MaxEvents = 256;

    public static IReadOnlyList<SlappyRawEvent> Parse(string? json)
    {
        var list = new List<SlappyRawEvent>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("events", out var events))
            {
                root = events;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var item in root.EnumerateArray())
            {
                if (list.Count >= MaxEvents)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object || !TryLong(item, "seq", out var seq) || seq <= 0)
                {
                    continue;
                }

                var kind = Text(item, "kind");
                if (kind.Length == 0)
                {
                    continue;
                }

                TryLong(item, "time", out var time);
                list.Add(new SlappyRawEvent(seq, time, kind.ToLowerInvariant(), Text(item, "phase").ToLowerInvariant(), Text(item, "actor"), Text(item, "target"), Text(item, "zone")));
            }
        }
        catch (JsonException)
        {
            list.Clear();
        }

        return list;
    }

    private static bool TryLong(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out value);
    }

    private static string Text(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var text = property.GetString() ?? string.Empty;
        return text.Length > 64 ? text[..64] : text;
    }
}

public sealed class SlappyActionSource
{
    private readonly ISlappyBridge bridge;
    private readonly Func<string> localName;
    private long lastSeq;
    private bool primed;

    public SlappyActionSource(ISlappyBridge bridge, Func<string> localName)
    {
        this.bridge = bridge;
        this.localName = localName;
    }

    public string Status { get; private set; } = "Not checked yet";
    public bool Available { get; private set; }
    public long LastSeq => lastSeq;

    public IReadOnlyList<SlappyAction> Poll()
    {
        var output = new List<SlappyAction>();
        bool available;
        string? json;
        try
        {
            available = bridge.IsAvailable();
            json = available ? bridge.Poll(lastSeq) : null;
        }
        catch (Exception exception)
        {
            Available = false;
            primed = false;
            Status = $"action feed failed ({exception.GetType().Name})";
            return output;
        }

        Available = available;
        if (!available)
        {
            primed = false;
            Status = "this build has no action feed. Install AuxSlappy from the Aux plugin repo to get it.";
            return output;
        }

        var events = SlappyEventParser.Parse(json);
        if (events.Count > 0 && events.Max(e => e.Seq) < lastSeq)
        {
            lastSeq = 0;
            primed = false;
        }

        var fresh = events.Where(e => e.Seq > lastSeq).OrderBy(e => e.Seq).ToList();
        if (fresh.Count > 0)
        {
            lastSeq = fresh[^1].Seq;
        }

        if (!primed)
        {
            primed = true;
            Status = "Connected to Slappy and Grabby";
            return output;
        }

        var self = localName();
        foreach (var raw in fresh)
        {
            output.Add(new SlappyAction(
                raw.Seq,
                raw.Kind,
                raw.Phase,
                raw.Actor,
                raw.Target,
                IsSelf(raw.Actor, self),
                IsSelf(raw.Target, self)));
        }

        Status = "Connected to Slappy and Grabby";
        return output;
    }

    private static bool IsSelf(string name, string self)
    {
        if (self.Length == 0)
        {
            return false;
        }

        var at = name.IndexOf('@');
        var bare = (at >= 0 ? name[..at] : name).Trim();
        return string.Equals(bare, self, StringComparison.OrdinalIgnoreCase);
    }
}

public static class SlappyNotes
{
    public static string Describe(SlappyAction action)
    {
        var who = (action.ActorIsSelf, action.TargetIsSelf) switch
        {
            (true, true) => "on yourself",
            (true, false) => $"by you on {Name(action.Target)}",
            (false, true) => $"by {Name(action.Actor)} on you",
            _ => $"by {Name(action.Actor)} on {Name(action.Target)} (not you)",
        };
        return $"Slappy {action.Kind} {who}";
    }

    public static string WhyNothing(SlappyAction action, PulseController controller, IPulseSettings settings)
    {
        if (controller.PanicEngaged)
        {
            return "ignored, the stop is on";
        }

        if (controller.Paused)
        {
            return "ignored, output is paused";
        }

        if (controller.SuspendReason is { } reason)
        {
            return $"ignored, output is suspended ({reason})";
        }

        if (!settings.TriggersEnabled)
        {
            return "ignored, triggers are off";
        }

        if (!action.ActorIsSelf && !action.TargetIsSelf)
        {
            return "ignored, your name did not match";
        }

        return "no rule matched";
    }

    private static string Name(string name) => name.Length == 0 ? "someone" : name;
}
