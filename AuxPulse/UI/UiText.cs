using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxPulse.Data;
using Dalamud.Game.Text;

namespace AuxPulse.UI;

public static class UiText
{
    public static readonly PatternKind[] Patterns = Enum.GetValues<PatternKind>();
    public static readonly OutputKind[] Outputs = Enum.GetValues<OutputKind>();
    public static readonly TriggerSource[] Sources = Enum.GetValues<TriggerSource>();
    public static readonly Direction[] Directions = Enum.GetValues<Direction>();
    public static readonly MixMode[] MixModes = Enum.GetValues<MixMode>();

    public static readonly XivChatType[] ChatKinds =
    {
        XivChatType.Say,
        XivChatType.Shout,
        XivChatType.Yell,
        XivChatType.TellIncoming,
        XivChatType.TellOutgoing,
        XivChatType.Party,
        XivChatType.Alliance,
        XivChatType.FreeCompany,
        XivChatType.Ls1,
        XivChatType.CrossLinkShell1,
        XivChatType.CustomEmote,
        XivChatType.StandardEmote,
        XivChatType.Echo,
    };

    public static string Owner(ControlOwner owner) => owner switch
    {
        ControlOwner.Panic => "panic stop",
        ControlOwner.Suspended => "on hold",
        ControlOwner.Paused => "paused",
        ControlOwner.Manual => "you (test controls)",
        ControlOwner.Remote => "partner",
        ControlOwner.RemoteAndTriggers => "partner and triggers",
        ControlOwner.Triggers => "triggers",
        _ => "nobody",
    };

    public static string Pattern(PatternKind kind) => kind switch
    {
        PatternKind.Steady => "Steady",
        PatternKind.Pulse => "Pulse",
        PatternKind.Wave => "Wave",
        PatternKind.Escalate => "Escalate",
        PatternKind.Tease => "Tease",
        PatternKind.Heartbeat => "Heartbeat",
        _ => kind.ToString(),
    };

    public static string Output(OutputKind kind) => kind switch
    {
        OutputKind.Vibrate => "Vibrate",
        OutputKind.Rotate => "Rotate",
        OutputKind.Oscillate => "Oscillate",
        OutputKind.Constrict => "Constrict",
        OutputKind.Position => "Stroke",
        _ => kind.ToString(),
    };

    public static string Source(TriggerSource source) => source switch
    {
        TriggerSource.Chat => "Chat",
        TriggerSource.Emote => "Emote",
        TriggerSource.Slappy => "Slappy & Grabby",
        _ => source.ToString(),
    };

    public static string Way(Direction direction) => direction switch
    {
        AuxPulse.Data.Direction.Incoming => "Done to me",
        AuxPulse.Data.Direction.Outgoing => "Done by me",
        _ => "Either way",
    };

    public static string Mix(MixMode mode) => mode switch
    {
        MixMode.Add => "Add partner and triggers",
        _ => "Use the stronger one",
    };

    public static string Chat(XivChatType kind) => kind switch
    {
        XivChatType.TellIncoming => "Tell (in)",
        XivChatType.TellOutgoing => "Tell (out)",
        XivChatType.FreeCompany => "Free Company",
        XivChatType.Ls1 => "Linkshell 1",
        XivChatType.CrossLinkShell1 => "CWLS 1",
        XivChatType.CustomEmote => "Custom emote",
        XivChatType.StandardEmote => "Standard emote",
        _ => kind.ToString(),
    };

    public static string Percent(double level) => $"{Math.Round(Levels.Clamp01(level) * 100):0}%";

    public static string Remaining(DateTime until, DateTime now)
    {
        var left = until - now;
        if (left <= TimeSpan.Zero)
        {
            return "0:00";
        }

        return left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss");
    }

    public static string HostState(HostSessionState state) => state switch
    {
        HostSessionState.CodeIssued => "Waiting for your partner",
        HostSessionState.PendingApproval => "Partner wants to join",
        HostSessionState.Active => "Partner connected",
        _ => "Not hosting",
    };

    public static string Partner(PartnerState state) => state switch
    {
        Core.Remote.PartnerState.Joining => "Connecting",
        Core.Remote.PartnerState.Waiting => "Waiting for approval",
        Core.Remote.PartnerState.Active => "In control",
        Core.Remote.PartnerState.Ended => "Ended",
        _ => "Not joined",
    };
}
