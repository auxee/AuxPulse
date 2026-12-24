using AuxPulse.Core;
using AuxPulse.Data;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AuxPulse.UI;

public sealed partial class MainWindow
{
    private void DrawSafety(DateTime now)
    {
        const float caption = 140f;
        var safety = Config.Safety;

        AuxWidgets.SectionLabel("Stop key", "Works anywhere in game. Stops every toy, ends any remote session and locks the remote for a while.");
        UiControls.Field("Key", caption);
        if (AuxWidgets.BeginCombo("##auxPulsePanicKey", UiKeys.Name(safety.PanicKey)))
        {
            foreach (var key in UiKeys.PanicKeys)
            {
                if (AuxWidgets.ComboItem(UiKeys.Name((int)key), (int)key == safety.PanicKey))
                {
                    safety.PanicKey = (int)key;
                    context.MarkDirty();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SetCursorPosX(caption * AuxTheme.Scale);
        var ctrl = safety.PanicCtrl;
        if (AuxWidgets.Checkbox("Ctrl##auxPulseCtrl", ref ctrl))
        {
            safety.PanicCtrl = ctrl;
            context.MarkDirty();
        }

        ImGui.SameLine();
        var shift = safety.PanicShift;
        if (AuxWidgets.Checkbox("Shift##auxPulseShift", ref shift))
        {
            safety.PanicShift = shift;
            context.MarkDirty();
        }

        ImGui.SameLine();
        var alt = safety.PanicAlt;
        if (AuxWidgets.Checkbox("Alt##auxPulseAlt", ref alt))
        {
            safety.PanicAlt = alt;
            context.MarkDirty();
        }

        UiControls.Muted($"Current stop key: {PanicKeyText()}. You can also type /auxpulse stop.");
        if (Controller.PanicEngaged)
        {
            if (AuxWidgets.TextButton("Clear panic stop", true))
            {
                Controller.ResetPanic(now);
            }
        }
        else if (AuxWidgets.TextButton("Test the stop now"))
        {
            context.Panic("Stop test");
        }

        UiControls.Gap(8f);
        AuxWidgets.SectionLabel("Limits");
        UiControls.Field("Max strength", caption);
        var cap = safety.GlobalCap;
        if (UiControls.PercentSlider("##auxPulseGlobalCap", ref cap))
        {
            safety.GlobalCap = cap;
            context.MarkDirty();
        }

        UiControls.Field("Ramp-up (per s)", caption);
        var ramp = (float)safety.RampPerSecond;
        if (AuxWidgets.DragFloat("##auxPulseRamp", ref ramp, 0.05f, (float)Bounds.MinRamp, (float)Bounds.MaxRamp))
        {
            safety.RampPerSecond = Bounds.ClampRamp(ramp);
            context.MarkDirty();
        }

        ImGui.SameLine();
        AuxWidgets.Hint("How fast strength may rise, in full range per second. 4 means 0 to 100% takes a quarter second. Drops are always instant.");

        UiControls.Field("Mixing", caption);
        var mix = safety.MixMode;
        if (UiControls.EnumCombo("##auxPulseMix", ref mix, UiText.MixModes, UiText.Mix))
        {
            safety.MixMode = mix;
            context.MarkDirty();
        }

        UiControls.Gap(8f);
        AuxWidgets.SectionLabel("Per-toy limits", "Applied on top of the max strength above.");
        var names = DeviceNames();
        foreach (var saved in safety.DeviceCaps.Keys)
        {
            if (!names.Contains(saved, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(saved);
            }
        }

        if (names.Count == 0)
        {
            UiControls.Muted("Connect to set limits for each toy.");
        }

        string? forget = null;
        foreach (var name in names)
        {
            ImGui.PushID("cap" + name);
            var has = safety.DeviceCaps.TryGetValue(name, out var deviceCap);
            if (!has)
            {
                deviceCap = 1.0;
            }

            UiControls.Field(name, caption);
            var width = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - AuxTheme.ItemSpacing.X;
            ImGui.SetNextItemWidth(width);
            if (UiControls.PercentSlider("##deviceCap", ref deviceCap))
            {
                safety.DeviceCaps[name] = deviceCap;
                context.MarkDirty();
            }

            ImGui.SameLine();
            if (AuxWidgets.IconButton(FontAwesomeIcon.Undo, "reset", "No extra limit") && has)
            {
                forget = name;
            }

            ImGui.PopID();
        }

        if (forget is not null)
        {
            safety.DeviceCaps.Remove(forget);
            context.MarkDirty();
        }
    }
}
