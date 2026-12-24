using System.Numerics;
using AuxPulse.Core;
using AuxPulse.Core.Remote;
using AuxUi;
using Dalamud.Bindings.ImGui;

namespace AuxPulse.UI;

public static class PadDrawing
{
    public static readonly Vector4 FingerColor = AuxTheme.Accent;
    public static readonly Vector4 ToyColor = AuxTheme.Hex(0xF48FB1);

    private static float Scale => AuxTheme.Scale;

    public static void Legend(string first, string second)
    {
        Swatch(FingerColor);
        ImGui.SameLine();
        ImGui.TextColored(AuxTheme.MutedFg, first);
        ImGui.SameLine(0f, 14f * Scale);
        Swatch(ToyColor);
        ImGui.SameLine();
        ImGui.TextColored(AuxTheme.MutedFg, second);
    }

    public static void Graph(string id, float height, PadHistory history, DateTime now)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var min = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, height * Scale);
        ImGui.InvisibleButton(id, size);
        var max = min + size;
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(AuxTheme.CellBg), AuxTheme.FrameRounding * Scale);
        var inset = 6f * Scale;
        var top = min.Y + inset;
        var bottom = max.Y - inset;
        for (var i = 1; i < 4; i++)
        {
            var y = bottom - (bottom - top) * i / 4f;
            drawList.AddLine(new Vector2(min.X, y), new Vector2(max.X, y), ImGui.GetColorU32(AuxTheme.Rule));
        }

        var samples = history.Samples;
        if (samples.Count == 0)
        {
            return;
        }

        var span = (float)history.Window.TotalMilliseconds;
        Vector2 Point(DateTime at, double value)
        {
            var age = (float)(now - at).TotalMilliseconds;
            var x = max.X - inset - (width - inset * 2f) * Math.Clamp(age / span, 0f, 1f);
            var y = bottom - (bottom - top) * (float)Levels.Clamp01(value);
            return new Vector2(x, y);
        }

        var thickness = 2f * Scale;
        var fingerColor = ImGui.GetColorU32(FingerColor);
        var toyColor = ImGui.GetColorU32(ToyColor);
        for (var i = 1; i < samples.Count; i++)
        {
            drawList.AddLine(Point(samples[i - 1].At, samples[i - 1].Second), Point(samples[i].At, samples[i].Second), toyColor, thickness);
            drawList.AddLine(Point(samples[i - 1].At, samples[i - 1].First), Point(samples[i].At, samples[i].First), fingerColor, thickness);
        }

        var last = samples[^1];
        drawList.AddCircleFilled(Point(now, last.Second), 3.5f * Scale, toyColor);
        drawList.AddCircleFilled(Point(now, last.First), 3.5f * Scale, fingerColor);
    }

    public static (Vector2 Min, Vector2 Max) Surface(string id, float footerHeight)
    {
        var available = ImGui.GetContentRegionAvail();
        var size = new Vector2(available.X, Math.Max(120f * Scale, available.Y - footerHeight));
        var min = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton(id, size);
        return (min, min + size);
    }

    public static void DrawSurface(Vector2 min, Vector2 max, string topLabel, PadHistory trail, DateTime now, double knobX, double knobY, string knobLabel, bool down, bool live)
    {
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(AuxTheme.CellBg), AuxTheme.FrameRounding * Scale);
        var radius = 22f * Scale;
        var left = min.X + radius;
        var right = max.X - radius;
        var top = min.Y + radius;
        var bottom = max.Y - radius;

        for (var i = 0; i <= 4; i++)
        {
            var y = bottom - (bottom - top) * i / 4f;
            drawList.AddLine(new Vector2(min.X, y), new Vector2(min.X + 10f * Scale, y), ImGui.GetColorU32(AuxTheme.Rule), 1.5f * Scale);
        }

        drawList.AddText(new Vector2(min.X + 14f * Scale, top - ImGui.GetTextLineHeight() / 2f), ImGui.GetColorU32(AuxTheme.MutedFg), topLabel);
        drawList.AddText(new Vector2(min.X + 14f * Scale, bottom - ImGui.GetTextLineHeight() / 2f), ImGui.GetColorU32(AuxTheme.MutedFg), "0%");

        Vector2 Point(double x, double y) => new(left + (right - left) * (float)Levels.Clamp01(x), bottom - (bottom - top) * (float)Levels.Clamp01(y));

        var samples = trail.Samples;
        var span = (float)trail.Window.TotalMilliseconds;
        for (var i = 1; i < samples.Count; i++)
        {
            var age = (float)(now - samples[i].At).TotalMilliseconds;
            var fade = 1f - Math.Clamp(age / span, 0f, 1f);
            if (fade <= 0f)
            {
                continue;
            }

            var color = ImGui.GetColorU32(AuxTheme.WithAlpha(FingerColor, 0.75f * fade));
            drawList.AddLine(Point(samples[i - 1].First, samples[i - 1].Second), Point(samples[i].First, samples[i].Second), color, (3f + 9f * fade) * Scale);
        }

        var center = Point(knobX, knobY);
        var tint = live ? FingerColor : AuxTheme.MutedFg;
        if (down)
        {
            drawList.AddCircleFilled(center, radius * 1.45f, ImGui.GetColorU32(AuxTheme.WithAlpha(tint, 0.18f)));
        }

        drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(AuxTheme.WithAlpha(tint, down ? 0.95f : 0.75f)));
        drawList.AddCircle(center, radius + 3f * Scale, ImGui.GetColorU32(AuxTheme.WithAlpha(tint, 0.6f)), 0, 2f * Scale);
        var textSize = ImGui.CalcTextSize(knobLabel);
        drawList.AddText(center - textSize / 2f, ImGui.GetColorU32(AuxTheme.OnAccent), knobLabel);
    }

    private static void Swatch(Vector4 color)
    {
        var size = ImGui.GetTextLineHeight();
        var min = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(size * 0.6f, size));
        var center = min + new Vector2(size * 0.3f, size / 2f);
        ImGui.GetWindowDrawList().AddCircleFilled(center, size * 0.28f, ImGui.GetColorU32(color));
    }
}
