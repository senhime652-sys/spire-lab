using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.Core;

internal static class SpireLabCaptureRuntime
{
    internal static void RecordLineage(CardModel? card, string kind, string? detail = null)
    {
        if (card?.Owner?.RunState is not RunState runState || !SpireLabRunRecording.IsRecordingActive(runState))
        {
            return;
        }
        SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
        string uid = SpireLabRunRecording.GetOrAssignCardUid(card);
        tracker.Lineage.Add(new SpireLabCardEvent
        {
            Floor = runState.TotalFloor,
            InstanceUid = uid,
            Kind = kind,
            Detail = detail
        });
    }

    internal static void TryCapturePreCombatSnapshot(RunState runState, CombatRoom combatRoom)
    {
        if (!SpireLabRunRecording.IsRecordingActive(runState))
        {
            return;
        }
        Player? player = LocalContext.GetMe(runState);
        if (player == null || combatRoom.Encounter == null)
        {
            return;
        }

        try
        {
            SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
            List<CardModel> deckCards = player.Deck.Cards.ToList();
            if (deckCards.Count == 0)
            {
                return;
            }

            List<SerializableCard> serializedDeck = [];
            List<string> uids = [];
            foreach (CardModel card in deckCards)
            {
                serializedDeck.Add(card.ToSerializable());
                uids.Add(SpireLabRunRecording.GetOrAssignCardUid(card));
            }

            List<SerializableRelic> relics = player.Relics.Select(r => r.ToSerializable()).ToList();
            List<SerializablePotion> potions = player.Potions
                .Take(Math.Max(0, player.MaxPotionCount))
                .Select((p, idx) => p.ToSerializable(idx))
                .ToList();

            var preset = new SpireLabLoadoutPreset
            {
                CharacterId = player.Character.Id.ToString(),
                EncounterId = combatRoom.Encounter.Id.ToString(),
                Seed = runState.Rng.StringSeed,
                Ascension = runState.AscensionLevel,
                CurrentHp = Math.Max(1, player.Creature.CurrentHp),
                MaxHp = Math.Max(1, player.Creature.MaxHp),
                Gold = Math.Max(0, player.Gold),
                MaxPotionSlots = Math.Max(potions.Count, player.MaxPotionCount),
                Deck = serializedDeck,
                Relics = relics,
                Potions = potions
            };

            string snapshotId = $"{tracker.RunId}_a{runState.CurrentActIndex + 1}_f{runState.TotalFloor}_{combatRoom.Encounter.Id.Entry.ToLowerInvariant()}";
            var snapshot = new SpireLabRunSnapshot
            {
                SnapshotId = snapshotId,
                RunId = tracker.RunId,
                CapturedAtUtc = DateTimeOffset.UtcNow,
                ActIndex = runState.CurrentActIndex,
                Floor = runState.TotalFloor,
                RoomType = combatRoom.RoomType.ToString(),
                Preset = preset,
                DeckInstanceUids = uids,
                RunRngCounters = runState.Rng.ToSerializable(),
                PlayerRngCounters = player.PlayerRng.ToSerializable(),
                RewardHistory = [.. tracker.Rewards],
                EventHistory = [.. tracker.Events],
                CardLineage = [.. tracker.Lineage]
            };

            string savedPath = SpireLabSnapshotStore.Save(SpireLabSnapshotStore.DefaultDirectory, snapshot);
            tracker.CapturedCount++;
            Log.Info($"[SpireLab] Captured pre-combat snapshot: {snapshotId} -> {savedPath}");
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Failed to capture pre-combat snapshot: {error}");
        }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.EnterRoom))]
internal static class CapturePreCombatSnapshotPatch
{
    private static void Prefix(RunManager __instance, AbstractRoom room)
    {
        if (room is CombatRoom combatRoom && __instance.DebugOnlyGetState() is { } runState)
        {
            SpireLabCaptureRuntime.TryCapturePreCombatSnapshot(runState, combatRoom);
        }
    }
}

[HarmonyPatch(typeof(CardReward), "OnSelect")]
internal static class CaptureCardRewardSelectPatch
{
    private sealed record OfferedState(
        RunState RunState,
        Player Player,
        int Floor,
        int ActIndex,
        List<CardModel> OfferedCards,
        HashSet<CardModel> DeckBefore);

    private static readonly ConditionalWeakTable<CardReward, OfferedState> Pending = new();

