using AuxPulse.Core;
using AuxPulse.Core.Slappy;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace AuxPulse.Services;

public sealed class SlappyIpcBridge : ISlappyBridge
{
    public const string VersionGate = "GrabbySlappy.Api.Version";
    public const string EventsPollGate = "GrabbySlappy.Events.Poll";

    private readonly ICallGateSubscriber<int> version;
    private readonly ICallGateSubscriber<long, string> poll;

    public SlappyIpcBridge(IDalamudPluginInterface pluginInterface)
    {
        version = pluginInterface.GetIpcSubscriber<int>(VersionGate);
        poll = pluginInterface.GetIpcSubscriber<long, string>(EventsPollGate);
    }

    public int LastVersion { get; private set; }

    public bool IsAvailable()
    {
        if (!version.HasFunction || !poll.HasFunction)
        {
            return false;
        }

        LastVersion = version.InvokeFunc();
        return true;
    }

    public string? Poll(long sinceSeq)
    {
        return poll.InvokeFunc(sinceSeq);
    }
}

public sealed class SlappyPoller
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan RepeatNoteGap = TimeSpan.FromSeconds(2);

    private readonly Configuration configuration;
    private readonly PulseController controller;
    private readonly ActivityLog activity;
    private readonly IPluginLog log;
    private DateTime nextPoll = DateTime.MinValue;
    private string lastNote = string.Empty;
    private DateTime lastNoteAt = DateTime.MinValue;

    public SlappyPoller(ISlappyBridge bridge, IPlayerState playerState, Configuration configuration, PulseController controller, ActivityLog activity, IPluginLog log)
    {
        this.configuration = configuration;
        this.controller = controller;
        this.activity = activity;
        this.log = log;
        Source = new SlappyActionSource(bridge, () => playerState.IsLoaded ? playerState.CharacterName : string.Empty);
    }

    public SlappyActionSource Source { get; }
    public int Received { get; private set; }
    public string LastAction { get; private set; } = string.Empty;
    public DateTime LastActionAt { get; private set; } = DateTime.MinValue;

    public void Update(DateTime now)
    {
        if (!configuration.SlappyTriggers || now < nextPoll)
        {
            return;
        }

        nextPoll = now + Interval;
        try
        {
            foreach (var action in Source.Poll())
            {
                Received++;
                LastAction = SlappyNotes.Describe(action);
                LastActionAt = now;
                var fired = controller.HandleSlappy(action, now);
                if (fired.Count == 0)
                {
                    Note(now, $"{LastAction}: {SlappyNotes.WhyNothing(action, controller, configuration)}");
                }
            }
        }
        catch (Exception exception)
        {
            log.Error(exception, "Slappy and Grabby poll failed");
        }
    }

    private void Note(DateTime now, string text)
    {
        if (text == lastNote && now - lastNoteAt < RepeatNoteGap)
        {
            return;
        }

        lastNote = text;
        lastNoteAt = now;
        activity.Add(now, text);
    }
}
