using AuxPulse.Core;
using AuxPulse.Core.Slappy;
using AuxPulse.Data;
using AuxUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AuxPulse.UI;

public sealed partial class MainWindow
{
    private Guid selectedRule;
    private string emoteSearch = string.Empty;

    private void DrawTriggers(DateTime now)
    {
        DrawTriggerSwitches();
        UiControls.Gap(8f);
        DrawRuleList(now);
        var rule = Config.Rules.FirstOrDefault(item => item.Id == selectedRule);
        if (rule is not null)
        {
            UiControls.Gap(8f);
            DrawRuleEditor(rule);
        }
    }

    private void DrawTriggerSwitches()
    {
        AuxWidgets.SectionLabel("Sources");
        var on = Config.TriggersOn;
        if (AuxWidgets.Checkbox("Triggers on##auxPulseTriggersOn", ref on))
        {
            Config.TriggersOn = on;
            context.MarkDirty();
        }

        var chat = Config.ChatTriggers;
        if (AuxWidgets.Checkbox("Chat##auxPulseChatOn", ref chat))
        {
            Config.ChatTriggers = chat;
            context.MarkDirty();
        }

        ImGui.SameLine();
        var emote = Config.EmoteTriggers;
        if (AuxWidgets.Checkbox("Emotes##auxPulseEmoteOn", ref emote))
        {
            Config.EmoteTriggers = emote;
            context.MarkDirty();
        }

        ImGui.SameLine();
        var slappy = Config.SlappyTriggers;
        if (AuxWidgets.Checkbox("Slappy & Grabby##auxPulseSlappyOn", ref slappy))
        {
            Config.SlappyTriggers = slappy;
            context.MarkDirty();
        }

        if (!context.Emotes.Available)
        {
            UiControls.Problem($"Emote triggers are unavailable: {context.Emotes.Status}");
        }

        if (Config.SlappyTriggers)
        {
            var source = context.Slappy.Source;
            if (source.Available)
            {
                UiControls.Muted($"Slappy & Grabby: {source.Status}");
                var poller = context.Slappy;
                UiControls.Muted(poller.Received == 0
                    ? "No Slappy actions received yet. Slap someone or get slapped to test."
                    : $"Actions received: {poller.Received}. Last: {poller.LastAction}, {Math.Max(0, (int)(DateTime.UtcNow - poller.LastActionAt).TotalSeconds)} s ago.");
            }
            else
            {
                UiControls.Problem($"Slappy & Grabby: {source.Status}");
            }
        }
    }

