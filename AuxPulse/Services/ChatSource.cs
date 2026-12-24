using AuxPulse.Core;
using Dalamud.Game.Chat;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;

namespace AuxPulse.Services;

public sealed class ChatSource : IDisposable
{
    private readonly IChatGui chatGui;
    private readonly IPlayerState playerState;
    private readonly Configuration configuration;
    private readonly PulseController controller;
    private readonly IPluginLog log;

    public ChatSource(IChatGui chatGui, IPlayerState playerState, Configuration configuration, PulseController controller, IPluginLog log)
    {
        this.chatGui = chatGui;
        this.playerState = playerState;
        this.configuration = configuration;
        this.controller = controller;
        this.log = log;
        chatGui.ChatMessage += OnChatMessage;
    }

    public void Dispose()
    {
        chatGui.ChatMessage -= OnChatMessage;
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (!configuration.ChatTriggers || !configuration.TriggersOn || configuration.Rules.Count == 0)
        {
            return;
        }

        try
        {
            var player = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
            var sender = player?.PlayerName ?? message.Sender.TextValue;
            var self = playerState.IsLoaded ? playerState.CharacterName : string.Empty;
            var fromSelf = self.Length > 0 && string.Equals(sender, self, StringComparison.OrdinalIgnoreCase);
            var chat = new ChatEvent((int)message.LogKind, sender, message.Message.TextValue, fromSelf);
            controller.HandleChat(chat, DateTime.UtcNow);
        }
        catch (Exception exception)
        {
            log.Error(exception, "Reading a chat message failed");
        }
    }
}
