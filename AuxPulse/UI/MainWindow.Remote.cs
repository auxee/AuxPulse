using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;

namespace AuxPulse.UI;

public sealed partial class MainWindow
{
    private string? remoteProblem;

    private sealed record HostView(
        HostSessionState State,
        string Code,
        DateTime CodeExpiresAt,
        string PartnerName,
        DateTime SessionExpiresAt,
        DateTime BlockedUntil,
        bool HostPaused,
        string LastEvent,
        bool PartnerInControl);

    private void DrawRemote(DateTime now)
    {
        const float caption = 140f;
        var remote = context.Remote;
        var host = Controller.WithLock(guard => new HostView(
            guard.State,
            guard.PairingCode,
            guard.CodeExpiresAt,
            guard.PartnerName,
            guard.SessionExpiresAt,
            guard.BlockedUntil,
            guard.HostPaused,
            guard.LastEvent,
            guard.PartnerHasControl(now)));

        AuxWidgets.SectionLabel("Relay", "Both of you enter the same wss:// relay address. The host shares it along with the pairing code.");
        UiControls.Field("Relay address", caption);
        var relay = Config.Remote.RelayUrl;
        if (AuxWidgets.InputTextWithHint("##auxPulseRelay", "wss://relay.example/auxpulse", ref relay, 300))
        {
            Config.Remote.RelayUrl = relay.Trim();
            context.MarkDirty();
        }

        var relayProblem = Config.Remote.RelayUrl.Length == 0 ? null : RemoteClientManager.ValidateRelay(Config.Remote.RelayUrl);
        if (relayProblem is not null)
        {
            UiControls.Problem(relayProblem);
        }

        if (remote.Status.Length > 0)
        {
            UiControls.Muted($"Relay: {remote.Status}");
        }

        UiControls.Gap(8f);
        AuxWidgets.SectionLabel("Let a partner control your toys");
        DrawHostSession(now, host, remote);

        UiControls.Gap(8f);
        AuxWidgets.SectionLabel("Your partner's limits", "These are enforced on your PC. Your partner cannot change them.");
        UiControls.Field("Max strength", caption);
        var cap = Config.Remote.SessionCap;
        if (UiControls.PercentSlider("##auxPulseSessionCap", ref cap))
        {
            Config.Remote.SessionCap = cap;
            context.MarkDirty();
        }

        UiControls.Field("Session length (min)", caption);
        var minutes = Config.Remote.SessionMinutes;
        if (AuxWidgets.DragInt("##auxPulseSessionMinutes", ref minutes, 1f, Bounds.MinSessionMinutes, Bounds.MaxSessionMinutes))
        {
            Config.Remote.SessionMinutes = Bounds.ClampSessionMinutes(minutes);
            context.MarkDirty();
        }

        UiControls.Field("Ramp-up (per s)", caption);
        var ramp = (float)Config.Remote.RampPerSecond;
        if (AuxWidgets.DragFloat("##auxPulseRemoteRamp", ref ramp, 0.05f, (float)Bounds.MinRamp, (float)Bounds.MaxRamp))
        {
            Config.Remote.RampPerSecond = Bounds.ClampRamp(ramp);
            context.MarkDirty();
        }

        UiControls.Field("Signal timeout (ms)", caption);
        var deadMan = Config.Remote.DeadManMs;
        if (AuxWidgets.DragInt("##auxPulseDeadMan", ref deadMan, 5f, Bounds.MinDeadManMs, Bounds.MaxDeadManMs))
        {
            Config.Remote.DeadManMs = Bounds.ClampDeadMan(deadMan);
            context.MarkDirty();
        }

        ImGui.SameLine();
        AuxWidgets.Hint("If your partner's signal stops for this long, their part drops to zero.");

        UiControls.Field("Safeword lock (s)", caption);
        var lockSeconds = Config.Remote.SafewordCooldownSeconds;
        if (AuxWidgets.DragInt("##auxPulseSafewordLock", ref lockSeconds, 1f, Bounds.MinSafewordSeconds, Bounds.MaxSafewordSeconds))
        {
            Config.Remote.SafewordCooldownSeconds = Bounds.ClampSafeword(lockSeconds);
            context.MarkDirty();
        }

        var takeover = Config.Remote.AllowTakeover;
        if (AuxWidgets.Checkbox("Allow takeover (partner can silence your triggers)##auxPulseTakeover", ref takeover))
        {
            Config.Remote.AllowTakeover = takeover;
            context.MarkDirty();
        }

        UiControls.Gap(8f);
        AuxWidgets.SectionLabel("Control someone else's toys");
        UiControls.Muted("Open the partner remote to join a session with the code your partner gives you.");
        if (UiControls.Button("Open partner remote", false, remote.Role != RemoteRole.Host))
        {
            context.OpenRemote?.Invoke();
        }
    }

