using System.Numerics;
using AuxPulse.Core;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AuxPulse.UI;

public sealed partial class MainWindow : Window
{
    private static readonly string[] TabLabels = { "Toys", "Triggers", "Remote", "Safety", "Activity" };
    private static readonly TitleBarAction[] TitleActions = { new("Stop all", true) };

    private readonly UiContext context;
    private IDisposable? theme;
    private int tab;

    public MainWindow(UiContext context)
        : base("AuxPulse###AuxPulseMain", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.context = context;
    }

    private Configuration Config => context.Configuration;

    private PulseController Controller => context.Controller;

    public override void PreDraw()
    {
        theme?.Dispose();
        theme = AuxTheme.Push();
        var scale = AuxTheme.Scale;
        ImGui.SetNextWindowSize(new Vector2(560f, 640f) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(460f, 380f) * scale, new Vector2(1200f, 1600f) * scale);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void OnClose()
    {
        context.SaveIfDirty();
    }

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var bar = AuxWidgets.TitleBar("AuxPulse", Config.AdultConfirmed ? TitleActions : Array.Empty<TitleBarAction>(), AuxWidgets.CloseButton);
        if (bar.Action == 0)
        {
            context.Panic("Stop all button");
        }

        if (bar.Button == 0)
        {
            IsOpen = false;
        }

        if (!Config.AdultConfirmed)
        {
            DrawAdultGate();
            return;
        }

        DrawStatus(now);
        UiControls.Gap(4f);
        tab = AuxWidgets.Tabs("##auxPulseTabs", TabLabels, tab);
        UiControls.Gap(4f);

        if (ImGui.BeginChild("##auxPulseBody", ImGui.GetContentRegionAvail(), false))
        {
            switch (tab)
            {
                case 0:
                    DrawToys(now);
                    break;
                case 1:
                    DrawTriggers(now);
                    break;
                case 2:
                    DrawRemote(now);
                    break;
                case 3:
                    DrawSafety(now);
                    break;
                default:
                    DrawActivity();
                    break;
            }
        }

        ImGui.EndChild();
        context.SaveIfDue(now);
    }

    private void DrawAdultGate()
    {
        AuxWidgets.SectionLabel("Adults only");
        ImGui.TextWrapped("AuxPulse controls adult toys through Intiface Central. It is meant for consenting adults (18+) only.");
        UiControls.Gap();
        ImGui.TextWrapped("Everything stays on this PC unless you choose to start a partner remote session. The stop key and the Stop all button always win.");
        UiControls.Gap(10f);
        if (AuxWidgets.TextButton("I am 18 or older, continue", true))
        {
            Config.AdultConfirmed = true;
            context.Save();
        }
    }

    private void DrawStatus(DateTime now)
    {
        var connected = context.Link.State == LinkState.Connected;
        var linkText = context.Link.State switch
        {
            LinkState.Connected => $"Intiface: {context.Link.DeviceCount} toy(s)",
            LinkState.Connecting => "Intiface: connecting",
            _ => "Intiface: off",
        };
        AuxWidgets.StatusChip(linkText, connected);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Control: {UiText.Owner(Controller.Owner)}", Controller.Owner is not ControlOwner.Idle and not ControlOwner.Panic and not ControlOwner.Paused and not ControlOwner.Suspended);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Peak {UiText.Percent(Controller.PeakLevel)}", Controller.PeakLevel > Levels.Epsilon);

        if (Controller.PanicEngaged)
        {
            UiControls.Problem($"Panic stop is on ({Controller.PanicReason}). Nothing will move until you clear it.");
            if (AuxWidgets.TextButton("Clear panic stop", true))
            {
                Controller.ResetPanic(now);
            }

            return;
        }

        if (Controller.SuspendReason is { } reason)
        {
            UiControls.Muted($"On hold: {reason}. Output resumes on its own when this ends.");
        }

        var paused = Controller.Paused;
        if (AuxWidgets.TextButton(paused ? "Resume" : "Pause"))
        {
            Controller.SetPaused(!paused, now);
        }

        ImGui.SameLine();
        UiControls.Muted(paused ? "Paused: triggers and your partner are ignored." : "Stop key: " + PanicKeyText());
    }

    private void DrawActivity()
    {
        if (UiControls.SectionWithButton("Recent activity", "Newest first. Only kept while the game is open.", "Clear"))
        {
            context.Activity.Clear();
        }

        var entries = context.Activity.Snapshot();
        if (entries.Count == 0)
        {
            UiControls.Muted("Nothing yet.");
            return;
        }

        if (!AuxWidgets.BeginTable("##auxPulseActivity", 2, true))
        {
            return;
        }

        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 70f * AuxTheme.Scale);
        ImGui.TableSetupColumn("What happened", ImGuiTableColumnFlags.WidthStretch);
        AuxWidgets.TableHeaderRow("activity", Array.Empty<string>());
        foreach (var entry in entries)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            UiControls.Muted(entry.At.ToLocalTime().ToString("HH:mm:ss"));
            ImGui.TableNextColumn();
            if (entry.Problem)
            {
                UiControls.Problem(entry.Text);
            }
            else
            {
                ImGui.TextWrapped(entry.Text);
            }
        }

        ImGui.EndTable();
    }

    private string PanicKeyText()
    {
        var safety = Config.Safety;
        var parts = new List<string>();
        if (safety.PanicCtrl)
        {
            parts.Add("Ctrl");
        }

        if (safety.PanicShift)
        {
            parts.Add("Shift");
        }

        if (safety.PanicAlt)
        {
            parts.Add("Alt");
        }

        parts.Add(UiKeys.Name(safety.PanicKey));
        return string.Join(" + ", parts);
    }
}
