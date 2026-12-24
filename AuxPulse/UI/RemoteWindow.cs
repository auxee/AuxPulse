using System.Numerics;
using AuxPulse.Core.Remote;
using AuxPulse.Data;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AuxPulse.UI;

public sealed class RemoteWindow : Window
{
    private static readonly TimeSpan StaleStatus = TimeSpan.FromSeconds(2);

    private readonly UiContext context;
    private IDisposable? theme;
    private string code = string.Empty;
    private string name = string.Empty;
    private string? problem;

    public RemoteWindow(UiContext context)
        : base("AuxPulse Remote###AuxPulseRemote", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.context = context;
    }

    public override void PreDraw()
    {
        theme?.Dispose();
        theme = AuxTheme.Push();
        var scale = AuxTheme.Scale;
        ImGui.SetNextWindowSize(new Vector2(380f, 470f) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(340f, 300f) * scale, new Vector2(700f, 1000f) * scale);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void OnClose()
    {
        context.Remote.Partner.Silence();
    }

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var bar = AuxWidgets.TitleBar("Partner remote", Array.Empty<TitleBarAction>(), AuxWidgets.CloseButton);
        if (bar.Button == 0)
        {
            IsOpen = false;
        }

        if (!context.Configuration.AdultConfirmed)
        {
            UiControls.Muted("Open the main AuxPulse window and confirm you are 18 or older first.");
            return;
        }

        var remote = context.Remote;
        if (remote.Role == RemoteRole.Host)
        {
            UiControls.Muted("You are hosting a session. End it in the main window to use the partner remote.");
            return;
        }

        var partner = remote.Partner;
        if (remote.Role == RemoteRole.None || partner.State is PartnerState.Idle or PartnerState.Ended)
        {
            DrawJoin(now, partner);
            return;
        }

        if (partner.State is PartnerState.Joining or PartnerState.Waiting)
        {
            AuxWidgets.SectionLabel(UiText.Partner(partner.State));
            UiControls.Muted("Your partner has to allow you in on their side.");
            if (remote.Status.Length > 0)
            {
                UiControls.Muted($"Relay: {remote.Status}");
            }

            if (AuxWidgets.TextButton("Cancel"))
            {
                remote.EndSession("Cancelled", now);
            }

            return;
        }

        DrawControls(now, partner, remote);
    }

    private void DrawJoin(DateTime now, PartnerRemote partner)
    {
        AuxWidgets.SectionLabel("Join a partner", "Your partner gets a code in their AuxPulse Remote tab and sends it to you.");
        if (partner.State == PartnerState.Ended && partner.EndReason.Length > 0)
        {
            UiControls.Muted($"Last session: {partner.EndReason}");
        }

        UiControls.Field("Code", 90f);
        if (AuxWidgets.InputTextWithHint("##auxPulseJoinCode", "ABC123", ref code, 12))
        {
            code = code.ToUpperInvariant();
        }

        UiControls.Field("Your name", 90f);
        AuxWidgets.InputTextWithHint("##auxPulseJoinName", "Shown to your partner", ref name, 32);

        if (context.Configuration.Remote.RelayUrl.Length == 0)
        {
            UiControls.Problem("Set the relay address in the main window's Remote tab first.");
        }

        var ready = PairingCode.IsWellFormed(code) && context.Configuration.Remote.RelayUrl.Length > 0;
        if (UiControls.Button("Join", true, ready))
        {
            var shownName = name.Trim().Length > 0 ? name.Trim() : DefaultName();
            problem = context.Remote.Join(code, shownName, now);
            if (problem is null)
            {
                code = string.Empty;
            }
        }

        if (problem is not null)
        {
            UiControls.Problem(problem);
        }
    }

    private void DrawControls(DateTime now, PartnerRemote partner, RemoteClientManager remote)
    {
        var status = partner.LastStatus;
        var fresh = status is not null && now - partner.LastStatusAt < StaleStatus;

        AuxWidgets.StatusChip(fresh ? "Live" : "No signal", fresh);
        ImGui.SameLine();
        if (status is not null)
        {
            AuxWidgets.StatusChip($"Now {UiText.Percent(status.AppliedLevel)}", status.AppliedLevel > 0.0005);
            ImGui.SameLine();
            AuxWidgets.StatusChip($"Max {UiText.Percent(status.Cap)}", false);
        }

        if (status is not null)
        {
            if (status.Panic)
            {
                UiControls.Problem("Your partner pressed their stop. Nothing will move.");
            }
            else if (status.HostPaused)
            {
                UiControls.Muted("Your partner paused you.");
            }

            var left = RemoteCodec.FromUnixMs(status.ExpiresAtMs);
            UiControls.Muted($"{status.ToyCount} toy(s). {UiText.Remaining(left, now)} left.");
        }

        UiControls.Gap(6f);
        if (AuxWidgets.TextButton("Open drag pad##auxPulseOpenPad", true))
        {
            context.OpenPad?.Invoke();
        }

        ImGui.SameLine();
        AuxWidgets.Hint("Drag up for stronger, down for softer. Your partner sees your trail live on their screen.");

        UiControls.Gap(6f);
        AuxWidgets.SectionLabel("Strength");
        var level = partner.Level;
        ImGui.SetNextItemWidth(-1f);
        if (UiControls.PercentSlider("##auxPulseRemoteLevel", ref level))
        {
            partner.Level = level;
        }

        UiControls.Gap(4f);
        AuxWidgets.SectionLabel("Pattern");
        var index = 0;
        foreach (var kind in UiText.Patterns)
        {
            if (index % 3 != 0)
            {
                ImGui.SameLine();
            }

            var selected = kind == PatternKind.Steady ? partner.Pattern is null : partner.Pattern == kind;
            if (AuxWidgets.TextButton(UiText.Pattern(kind) + "##auxPulseRemotePattern" + kind, selected))
            {
                partner.Pattern = kind == PatternKind.Steady ? null : kind;
            }

            index++;
        }

        UiControls.Gap(4f);
        AuxWidgets.TextButton("Hold for max##auxPulseHoldMax", partner.HoldMax);
        partner.HoldMax = ImGui.IsItemActive();
        ImGui.SameLine();
        if (AuxWidgets.TextButton(partner.Paused ? "Resume" : "Pause"))
        {
            partner.Paused = !partner.Paused;
        }

        ImGui.SameLine();
        if (AuxWidgets.TextButton("Stop"))
        {
            partner.Silence();
        }

        if (status?.TakeoverAllowed == true)
        {
            var takeover = partner.Takeover;
            if (AuxWidgets.Checkbox("Take over (silence their triggers)##auxPulseRemoteTakeover", ref takeover))
            {
                partner.Takeover = takeover;
            }
        }
        else
        {
            partner.Takeover = false;
        }

        UiControls.Gap(8f);
        if (AuxWidgets.TextButton("Leave session", true))
        {
            remote.EndSession("Partner left", now);
        }
    }

    private string DefaultName()
    {
        return context.PlayerState.IsLoaded ? context.PlayerState.CharacterName : "Partner";
    }
}