    private void DrawRuleList(DateTime now)
    {
        if (UiControls.SectionWithButton("Rules", "Higher priority wins. Rules with the same priority use the stronger level.", "Add rule", true))
        {
            var rule = new TriggerRule { Name = $"Rule {Config.Rules.Count + 1}", Text = string.Empty };
            Config.Rules.Add(rule);
            selectedRule = rule.Id;
            context.MarkDirty();
        }

        if (Config.Rules.Count == 0)
        {
            UiControls.Muted("No rules yet. Add one to react to chat, emotes or Slappy & Grabby actions.");
            return;
        }

        if (!AuxWidgets.BeginTable("##auxPulseRules", 5))
        {
            return;
        }

        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthFixed, 110f * AuxTheme.Scale);
        ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed, 80f * AuxTheme.Scale);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, (ImGui.GetFrameHeight() * 2f) + AuxTheme.ItemSpacing.X);
        AuxWidgets.TableHeaderRow("rules", Array.Empty<string>());

        TriggerRule? remove = null;
        TriggerRule? copy = null;
        foreach (var rule in Config.Rules)
        {
            ImGui.PushID(rule.Id.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var enabled = rule.Enabled;
            if (AuxWidgets.Checkbox("##on", ref enabled))
            {
                rule.Enabled = enabled;
                context.MarkDirty();
            }

            ImGui.TableNextColumn();
            if (AuxWidgets.RoundedSelectable(rule.Name + "##select", rule.Id == selectedRule, null, 0f, 3f))
            {
                selectedRule = rule.Id == selectedRule ? Guid.Empty : rule.Id;
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(UiText.Source(rule.Source));
            ImGui.TableNextColumn();
            var problem = RuleMatcher.Validate(rule);
            if (problem is not null)
            {
                UiControls.Problem("Needs setup");
            }
            else if (Controller.Engine.IsCoolingDown(rule, now))
            {
                UiControls.Muted("Cooling down");
            }
            else
            {
                UiControls.Muted(rule.Enabled ? "Ready" : "Off");
            }

            ImGui.TableNextColumn();
            if (AuxWidgets.IconButton(FontAwesomeIcon.Copy, "copy", "Duplicate"))
            {
                copy = rule;
            }

            ImGui.SameLine();
            if (AuxWidgets.IconButton(FontAwesomeIcon.Trash, "remove", "Delete (hold Ctrl)", true) && ImGui.GetIO().KeyCtrl)
            {
                remove = rule;
            }

            ImGui.PopID();
        }

        ImGui.EndTable();

        if (copy is not null)
        {
            var clone = Duplicate(copy);
            Config.Rules.Insert(Config.Rules.IndexOf(copy) + 1, clone);
            selectedRule = clone.Id;
            context.MarkDirty();
        }

        if (remove is not null)
        {
            Config.Rules.Remove(remove);
            if (selectedRule == remove.Id)
            {
                selectedRule = Guid.Empty;
            }

            context.MarkDirty();
        }
    }

    private void DrawRuleEditor(TriggerRule rule)
    {
        AuxWidgets.SectionLabel($"Edit: {rule.Name}");
        ImGui.PushID("edit" + rule.Id);
        const float caption = 110f;

        UiControls.Field("Name", caption);
        var name = rule.Name;
        if (AuxWidgets.InputText("##name", ref name, 64))
        {
            rule.Name = name;
            context.MarkDirty();
        }

        UiControls.Field("Reacts to", caption);
        var source = rule.Source;
        if (UiControls.EnumCombo("##source", ref source, UiText.Sources, UiText.Source))
        {
            rule.Source = source;
            context.MarkDirty();
        }

        UiControls.Field("Direction", caption);
        var direction = rule.Direction;
        if (UiControls.EnumCombo("##direction", ref direction, UiText.Directions, UiText.Way))
        {
            rule.Direction = direction;
            context.MarkDirty();
        }

        switch (rule.Source)
        {
            case TriggerSource.Chat:
                DrawChatMatch(rule, caption);
                break;
            case TriggerSource.Emote:
                DrawEmoteMatch(rule, caption);
                break;
            case TriggerSource.Slappy:
                DrawSlappyMatch(rule, caption);
                break;
        }

        UiControls.Field("Priority", caption);
        var priority = rule.Priority;
        if (AuxWidgets.InputInt("##priority", ref priority))
        {
            rule.Priority = Math.Clamp(priority, -100, 100);
            context.MarkDirty();
        }

        UiControls.Field("Cooldown (s)", caption);
        var cooldown = rule.CooldownMs / 1000f;
        if (AuxWidgets.DragFloat("##cooldown", ref cooldown, 0.1f, 0f, Bounds.MaxCooldownMs / 1000f))
        {
            rule.CooldownMs = Bounds.ClampCooldown((int)Math.Round(cooldown * 1000));
            context.MarkDirty();
        }

        UiControls.Gap(4f);
        DrawPatternEditor(rule.Pattern, caption);
        UiControls.Gap(4f);
        DrawRouteEditor(rule.Route, caption);

        var problem = RuleMatcher.Validate(rule);
        if (problem is not null)
        {
            UiControls.Problem(problem);
        }

        ImGui.PopID();
    }

    private void DrawChatMatch(TriggerRule rule, float caption)
    {
        UiControls.Field("Match", caption);
        var mode = rule.MatchMode;
        if (UiControls.EnumCombo("##mode", ref mode, Enum.GetValues<MatchMode>(), item => item == MatchMode.Regex ? "Regex" : "Keywords"))
        {
            rule.MatchMode = mode;
            context.MarkDirty();
        }

        UiControls.Field(rule.MatchMode == MatchMode.Regex ? "Pattern" : "Keywords", caption);
        var text = rule.Text;
        var hint = rule.MatchMode == MatchMode.Regex ? "(?i)\\bpat(s|ted)?\\b" : "pat, poke | boop";
        if (AuxWidgets.InputTextWithHint("##text", hint, ref text, 512))
        {
            rule.Text = text;
            context.MarkDirty();
        }

        UiControls.Field("From (optional)", caption);
        var sender = rule.SenderFilter;
        if (AuxWidgets.InputTextWithHint("##sender", "Part of a character name", ref sender, 64))
        {
            rule.SenderFilter = sender;
            context.MarkDirty();
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Channels");
        ImGui.SameLine();
        AuxWidgets.Hint("Leave all unticked to listen everywhere.");
        var column = 0;
        foreach (var kind in UiText.ChatKinds)
        {
            var id = (int)kind;
            var on = rule.ChatKinds.Contains(id);
            if (column % 4 != 0)
            {
                ImGui.SameLine((caption + ((column % 4) * 110f)) * AuxTheme.Scale);
            }
            else
            {
                ImGui.SetCursorPosX(caption * AuxTheme.Scale);
            }

            if (AuxWidgets.Checkbox(UiText.Chat(kind) + "##chat" + id, ref on))
            {
                if (on)
                {
                    rule.ChatKinds.Add(id);
                }
                else
                {
                    rule.ChatKinds.Remove(id);
                }

                context.MarkDirty();
            }

            column++;
        }
    }

    private void DrawEmoteMatch(TriggerRule rule, float caption)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Emotes");
        ImGui.SameLine();
        AuxWidgets.Hint("The emote has to be done by you or to you (as the target).");
        var removeId = -1;
        foreach (var id in rule.EmoteIds)
        {
            ImGui.SetCursorPosX(caption * AuxTheme.Scale);
            if (AuxWidgets.IconButton(FontAwesomeIcon.Times, "removeEmote" + id, "Remove"))
            {
                removeId = id;
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(context.EmoteName(id));
        }

        if (removeId >= 0)
        {
            rule.EmoteIds.Remove(removeId);
            context.MarkDirty();
        }

        UiControls.Field("Add emote", caption);
        if (AuxWidgets.BeginCombo("##addEmote", "Pick an emote", ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1f);
            AuxWidgets.InputTextWithHint("##emoteSearch", "Search", ref emoteSearch, 40);
            var shown = 0;
            foreach (var (id, emoteName) in context.EmoteNames().OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (rule.EmoteIds.Contains(id))
                {
                    continue;
                }

                if (emoteSearch.Length > 0 && !emoteName.Contains(emoteSearch, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (AuxWidgets.ComboItem($"{emoteName}##emote{id}", false))
                {
                    rule.EmoteIds.Add(id);
                    context.MarkDirty();
                }

                if (++shown >= 200)
                {
                    break;
                }
            }

            ImGui.EndCombo();
        }
    }

    private void DrawSlappyMatch(TriggerRule rule, float caption)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Actions");
        ImGui.SameLine();
        AuxWidgets.Hint("Needs AuxSlappy, our Slappy & Grabby build with the action feed. It sends slap, kiss and dps so far. Hug, grab, hands and leash are not sent yet.");
        var column = 0;
        foreach (var kind in SlappyActionKinds.Known)
        {
            var on = rule.SlappyKinds.Contains(kind, StringComparer.OrdinalIgnoreCase);
            if (column % 4 != 0)
            {
                ImGui.SameLine((caption + ((column % 4) * 90f)) * AuxTheme.Scale);
            }
            else
            {
                ImGui.SetCursorPosX(caption * AuxTheme.Scale);
            }

            if (AuxWidgets.Checkbox(Title(kind) + "##slappy" + kind, ref on))
            {
                rule.SlappyKinds.RemoveAll(item => string.Equals(item, kind, StringComparison.OrdinalIgnoreCase));
                if (on)
                {
                    rule.SlappyKinds.Add(kind);
                }

                context.MarkDirty();
            }

            column++;
        }

        UiControls.Field("Phase", caption);
        var phase = rule.SlappyPhase.Length == 0 ? "Start or tick" : Title(rule.SlappyPhase);
        if (AuxWidgets.BeginCombo("##phase", phase))
        {
            if (AuxWidgets.ComboItem("Start or tick", rule.SlappyPhase.Length == 0))
            {
                rule.SlappyPhase = string.Empty;
                context.MarkDirty();
            }

            foreach (var item in SlappyActionKinds.Phases)
            {
                if (AuxWidgets.ComboItem(Title(item), string.Equals(item, rule.SlappyPhase, StringComparison.OrdinalIgnoreCase)))
                {
                    rule.SlappyPhase = item;
                    context.MarkDirty();
                }
            }

            ImGui.EndCombo();
        }
    }

    private void DrawPatternEditor(PatternSettings pattern, float caption)
    {
        UiControls.Field("Pattern", caption);
        var kind = pattern.Kind;
        if (UiControls.EnumCombo("##pattern", ref kind, UiText.Patterns, UiText.Pattern))
        {
            pattern.Kind = kind;
            context.MarkDirty();
        }

        UiControls.Field("Strength", caption);
        var intensity = pattern.Intensity;
        if (UiControls.PercentSlider("##intensity", ref intensity))
        {
            pattern.Intensity = intensity;
            context.MarkDirty();
        }

        UiControls.Field("Lasts (s)", caption);
        var duration = pattern.DurationMs / 1000f;
        if (AuxWidgets.DragFloat("##duration", ref duration, 0.1f, Bounds.MinPatternMs / 1000f, Bounds.MaxPatternMs / 1000f))
        {
            pattern.DurationMs = Bounds.ClampDuration((int)Math.Round(duration * 1000));
            context.MarkDirty();
        }

        if (pattern.Kind is PatternKind.Steady)
        {
            return;
        }

        UiControls.Field("Beat (s)", caption);
        var period = pattern.PeriodMs / 1000f;
        if (AuxWidgets.DragFloat("##period", ref period, 0.05f, Bounds.MinPeriodMs / 1000f, Bounds.MaxPeriodMs / 1000f))
        {
            pattern.PeriodMs = Bounds.ClampPeriod((int)Math.Round(period * 1000));
            context.MarkDirty();
        }
    }

    private void DrawRouteEditor(ToyRoute route, float caption)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Toys");
        ImGui.SameLine(caption * AuxTheme.Scale);
        var all = route.AllToys;
        if (AuxWidgets.Checkbox("All toys##allToys", ref all))
        {
            route.AllToys = all;
            context.MarkDirty();
        }

        if (!route.AllToys)
        {
            var names = DeviceNames();
            foreach (var saved in route.DeviceNames)
            {
                if (!names.Contains(saved, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(saved);
                }
            }

            if (names.Count == 0)
            {
                ImGui.SetCursorPosX(caption * AuxTheme.Scale);
                UiControls.Muted("Connect to pick toys by name.");
            }

            foreach (var device in names)
            {
                ImGui.SetCursorPosX(caption * AuxTheme.Scale);
                var on = route.DeviceNames.Contains(device, StringComparer.OrdinalIgnoreCase);
                if (AuxWidgets.Checkbox(device + "##route" + device, ref on))
                {
                    route.DeviceNames.RemoveAll(item => string.Equals(item, device, StringComparison.OrdinalIgnoreCase));
                    if (on)
                    {
                        route.DeviceNames.Add(device);
                    }

                    context.MarkDirty();
                }
            }
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Outputs");
        ImGui.SameLine();
        AuxWidgets.Hint("Leave all unticked to use every output.");
        ImGui.SameLine(caption * AuxTheme.Scale);
        foreach (var kind in UiText.Outputs)
        {
            if (kind != UiText.Outputs[0])
            {
                ImGui.SameLine();
            }

            var on = route.Kinds.Contains(kind);
            if (AuxWidgets.Checkbox(UiText.Output(kind) + "##kind" + kind, ref on))
            {
                route.Kinds.Remove(kind);
                if (on)
                {
                    route.Kinds.Add(kind);
                }

                context.MarkDirty();
            }
        }
    }

    private static TriggerRule Duplicate(TriggerRule rule)
    {
        return new TriggerRule
        {
            Name = rule.Name + " copy",
            Enabled = rule.Enabled,
            Source = rule.Source,
            Direction = rule.Direction,
            Priority = rule.Priority,
            CooldownMs = rule.CooldownMs,
            MatchMode = rule.MatchMode,
            Text = rule.Text,
            SenderFilter = rule.SenderFilter,
            ChatKinds = new List<int>(rule.ChatKinds),
            EmoteIds = new List<int>(rule.EmoteIds),
            SlappyKinds = new List<string>(rule.SlappyKinds),
            SlappyPhase = rule.SlappyPhase,
            Pattern = rule.Pattern.Clone(),
            Route = rule.Route.Clone(),
        };
    }

    private static string Title(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        return text.Equals("dps", StringComparison.OrdinalIgnoreCase) ? "DPS" : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
