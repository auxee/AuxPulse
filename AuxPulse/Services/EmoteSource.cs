using AuxPulse.Core;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace AuxPulse.Services;

public sealed class EmoteSource : IDisposable
{
    public const string Signature = "E8 ?? ?? ?? ?? 48 8D 8B ?? ?? ?? ?? 4C 89 74 24";
    private const ulong NoTarget = 0xE0000000;

    private readonly IObjectTable objectTable;
    private readonly Configuration configuration;
    private readonly PulseController controller;
    private readonly IPluginLog log;
    private readonly Hook<EmoteDelegate>? hook;

    public EmoteSource(IGameInteropProvider interop, IObjectTable objectTable, Configuration configuration, PulseController controller, IPluginLog log)
    {
        this.objectTable = objectTable;
        this.configuration = configuration;
        this.controller = controller;
        this.log = log;
        try
        {
            hook = interop.HookFromSignature<EmoteDelegate>(Signature, OnEmote);
            hook.Enable();
            Status = "Listening for emotes";
        }
        catch (Exception exception)
        {
            hook = null;
            Status = "Emote listener unavailable on this game version";
            log.Warning(exception, "Emote hook could not be created");
        }
    }

    private delegate void EmoteDelegate(ulong unknown, ulong instigatorAddress, ushort emoteId, ulong targetId, ulong unknown2);

    public string Status { get; }
    public bool Available => hook is not null;

    public void Dispose()
    {
        hook?.Dispose();
    }

    private void OnEmote(ulong unknown, ulong instigatorAddress, ushort emoteId, ulong targetId, ulong unknown2)
    {
        try
        {
            if (configuration.EmoteTriggers && configuration.TriggersOn && configuration.Rules.Count > 0)
            {
                Forward(instigatorAddress, emoteId, targetId);
            }
        }
        catch (Exception exception)
        {
            log.Error(exception, "Reading an emote failed");
        }

        hook!.Original(unknown, instigatorAddress, emoteId, targetId, unknown2);
    }

    private void Forward(ulong instigatorAddress, ushort emoteId, ulong targetId)
    {
        var local = objectTable.LocalPlayer;
        if (local is null)
        {
            return;
        }

        var instigator = objectTable.FirstOrDefault(o => (ulong)o.Address == instigatorAddress) as IPlayerCharacter;
        if (instigator is null)
        {
            return;
        }

        var instigatorIsSelf = instigator.GameObjectId == local.GameObjectId;
        var targetIsSelf = targetId == local.GameObjectId;
        if (!instigatorIsSelf && !targetIsSelf)
        {
            return;
        }

        var targetName = string.Empty;
        if (targetId != NoTarget && targetId != 0)
        {
            targetName = objectTable.FirstOrDefault(o => o.GameObjectId == targetId)?.Name.TextValue ?? string.Empty;
        }

        controller.HandleEmote(new EmoteEvent(emoteId, instigator.Name.TextValue, targetName, instigatorIsSelf, targetIsSelf), DateTime.UtcNow);
    }
}