    private static void Prefix(CardReward __instance)
    {
        if (__instance.Player?.RunState is not RunState runState || !SpireLabRunRecording.IsRecordingActive(runState))
        {
            return;
        }
        var offered = __instance.Cards.ToList();
        if (offered.Count == 0)
        {
            return;
        }
        var state = new OfferedState(
            runState,
            __instance.Player,
            runState.TotalFloor,
            runState.CurrentActIndex,
            offered,
            __instance.Player.Deck.Cards.ToHashSet());
        Pending.Remove(__instance);
        Pending.Add(__instance, state);
    }

    private static void Postfix(CardReward __instance, ref Task<bool> __result)
    {
        if (!Pending.TryGetValue(__instance, out OfferedState? state))
        {
            return;
        }
        Pending.Remove(__instance);
        __result = ObserveSelection(__result, state);
    }

    private static async Task<bool> ObserveSelection(Task<bool> inner, OfferedState state)
    {
        bool completed = await inner;
        try
        {
            if (!completed || !SpireLabRunRecording.IsRecordingActive(state.RunState))
            {
                return completed;
            }
            SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(state.RunState);
            List<CardModel> added = state.Player.Deck.Cards.Where(c => !state.DeckBefore.Contains(c)).ToList();
            CardModel? picked = added.FirstOrDefault(c => state.OfferedCards.Contains(c))
                ?? added.FirstOrDefault(c => state.OfferedCards.Any(o => o.Id == c.Id));

            int pickedIndex = -1;
            string? pickedUid = null;
            if (picked != null)
            {
                pickedIndex = state.OfferedCards.IndexOf(picked);
                if (pickedIndex < 0)
                {
                    pickedIndex = state.OfferedCards.FindIndex(o => o.Id == picked.Id);
                }
                pickedUid = SpireLabRunRecording.GetOrAssignCardUid(picked);
            }

            tracker.Rewards.Add(new SpireLabRewardNode
            {
                RewardNodeId = $"f{state.Floor}_r{tracker.NextRewardSeq++}",
                Floor = state.Floor,
                ActIndex = state.ActIndex,
                DecisionSequence = tracker.NextDecisionSequence++,
                Options = state.OfferedCards
                    .Select(c => new SpireLabRewardOption(c.Id.ToString(), c.CurrentUpgradeLevel))
                    .ToList(),
                PickedIndex = pickedIndex,
                PickedInstanceUid = pickedUid
            });
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Failed to record card reward selection: {error}");
        }
        return completed;
    }
}

[HarmonyPatch(typeof(CardReward), nameof(CardReward.OnSkipped))]
internal static class CaptureCardRewardSkippedPatch
{
    private static void Prefix(CardReward __instance)
    {
        if (__instance.Player?.RunState is not RunState runState || !SpireLabRunRecording.IsRecordingActive(runState))
        {
            return;
        }
        List<CardModel> offered = __instance.Cards.ToList();
        if (offered.Count == 0)
        {
            return;
        }
        SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
        tracker.Rewards.Add(new SpireLabRewardNode
        {
            RewardNodeId = $"f{runState.TotalFloor}_r{tracker.NextRewardSeq++}",
            Floor = runState.TotalFloor,
            ActIndex = runState.CurrentActIndex,
            DecisionSequence = tracker.NextDecisionSequence++,
            Options = offered
                .Select(c => new SpireLabRewardOption(c.Id.ToString(), c.CurrentUpgradeLevel))
                .ToList(),
            PickedIndex = -1,
            PickedInstanceUid = null
        });
    }
}

[HarmonyPatch(typeof(EventSynchronizer), "ChooseOptionForEvent", [typeof(Player), typeof(int)])]
internal static class CaptureEventDecisionPatch
{
    private sealed record CardState(string Title, int UpgradeLevel);
    private sealed record InventoryItem(ModelId Id, string Title);

    private sealed record PlayerState(
        int Hp, int MaxHp, int Gold, Dictionary<string, CardState> Deck, InventoryItem[] Relics, InventoryItem[] Potions)
    {
        internal static PlayerState Capture(Player player) => new(
            player.Creature.CurrentHp,
            player.Creature.MaxHp,
            player.Gold,
            player.Deck.Cards.ToDictionary(
                SpireLabRunRecording.GetOrAssignCardUid,
                card => new CardState(SafeText(() => card.TitleLocString, card.Id.Entry), card.CurrentUpgradeLevel)),
            player.Relics.Select(r => new InventoryItem(r.Id, SafeText(() => r.Title, r.Id.Entry))).ToArray(),
            player.Potions.Select(p => new InventoryItem(p.Id, SafeText(() => p.Title, p.Id.Entry))).ToArray());
    }

    private sealed record Selection(
        Player Player, SpireLabRunTracker Tracker, SpireLabEventDecisionNode Decision, PlayerState Before, int TaskIndex);