    private void DrawHostSession(DateTime now, HostView host, RemoteClientManager remote)
    {
        if (now < host.BlockedUntil)
        {
            UiControls.Problem($"Locked after the safeword. You can host again in {UiText.Remaining(host.BlockedUntil, now)}.");
            return;
        }

        if (remote.Role == RemoteRole.Partner)
        {
            UiControls.Muted("You are controlling someone else right now. Leave that session to host.");
            return;
        }

        UiControls.Muted(UiText.HostState(host.State));
        switch (host.State)
        {
            case HostSessionState.Idle:
                if (host.LastEvent.Length > 0)
                {
                    UiControls.Muted(host.LastEvent);
                }

                if (UiControls.Button("Get a pairing code", true, Config.Remote.RelayUrl.Length > 0 && !Controller.PanicEngaged))
                {
                    context.SaveIfDirty();
                    remoteProblem = remote.StartHosting(now);
                }

                break;

            case HostSessionState.CodeIssued:
                using (AuxFonts.PushBold())
                {
                    ImGui.TextUnformatted(host.Code);
                }

                ImGui.SameLine();
                if (AuxWidgets.TextButton("Copy"))
                {
                    ImGui.SetClipboardText(host.Code);
                }

                UiControls.Muted($"Send this code to your partner. It works once and expires in {UiText.Remaining(host.CodeExpiresAt, now)}.");
                if (AuxWidgets.TextButton("Cancel"))
                {
                    remote.EndSession("Cancelled", now);
                }

                break;

            case HostSessionState.PendingApproval:
                ImGui.TextWrapped($"\"{host.PartnerName}\" wants to control your toys (up to {UiText.Percent(Config.Remote.SessionCap)}, for {Config.Remote.SessionMinutes} min).");
                if (AuxWidgets.TextButton("Allow", true))
                {
                    remote.Approve(now);
                }

                ImGui.SameLine();
                if (AuxWidgets.TextButton("Decline"))
                {
                    remote.Deny(now);
                }

                break;

            case HostSessionState.Active:
                ImGui.TextWrapped($"{host.PartnerName} is connected. {UiText.Remaining(host.SessionExpiresAt, now)} left.");
                UiControls.Muted(host.PartnerInControl ? "They are sending a signal now." : host.HostPaused ? "You paused their control." : "No live signal from them right now.");
                if (AuxWidgets.TextButton(host.HostPaused ? "Let them continue" : "Pause them"))
                {
                    var paused = !host.HostPaused;
                    Controller.WithLock(guard =>
                    {
                        guard.SetHostPaused(paused);
                        return true;
                    });
                }

                ImGui.SameLine();
                if (AuxWidgets.TextButton("End session"))
                {
                    remote.EndSession("Host ended the session", now);
                }

                ImGui.SameLine();
                if (AuxWidgets.TextButton("Safeword", true))
                {
                    context.Panic("Safeword");
                }

                if (Controller.Remote.PartnerPadOpen)
                {
                    UiControls.Muted($"{host.PartnerName} is using the drag pad.");
                    if (AuxWidgets.TextButton("Show their drag pad"))
                    {
                        context.OpenHostPad?.Invoke();
                    }
                }

                break;
        }

        if (remoteProblem is not null && host.State == HostSessionState.Idle)
        {
            UiControls.Problem(remoteProblem);
        }
    }
}
