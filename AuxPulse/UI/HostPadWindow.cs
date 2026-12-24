using System.Numerics;
using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AuxPulse.UI;

public sealed class HostPadWindow : Window
{
    private readonly UiContext context;
    private readonly PadHistory graph = new(TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(100));
    private readonly PadHistory trail = new(TimeSpan.FromMilliseconds(1200), TimeSpan.FromMilliseconds(16));
    private IDisposable? theme;

    public HostPadWindow(UiContext context)
        : base("AuxPulse Partner Pad###AuxPulseHostPad", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.context = context;
    }

    private sealed record View(PadSnapshot? Pad, string PartnerName, bool HostPaused, double Cap);

    public override void OnOpen()
    {
        graph.Clear();
        trail.Clear();
    }

    public override void PreDraw()
    {
        theme?.Dispose();
        theme = AuxTheme.Push();
        var scale = AuxTheme.Scale;
        ImGui.SetNextWindowSize(new Vector2(360f, 560f) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(300f, 400f) * scale, new Vector2(900f, 1400f) * scale);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var controller = context.Controller;
        var view = controller.WithLock(guard => new View(guard.Pad(now), guard.PartnerName, guard.HostPaused, guard.SessionCap));
        var bar = AuxWidgets.TitleBar($"{view.PartnerName}'s drag pad", Array.Empty<TitleBarAction>(), AuxWidgets.CloseButton);
        if (bar.Button == 0)
        {
            IsOpen = false;
            return;
        }

        if (view.Pad is not { } pad || context.Remote.Role != RemoteRole.Host)
        {
            IsOpen = false;
            return;
        }

        var cap = view.Cap > Levels.Epsilon ? view.Cap : 1.0;
        var applied = controller.PeakLevel;
        AuxWidgets.StatusChip(pad.Live ? "Live" : "No signal", pad.Live);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Your toys {UiText.Percent(applied)}", applied > Levels.Epsilon);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Max {UiText.Percent(cap)}", false);

        if (controller.PanicEngaged)
        {
            UiControls.Problem("Your stop is on. Nothing will move.");
        }
        else if (view.HostPaused)
        {
            UiControls.Muted("You paused them.");
        }

        var asked = pad.Live ? Math.Min(pad.Level, cap) : 0;
        graph.Add(now, asked, applied);
        UiControls.Gap(4f);
        PadDrawing.Graph("##auxPulseHostPadGraph", 90f, graph, now);
        PadDrawing.Legend(view.PartnerName, "Your toys");
        UiControls.Gap(4f);

        var footer = ImGui.GetFrameHeightWithSpacing() + 8f * AuxTheme.Scale;
        var (min, max) = PadDrawing.Surface("##auxPulseHostPad", footer);
        var knobY = Levels.Clamp01(pad.Level / cap);
        trail.Add(now, pad.X, knobY);
        PadDrawing.DrawSurface(min, max, $"Max {UiText.Percent(cap)}", trail, now, pad.X, knobY, UiText.Percent(asked), pad.Down, pad.Live);

        UiControls.Gap(4f);
        if (AuxWidgets.TextButton(view.HostPaused ? "Let them continue##auxPulseHostPadPause" : "Pause them##auxPulseHostPadPause"))
        {
            var paused = !view.HostPaused;
            controller.WithLock(guard =>
            {
                guard.SetHostPaused(paused);
                return true;
            });
        }

        ImGui.SameLine();
        if (AuxWidgets.TextButton("End session##auxPulseHostPadEnd"))
        {
            context.Remote.EndSession("Host ended the session", now);
        }

        ImGui.SameLine();
        if (AuxWidgets.TextButton("Safeword##auxPulseHostPadSafeword", true))
        {
            context.Panic("Safeword");
        }
    }
}