    private static void Prefix(EventSynchronizer __instance, Player player, int optionIndex,
        List<Task> ____pendingOptionTasks, out Selection? __state)
    {
        __state = null;
        try
        {
            if (player.RunState is not RunState runState || !SpireLabRunRecording.IsRecordingActive(runState)
                || !LocalContext.IsMe(player))
            {
                return;
            }

            EventModel eventForPlayer = __instance.GetEventForPlayer(player);
            if (eventForPlayer is AncientEventModel)
            {
                return;
            }
            IReadOnlyList<EventOption> options = eventForPlayer.CurrentOptions;
            if (eventForPlayer.IsFinished || optionIndex < 0 || optionIndex >= options.Count
                || options[optionIndex].IsProceed || options[optionIndex].IsLocked)
            {
                return;
            }

            PlayerState before = PlayerState.Capture(player);
            SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
            var decision = new SpireLabEventDecisionNode
            {
                EventNodeId = $"f{runState.TotalFloor}_e{tracker.NextEventSeq++}",
                Floor = runState.TotalFloor,
                ActIndex = runState.CurrentActIndex,
                DecisionSequence = tracker.NextDecisionSequence++,
                EventId = eventForPlayer.Id.ToString(),
                EventTitle = SafeText(() => eventForPlayer.Title, eventForPlayer.Id.Entry),
                Options = options.Select(option => new SpireLabEventOptionRecord(
                    option.TextKey,
                    SafeText(() => option.Title, option.TextKey),
                    SafeText(() => option.Description, option.TextKey),
                    option.IsLocked,
                    option.Relic?.Id.ToString())).ToList(),
                ChosenIndex = optionIndex
            };
            __state = new Selection(player, tracker, decision, before, ____pendingOptionTasks.Count);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Failed to capture event options: {error}");
        }
    }

    private static void Postfix(List<Task> ____pendingOptionTasks, Selection? __state)
    {
        if (__state != null && __state.TaskIndex < ____pendingOptionTasks.Count)
        {
            // The event synchronizer waits for this task before leaving the room.
            ____pendingOptionTasks[__state.TaskIndex] = RecordOutcome(____pendingOptionTasks[__state.TaskIndex], __state);
        }
    }

    private static async Task RecordOutcome(Task optionTask, Selection selection)
    {
        await optionTask;
        try
        {
            PlayerState after = PlayerState.Capture(selection.Player);
            selection.Tracker.Events.Add(selection.Decision with { OutcomeSummary = Summarize(selection.Before, after) });
        }
        catch (Exception error)
        {
            selection.Tracker.Events.Add(selection.Decision);
            Log.Error($"[SpireLab] Failed to summarize event outcome: {error}");
        }
    }

