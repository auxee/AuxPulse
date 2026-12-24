using AuxPulse.Core;
using AuxPulse.Services;
using AuxPulse.UI;
using AuxUi;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AuxPulse;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/auxpulse";
    private const string Usage = "/auxpulse [stop | reset | pause | resume | connect | disconnect | remote | status]";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem windowSystem = new("AuxPulse");
    private readonly Configuration configuration;
    private readonly ActivityLog activity = new();
    private readonly PulseController controller;
    private readonly ButtplugLink link = new();
    private readonly PulseLoop loop;
    private readonly ChatSource chat;
    private readonly EmoteSource emotes;
    private readonly SlappyPoller slappy;
    private readonly RemoteClientManager remote;
    private readonly MainWindow mainWindow;
    private readonly RemoteWindow remoteWindow;
    private readonly PartnerPadWindow partnerPadWindow;
    private readonly HostPadWindow hostPadWindow;
    private bool panicKeyWasDown;
    private bool partnerPadWasOpen;

    public Plugin()
    {
        configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        configuration.Initialize(PluginInterface);
        AuxFonts.Initialize(PluginInterface);

        controller = new PulseController(configuration, activity);
        loop = new PulseLoop(configuration, controller, link, activity, Log);
        chat = new ChatSource(ChatGui, PlayerState, configuration, controller, Log);
        emotes = new EmoteSource(Interop, ObjectTable, configuration, controller, Log);
        slappy = new SlappyPoller(new SlappyIpcBridge(PluginInterface), PlayerState, configuration, controller, activity, Log);
        remote = new RemoteClientManager(configuration, controller, link, activity, Log);

        var context = new UiContext(configuration, controller, link, loop, remote, emotes, slappy, activity, DataManager, PlayerState, Panic);
        mainWindow = new MainWindow(context);
        remoteWindow = new RemoteWindow(context);
        partnerPadWindow = new PartnerPadWindow(context);
        hostPadWindow = new HostPadWindow(context);
        context.OpenRemote = () => remoteWindow.IsOpen = true;
        context.OpenPad = () => partnerPadWindow.IsOpen = true;
        context.OpenHostPad = () => hostPadWindow.IsOpen = true;
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(remoteWindow);
        windowSystem.AddWindow(partnerPadWindow);
        windowSystem.AddWindow(hostPadWindow);

        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMain;

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = $"Open AuxPulse. {Usage}",
        });
    }

    public void Dispose()
    {
        CommandManager.RemoveHandler(CommandName);
        Framework.Update -= OnFrameworkUpdate;
        ClientState.Logout -= OnLogout;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMain;
        windowSystem.RemoveAllWindows();

        chat.Dispose();
        emotes.Dispose();
        remote.Dispose();
        loop.Dispose();
        AuxFonts.Dispose();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        loop.Heartbeat.Beat(now);
        controller.SetGameBlock(GameBlock(), now);
        CheckPanicKey(now);
        slappy.Update(now);
        remote.Update(now);
        FollowPartnerPad();
    }

    private void FollowPartnerPad()
    {
        var open = remote.Role == RemoteRole.Host && controller.Remote.PartnerPadOpen;
        if (open && !partnerPadWasOpen)
        {
            hostPadWindow.IsOpen = true;
        }
        else if (!open && partnerPadWasOpen)
        {
            hostPadWindow.IsOpen = false;
        }

        partnerPadWasOpen = open;
    }

    private string? GameBlock()
    {
        if (!ClientState.IsLoggedIn)
        {
            return "Logged out";
        }

        if (Condition[ConditionFlag.BetweenAreas] || Condition[ConditionFlag.BetweenAreas51])
        {
            return "Loading screen";
        }

        return null;
    }

    private void CheckPanicKey(DateTime now)
    {
        var safety = configuration.Safety;
        if (safety.PanicKey <= 0 || !KeyState.IsVirtualKeyValid(safety.PanicKey))
        {
            return;
        }

        var down = KeyState[safety.PanicKey]
            && (!safety.PanicCtrl || KeyState[VirtualKey.CONTROL])
            && (!safety.PanicShift || KeyState[VirtualKey.SHIFT])
            && (!safety.PanicAlt || KeyState[VirtualKey.MENU]);
        if (down && !panicKeyWasDown)
        {
            Panic("Panic key");
        }

        panicKeyWasDown = down;
    }

    private void Panic(string reason)
    {
        var now = DateTime.UtcNow;
        var envelope = controller.Panic(now, reason);
        loop.StopAll();
        if (remote.Role == RemoteRole.Host)
        {
            remote.SendSafeword(envelope);
        }
        else if (remote.Role == RemoteRole.Partner)
        {
            remote.EndSession("Safeword", now);
        }
    }

    private void OnLogout(int type, int code)
    {
        loop.StopAll();
        remote.EndSession("Logged out", DateTime.UtcNow);
    }

    private void OnCommand(string command, string args)
    {
        var now = DateTime.UtcNow;
        switch (args.Trim().ToLowerInvariant())
        {
            case "":
                ToggleMain();
                break;
            case "stop":
            case "panic":
                Panic("Command");
                Print("Everything stopped. Use /auxpulse reset when you are ready again.");
                break;
            case "reset":
                controller.ResetPanic(now);
                Print("Panic stop cleared.");
                break;
            case "pause":
                controller.SetPaused(true, now);
                Print("Paused.");
                break;
            case "resume":
                controller.SetPaused(false, now);
                Print("Resumed.");
                break;
            case "connect" when !configuration.AdultConfirmed || !configuration.SlappyToysOffConfirmed:
                mainWindow.IsOpen = true;
                Print("Confirm the two checks in the AuxPulse window first.");
                break;
            case "connect":
                loop.Connect();
                Print("Connecting to Intiface Central.");
                break;
            case "disconnect":
                loop.Disconnect();
                Print("Disconnecting.");
                break;
            case "remote":
                remoteWindow.Toggle();
                break;
            case "status":
                Print(StatusLine());
                break;
            default:
                Print($"Usage: {Usage}");
                break;
        }
    }

    private string StatusLine()
    {
        var connection = link.State switch
        {
            LinkState.Connected => $"connected, {link.DeviceCount} device(s)",
            LinkState.Connecting => "connecting",
            _ => "not connected",
        };
        var state = controller.PanicEngaged ? "panic stop on" : controller.Paused ? "paused" : controller.SuspendReason ?? "ready";
        return $"Intiface {connection}. Output {state}. Control: {UiText.Owner(controller.Owner)}. Cap {configuration.Safety.GlobalCap:P0}.";
    }

    private static void Print(string text)
    {
        ChatGui.Print(text, "AuxPulse");
    }

    private void ToggleMain()
    {
        mainWindow.Toggle();
    }
}
