using System.Numerics;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AuxPulse.UI;

public static class UiControls
{
    public static bool PercentSlider(string label, ref double value, double max = 1.0)
    {
        var percent = (float)(Math.Clamp(value, 0, max) * 100);
        var changed = ImGui.SliderFloat(label, ref percent, 0f, (float)(max * 100), "%.0f%%");
        if (changed)
        {
            value = Math.Clamp(percent / 100.0, 0, max);
        }

        return changed;
    }

    public static bool EnumCombo<T>(string label, ref T value, T[] options, Func<T, string> name)
        where T : struct, Enum
    {
        var changed = false;
        if (AuxWidgets.BeginCombo(label, name(value)))
        {
            foreach (var option in options)
            {
                if (AuxWidgets.ComboItem(name(option), EqualityComparer<T>.Default.Equals(option, value)))
                {
                    value = option;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    public static bool Button(string label, bool primary = false, bool enabled = true)
    {
        using (ImRaii.Disabled(!enabled))
        {
            return AuxWidgets.TextButton(label, primary) && enabled;
        }
    }

    public static void Muted(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, AuxTheme.MutedFg))
        {
            ImGui.TextWrapped(text);
        }
    }

    public static void Problem(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, AuxTheme.Danger))
        {
            ImGui.TextWrapped(text);
        }
    }

    public static void Gap(float height = 6f)
    {
        ImGui.Dummy(new Vector2(0f, height * AuxTheme.Scale));
    }

    public static void Field(string caption, float width)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(caption);
        ImGui.SameLine(width * AuxTheme.Scale);
        ImGui.SetNextItemWidth(-1f);
    }

    public static bool SectionWithButton(string label, string? hint, string button, bool primary = false)
    {
        var rowX = ImGui.GetCursorPosX();
        var avail = ImGui.GetContentRegionAvail().X;
        var width = AuxWidgets.TextButtonWidth(button);
        AuxWidgets.SectionLabel(label, hint, width + AuxTheme.ItemSpacing.X);
        ImGui.SameLine(rowX + avail - width);
        return AuxWidgets.TextButton(button, primary);
    }
}
