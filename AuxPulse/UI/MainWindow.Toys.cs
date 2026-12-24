using AuxPulse.Data;
using AuxPulse.Services;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AuxPulse.UI;

public sealed partial class MainWindow
{
    private double manualLevel = 0.3;
    private PatternKind manualPattern = PatternKind.Steady;
    private string? manualDevice;

    private void DrawToys(DateTime now)
    {
        DrawConnection(now);
        UiControls.Gap(8f);
        DrawFeatures();
        UiControls.Gap(8f);
        DrawManual(now);
    }

    private void DrawConnection(DateTime now)
    {
        AuxWidgets.SectionLabel("Intiface Central", "Start Intiface Central on this PC and press Start Server there first.");

        if (!Config.SlappyToysOffConfirmed)
        {
            UiControls.Problem("Intiface only lets one app control your toys. If you use Slappy & Grabby, turn off its Toys connection first, or the two will fight over the same toys.");
        }

        var confirmed = Config.SlappyToysOffConfirmed;
        if (AuxWidgets.Checkbox("Slappy & Grabby's Toys connection is off (or I don't use it)##auxPulseSlappyOff", ref confirmed))
        {
            Config.SlappyToysOffConfirmed = confirmed;
            context.MarkDirty();
        }

        UiControls.Field("Address", 90f);
        var address = Config.IntifaceAddress;
        if (AuxWidgets.InputTextWithHint("##auxPulseAddress", Configuration.DefaultAddress, ref address, 200))
        {
            Config.IntifaceAddress = address.Trim();
            context.MarkDirty();
        }

        var link = context.Link;
        var state = link.State switch
        {
            LinkState.Connected => $"Connected. {link.DeviceCount} toy(s) found.",
            LinkState.Connecting => "Connecting...",
            _ when context.Loop.WantConnected && context.Loop.NextRetryAt > now => $"Not connected. Trying again in {Math.Ceiling((context.Loop.NextRetryAt - now).TotalSeconds):0}s.",
            _ => "Not connected.",
        };
        UiControls.Muted(state);
        if (link.LastError.Length > 0 && link.State != LinkState.Connected)
        {
            UiControls.Problem(link.LastError);
        }

        var busy = link.State != LinkState.Disconnected || context.Loop.WantConnected;
        if (UiControls.Button("Connect", true, !busy && Config.SlappyToysOffConfirmed))
        {
            context.SaveIfDirty();
            context.Loop.Connect();
        }

        ImGui.SameLine();
        if (UiControls.Button("Disconnect", false, busy))
        {
            context.Loop.Disconnect();
        }

        ImGui.SameLine();
        if (UiControls.Button("Reconnect", false, Config.SlappyToysOffConfirmed))
        {
            context.SaveIfDirty();
            context.Loop.Reconnect();
        }

        ImGui.SameLine();
        var scanning = link.Scanning;
        if (UiControls.Button(scanning ? "Stop scan" : "Scan for toys", false, link.State == LinkState.Connected))
        {
            context.Loop.SetScanning(!scanning);
        }

        var auto = Config.AutoConnect;
        if (AuxWidgets.Checkbox("Connect when the plugin starts##auxPulseAuto", ref auto))
        {
            Config.AutoConnect = auto;
            context.MarkDirty();
        }
    }

    private void DrawFeatures()
    {
        AuxWidgets.SectionLabel("Toys", "Each row is one motor or output. Stroke rows move a linear toy.");
        var features = context.Link.Features;
        if (features.Count == 0)
        {
            UiControls.Muted(context.Link.State == LinkState.Connected ? "No toys yet. Turn your toy on and press Scan for toys." : "Connect to see your toys.");
            return;
        }

        var levels = Controller.LevelSnapshot();
        if (!AuxWidgets.BeginTable("##auxPulseFeatures", 4))
        {
            return;
        }

        ImGui.TableSetupColumn("Toy", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Output", ImGuiTableColumnFlags.WidthFixed, 90f * AuxTheme.Scale);
        ImGui.TableSetupColumn("Steps", ImGuiTableColumnFlags.WidthFixed, 50f * AuxTheme.Scale);
        ImGui.TableSetupColumn("Now", ImGuiTableColumnFlags.WidthFixed, 60f * AuxTheme.Scale);
        AuxWidgets.TableHeaderRow("features", Array.Empty<string>(), TableAlign.Left, TableAlign.Left, TableAlign.Right, TableAlign.Right);
        foreach (var feature in features)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(feature.DeviceName);
            if (feature.Description.Length > 0 && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(feature.Description);
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(UiText.Output(feature.Kind));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(feature.StepCount.ToString());
            ImGui.TableNextColumn();
            levels.TryGetValue(feature.Key, out var level);
            ImGui.TextUnformatted(UiText.Percent(level));
        }

        ImGui.EndTable();
    }

    private void DrawManual(DateTime now)
    {
        AuxWidgets.SectionLabel("Test controls", "Try your toys by hand. While this runs it overrides triggers and your partner. Safety caps still apply.");
        var devices = DeviceNames();
        if (manualDevice is not null && !devices.Contains(manualDevice, StringComparer.OrdinalIgnoreCase))
        {
            manualDevice = null;
        }

        UiControls.Field("Toy", 90f);
        if (AuxWidgets.BeginCombo("##auxPulseManualToy", manualDevice ?? "All toys"))
        {
            if (AuxWidgets.ComboItem("All toys", manualDevice is null))
            {
                manualDevice = null;
                RestartManual(now);
            }

            foreach (var device in devices)
            {
                if (AuxWidgets.ComboItem(device, string.Equals(device, manualDevice, StringComparison.OrdinalIgnoreCase)))
                {
                    manualDevice = device;
                    RestartManual(now);
                }
            }

            ImGui.EndCombo();
        }

        UiControls.Field("Strength", 90f);
        if (UiControls.PercentSlider("##auxPulseManualLevel", ref manualLevel))
        {
            RestartManual(now);
        }

        var running = Controller.Manual is not null;
        foreach (var pattern in UiText.Patterns)
        {
            if (pattern != UiText.Patterns[0])
            {
                ImGui.SameLine();
            }

            if (AuxWidgets.TextButton(UiText.Pattern(pattern) + "##auxPulseManual" + pattern, manualPattern == pattern))
            {
                manualPattern = pattern;
                RestartManual(now);
            }
        }

        if (UiControls.Button(running ? "Update" : "Start", true, !Controller.PanicEngaged))
        {
            StartManual(now);
        }

        ImGui.SameLine();
        if (UiControls.Button("Stop", false, running))
        {
            Controller.StopManual();
        }

        if (running)
        {
            ImGui.SameLine();
            UiControls.Muted($"Running at {UiText.Percent(manualLevel)}, {UiText.Pattern(manualPattern).ToLowerInvariant()}.");
        }
        else if (Controller.PanicEngaged)
        {
            ImGui.SameLine();
            UiControls.Muted("Clear the panic stop first.");
        }
    }

    private void RestartManual(DateTime now)
    {
        if (Controller.Manual is not null)
        {
            StartManual(now);
        }
    }

    private void StartManual(DateTime now)
    {
        var route = new ToyRoute { AllToys = manualDevice is null };
        if (manualDevice is not null)
        {
            route.DeviceNames.Add(manualDevice);
        }

        PatternKind? pattern = manualPattern == PatternKind.Steady ? null : manualPattern;
        Controller.StartManual(manualLevel, pattern, route, now);
    }

    private List<string> DeviceNames()
    {
        return context.Link.Features
            .Select(feature => feature.DeviceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
