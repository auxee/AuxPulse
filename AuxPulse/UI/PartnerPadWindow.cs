using System.Numerics;
using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AuxPulse.UI;

public sealed class PartnerPadWindow : Window
{
    private static readonly TimeSpan StaleStatus = TimeSpan.FromSeconds(2);

    private readonly UiContext context;
    private readonly PadHistory graph = new(TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(100));
    private readonly PadHistory trail = new(TimeSpan.FromMilliseconds(1200), TimeSpan.FromMilliseconds(16));
    private IDisposable? theme;
    private bool dropOnRelease;

    public PartnerPadWindow(UiContext context)
        : base("AuxPulse Drag Pad###AuxPulsePartnerPad", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.context = context;
    }

    public override void OnOpen()
    {
        graph.Clear();
        trail.Clear();
        context.Remote.Partner.PadOpen = true;
    }

    public override void OnClose()
    {
        var partner = context.Remote.Partner;
        partner.PadOpen = false;
        partner.Silence();
    }

    public override void PreDraw()
    {
        theme?.Dispose();
        theme = AuxTheme.Push();
        var scale = AuxTheme.Scale;
        ImGui.SetNextWindowSize(new Vector2(380f, 600f) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(300f, 420f) * scale, new Vector2(900f, 1400f) * scale);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var bar = AuxWidgets.TitleBar("Drag pad", Array.Empty<TitleBarAction>(), AuxWidgets.CloseButton);
        if (bar.Button == 0)
        {
            IsOpen = false;
            return;
        }

        var remote = context.Remote;
        var partner = remote.Partner;
        if (!context.Configuration.AdultConfirmed || remote.Role != RemoteRole.Partner || partner.State != PartnerState.Active)
        {
            IsOpen = false;
            return;
        }

        partner.PadOpen = true;
        var status = partner.LastStatus;
        var fresh = status is not null && now - partner.LastStatusAt < StaleStatus;
        var cap = status is { Cap: > Levels.Epsilon } ? status.Cap : 1.0;

        AuxWidgets.StatusChip(fresh ? "Live" : "No signal", fresh);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Their toys {UiText.Percent(status?.AppliedLevel ?? 0)}", (status?.AppliedLevel ?? 0) > Levels.Epsilon);
        ImGui.SameLine();
        AuxWidgets.StatusChip($"Max {UiText.Percent(cap)}", false);

        if (status is { Panic: true })
        {
            UiControls.Problem("Your partner pressed their stop. Nothing will move.");
        }
        else if (status is { HostPaused: true })
        {
            UiControls.Muted("Your partner paused you.");
        }

        graph.Add(now, partner.Level, status?.AppliedLevel ?? 0);
        UiControls.Gap(4f);
        PadDrawing.Graph("##auxPulsePadGraph", 90f, graph, now);
        PadDrawing.Legend("You", "Their toys");
        UiControls.Gap(4f);

        var footer = ImGui.GetFrameHeightWithSpacing() * 2f + 8f * AuxTheme.Scale;
        var (min, max) = PadDrawing.Surface("##auxPulsePad", footer);
        if (ImGui.IsItemActive())
        {
            var mouse = ImGui.GetMousePos();
            var radius = 22f * AuxTheme.Scale;
            var x = Levels.Clamp01((mouse.X - min.X - radius) / Math.Max(1f, max.X - min.X - radius * 2f));
            var y = Levels.Clamp01((max.Y - radius - mouse.Y) / Math.Max(1f, max.Y - min.Y - radius * 2f));
            partner.PadX = x;
            partner.Level = y * cap;
            partner.Pattern = null;
            partner.HoldMax = false;
            partner.PadDown = true;
        }
        else if (partner.PadDown)
        {
            partner.PadDown = false;
            if (dropOnRelease)
            {
                partner.Level = 0;
            }
        }

        var knobY = Levels.Clamp01(partner.Level / cap);
        trail.Add(now, partner.PadX, knobY);
        PadDrawing.DrawSurface(min, max, $"Max {UiText.Percent(cap)}", trail, now, partner.PadX, knobY, UiText.Percent(Math.Min(partner.Level, cap)), partner.PadDown, fresh);

        UiControls.Gap(4f);
        AuxWidgets.Checkbox("Drop to zero when I let go##auxPulsePadDrop", ref dropOnRelease);
        if (AuxWidgets.TextButton("Stop##auxPulsePadStop", true))
        {
            partner.Silence();
        }

        ImGui.SameLine();
        if (AuxWidgets.TextButton(partner.Paused ? "Resume##auxPulsePadPause" : "Pause##auxPulsePadPause"))
        {
            partner.Paused = !partner.Paused;
        }

        ImGui.SameLine();
        if (AuxWidgets.TextButton("Leave session##auxPulsePadLeave"))
        {
            remote.EndSession("Partner left", now);
        }
    }
}
