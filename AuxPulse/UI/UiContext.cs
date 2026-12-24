using AuxPulse.Core;
using AuxPulse.Services;
using Dalamud.Plugin.Services;
using EmoteSheet = Lumina.Excel.Sheets.Emote;

namespace AuxPulse.UI;

public sealed class UiContext
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(750);

    private Dictionary<int, string>? emoteNames;
    private DateTime dirtySince = DateTime.MaxValue;

    public UiContext(
        Configuration configuration,
        PulseController controller,
        ButtplugLink link,
        PulseLoop loop,
        RemoteClientManager remote,
        EmoteSource emotes,
        SlappyPoller slappy,
        ActivityLog activity,
        IDataManager data,
        IPlayerState playerState,
        Action<string> panic)
    {
        Configuration = configuration;
        Controller = controller;
        Link = link;
        Loop = loop;
        Remote = remote;
        Emotes = emotes;
        Slappy = slappy;
        Activity = activity;
        Data = data;
        PlayerState = playerState;
        Panic = panic;
    }

    public Configuration Configuration { get; }
    public PulseController Controller { get; }
    public ButtplugLink Link { get; }
    public PulseLoop Loop { get; }
    public RemoteClientManager Remote { get; }
    public EmoteSource Emotes { get; }
    public SlappyPoller Slappy { get; }
    public ActivityLog Activity { get; }
    public IDataManager Data { get; }
    public IPlayerState PlayerState { get; }
    public Action<string> Panic { get; }
    public Action? OpenRemote { get; set; }
    public Action? OpenPad { get; set; }
    public Action? OpenHostPad { get; set; }

    public void Save()
    {
        dirtySince = DateTime.MaxValue;
        Configuration.Save();
    }

    public void MarkDirty()
    {
        if (dirtySince == DateTime.MaxValue)
        {
            dirtySince = DateTime.UtcNow;
        }
    }

    public void SaveIfDue(DateTime now)
    {
        if (dirtySince != DateTime.MaxValue && now - dirtySince >= SaveDelay)
        {
            Save();
        }
    }

    public void SaveIfDirty()
    {
        if (dirtySince != DateTime.MaxValue)
        {
            Save();
        }
    }

    public IReadOnlyDictionary<int, string> EmoteNames()
    {
        if (emoteNames is not null)
        {
            return emoteNames;
        }

        var names = new Dictionary<int, string>();
        try
        {
            var sheet = Data.GetExcelSheet<EmoteSheet>();
            if (sheet is not null)
            {
                foreach (var emote in sheet)
                {
                    var name = emote.Name.ExtractText();
                    if (name.Length > 0)
                    {
                        names[(int)emote.RowId] = name;
                    }
                }
            }
        }
        catch (Exception)
        {
            names.Clear();
        }

        emoteNames = names;
        return names;
    }

    public string EmoteName(int id)
    {
        return EmoteNames().TryGetValue(id, out var name) ? name : $"Emote {id}";
    }
}