    private static string SafeText(Func<LocString> getText, string fallback)
    {
        LocString? text = null;
        try
        {
            text = getText();
            return text.GetFormattedText();
        }
        catch (Exception)
        {
            try
            {
                return text?.GetRawText() ?? fallback;
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }

    private static string? Summarize(PlayerState before, PlayerState after)
    {
        var parts = new List<string>();
        AddDelta("HP", after.Hp - before.Hp);
        AddDelta(Text("最大 HP", "Max HP"), after.MaxHp - before.MaxHp);
        AddDelta(Text("金币", "Gold"), after.Gold - before.Gold);
        AddNames(Text("获得牌", "Cards gained"), after.Deck.Keys.Except(before.Deck.Keys).Select(uid => after.Deck[uid].Title));
        AddNames(Text("移除牌", "Cards removed"), before.Deck.Keys.Except(after.Deck.Keys).Select(uid => before.Deck[uid].Title));
        AddNames(Text("升级牌", "Cards upgraded"), after.Deck.Keys.Intersect(before.Deck.Keys)
            .Where(uid => after.Deck[uid].UpgradeLevel > before.Deck[uid].UpgradeLevel).Select(uid => after.Deck[uid].Title));
        AddInventoryChanges(before.Relics, after.Relics, Text("获得遗物", "Relics gained"), Text("失去遗物", "Relics lost"));
        AddInventoryChanges(before.Potions, after.Potions, Text("获得药水", "Potions gained"), Text("失去药水", "Potions lost"));
        return parts.Count > 0 ? string.Join(" · ", parts) : null;

        void AddDelta(string label, int delta)
        {
            if (delta != 0)
            {
                parts.Add($"{label} {delta:+0;-0}");
            }
        }

        void AddNames(string label, IEnumerable<string> names)
        {
            string items = string.Join(", ", names.GroupBy(name => name)
                .Select(group => group.Count() > 1 ? $"{group.Key} ×{group.Count()}" : group.Key));
            if (items.Length > 0)
            {
                parts.Add($"{label}: {items}");
            }
        }

        void AddInventoryChanges(InventoryItem[] oldItems, InventoryItem[] newItems, string gained, string lost)
        {
            AddNames(gained, ExtraItems(newItems, oldItems));
            AddNames(lost, ExtraItems(oldItems, newItems));
        }

        static IEnumerable<string> ExtraItems(InventoryItem[] items, InventoryItem[] other) => items
            .GroupBy(item => item.Id)
            .SelectMany(group => group.Skip(other.Count(item => item.Id == group.Key)))
            .Select(item => item.Title);
    }
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Upgrade), [typeof(CardModel), typeof(CardPreviewStyle)])]
internal static class CaptureCardUpgradePatch
{
    private static void Postfix(CardModel card) =>
        SpireLabCaptureRuntime.RecordLineage(card, "Upgrade", $"+{card.CurrentUpgradeLevel}");
}

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromDeck), [typeof(CardModel), typeof(bool)])]
internal static class CaptureCardRemovePatch
{
    private static void Prefix(CardModel card) =>
        SpireLabCaptureRuntime.RecordLineage(card, "Remove", card.Id.Entry);
}

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromDeck), [typeof(IReadOnlyList<CardModel>), typeof(bool)])]
internal static class CaptureCardRemoveListPatch
{
    private static void Prefix(IReadOnlyList<CardModel> cards)
    {
        foreach (CardModel card in cards)
        {
            SpireLabCaptureRuntime.RecordLineage(card, "Remove", card.Id.Entry);
        }
    }
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Transform), [typeof(CardModel), typeof(CardModel), typeof(CardPreviewStyle)])]
internal static class CaptureCardTransformPatch
{
    private static void Prefix(CardModel original, CardModel replacement) =>
        SpireLabCaptureRuntime.RecordLineage(original, "Transform", replacement.Id.Entry);
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Transform), [typeof(IEnumerable<CardTransformation>), typeof(MegaCrit.Sts2.Core.Random.Rng), typeof(CardPreviewStyle)])]
internal static class CaptureCardTransformListPatch
{
    private static void Prefix(IEnumerable<CardTransformation> transformations)
    {
        foreach (CardTransformation item in transformations)
        {
            SpireLabCaptureRuntime.RecordLineage(item.Original, "Transform", item.Replacement?.Id.Entry);
        }
    }
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Enchant), [typeof(EnchantmentModel), typeof(CardModel), typeof(decimal)])]
internal static class CaptureCardEnchantPatch
{
    private static void Postfix(EnchantmentModel enchantment, CardModel card, decimal amount) =>
        SpireLabCaptureRuntime.RecordLineage(card, "Enchant", $"{enchantment.Id.Entry}:{amount}");
}

// Native stone-tablet style Spire Lab snapshot recording toggle on the Singleplayer Character Select screen.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen))]
internal static class CharacterSelectRecordingTogglePatch
{
    private const string ButtonName = "SpireLabCharSelectRecordButton";

    [HarmonyPostfix]
    [HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen._Ready))]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen __instance)
    {
        try
        {
            EnsureToggle(__instance);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not attach character-select snapshot toggle: {error}");
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen.OnSubmenuOpened))]
    private static void AfterOpened(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen __instance)
    {
        try
        {
            Button btn = EnsureToggle(__instance);
            ApplyStoneVisual(btn, SpireLabSettings.Current.DefaultRecordNormalRuns);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not sync character-select snapshot toggle: {error}");
        }
    }

    private static Button EnsureToggle(Control screen)
    {
        if (screen.GetNodeOrNull<Button>(ButtonName) is { } existing)
        {
            return existing;
        }

        var btn = new Button
        {
            Name = ButtonName,
            FocusMode = Control.FocusModeEnum.None,
            TooltipText = Text(
                "开启后，本局正常爬塔将在每次进战前自动记录快照与三选一决策，供 Spire Lab 复盘与历史分叉。",
                "When enabled, this normal run records pre-combat snapshots and card choices for Spire Lab.")
        };
        btn.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        btn.OffsetLeft = -310;
        btn.OffsetRight = -44;
        btn.OffsetTop = 48;
        btn.OffsetBottom = 102;
        btn.AddThemeFontSizeOverride("font_size", 20);
        btn.AddThemeConstantOverride("outline_size", 4);
        btn.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.08f, 0.10f, 0.92f));
        if (GameFont is { } font)
        {
            btn.AddThemeFontOverride("font", font);
        }

        btn.Pressed += () =>
        {
            bool next = !SpireLabSettings.Current.DefaultRecordNormalRuns;
            SpireLabSettings.Save(SpireLabSettings.Current with { DefaultRecordNormalRuns = next });
            ApplyStoneVisual(btn, next);
        };

        ApplyStoneVisual(btn, SpireLabSettings.Current.DefaultRecordNormalRuns);
        screen.AddChildSafely(btn);
        return btn;
    }

    private static void ApplyStoneVisual(Button btn, bool active)
    {
        btn.Text = active
            ? Text("✓  快照录制：开", "✓  Lab Record: ON")
            : Text("○  快照录制：关", "○  Lab Record: OFF");

        Color fill = active ? new Color("254C57F2") : new Color("1B2F37E8");
        Color hover = active ? new Color("2E5F6DF5") : new Color("233D47F0");
        Color pressed = new Color("16262DF5");
        Color border = active ? new Color("6CA3B0") : new Color("3B5A66");
        Color textColor = active ? StsColors.gold : StsColors.cream;

        btn.AddThemeStyleboxOverride("normal", StoneSlab(fill, border));
        btn.AddThemeStyleboxOverride("hover", StoneSlab(hover, new Color("8CC4D0")));
        btn.AddThemeStyleboxOverride("pressed", StoneSlab(pressed, border));
        btn.AddThemeColorOverride("font_color", textColor);
        btn.AddThemeColorOverride("font_hover_color", StsColors.gold);
        btn.AddThemeColorOverride("font_pressed_color", StsColors.gold);
    }

    private static StyleBoxFlat StoneSlab(Color fill, Color rim)
    {
        var style = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = rim,
            ShadowColor = new Color(0f, 0f, 0f, 0.55f),
            ShadowSize = 6,
            ShadowOffset = new Vector2(0, 3)
        };
        style.SetCornerRadiusAll(8);
        style.BorderWidthLeft = 2;
        style.BorderWidthRight = 2;
        style.BorderWidthTop = 2;
        style.BorderWidthBottom = 4;
        style.ContentMarginLeft = 18;
        style.ContentMarginRight = 18;
        style.ContentMarginTop = 10;
        style.ContentMarginBottom = 10;
        return style;
    }
}

// Discreet per-run recording switch in normal climb runs so the user explicitly chooses whether to record THIS run.
[HarmonyPatch(typeof(NRun), nameof(NRun._Ready))]
internal static class NormalRunRecordingTogglePatch
{
    private const string ToggleName = "SpireLabRunRecordToggle";

    private static void Postfix(NRun __instance)
    {
        if (SpireLabRunRegistry.IsCurrentRunLab())
        {
            return;
        }
        Node host = (Node?)__instance.GlobalUi ?? __instance;
        if (host.GetNodeOrNull(ToggleName) != null)
        {
            return;
        }
        try
        {
            Attach(host);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not attach per-run snapshot toggle: {error}");
        }
    }

    private static void Attach(Node host)
    {
        var dock = new HBoxContainer
        {
            Name = ToggleName,
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        dock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        dock.OffsetLeft = 20;
        dock.OffsetRight = -24;
        dock.OffsetTop = 102;
        dock.OffsetBottom = 136;
        dock.GrowHorizontal = Control.GrowDirection.Begin;

        Button toggleBtn = Chip("", () =>
        {
            if (RunManager.Instance.DebugOnlyGetState() is { } runState && !SpireLabRunRegistry.IsLab(runState))
            {
                bool next = !SpireLabRunRecording.IsRecordingActive(runState);
                SpireLabRunRecording.SetRecording(runState, next);
            }
        }, compact: true);
        dock.AddChild(toggleBtn);

        void Refresh()
        {
            RunState? runState = RunManager.Instance.DebugOnlyGetState();
            bool show = runState != null && !SpireLabRunRegistry.IsLab(runState) && NModalContainer.Instance?.OpenModal == null;
            dock.Visible = show;
            if (!show || runState == null)
            {
                return;
            }
            SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
            toggleBtn.Text = tracker.IsRecording
                ? Text($"● 录制本局快照 ({tracker.CapturedCount})", $"● Rec Snapshot ({tracker.CapturedCount})")
                : Text("○ 录制本局快照: 关", "○ Rec Snapshot: Off");
            toggleBtn.AddThemeColorOverride("font_color", tracker.IsRecording ? StsColors.gold : MutedText);
        }

        var timer = new Godot.Timer { WaitTime = 0.25, Autostart = true };
        timer.Timeout += Refresh;
        dock.AddChild(timer);
        host.AddChildSafely(dock);
        Refresh();
    }
}
