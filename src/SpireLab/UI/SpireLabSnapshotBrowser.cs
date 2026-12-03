using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Rooms;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

internal sealed class SpireLabSnapshotBrowser
{
    private readonly Action<SpireLabLoadoutPreset, string> _onLoadPreset;
    private readonly Action _onClosed;

    private ColorRect _root = null!;
    private ScrollContainer _snapshotScroll = null!;
    private VBoxContainer _snapshotList = null!;
    private Label _detailLabel = null!;
    private VBoxContainer _decisionsBox = null!;
    private VBoxContainer _confirmation = null!;
    private Label _message = null!;
    private Button _loadBtn = null!;
    private Button _launchBtn = null!;
    private Button _deleteBtn = null!;

    private IReadOnlyList<SpireLabSnapshotEntry> _entries = [];
    private readonly HashSet<string> _expandedRuns = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedBranchParents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _snapshotRows = new(StringComparer.Ordinal);
    private readonly List<string> _visibleSnapshots = [];
    private bool _initialized;
    private SpireLabRunSnapshot? _selected;

    private static readonly Color EventColor = new("ACB7FC");
    private static readonly Regex BbCode = new(@"\[/?[A-Za-z][A-Za-z0-9_]*(?:=[^\]\r\n]*)?\]");

    private SpireLabSnapshotBrowser(Action<SpireLabLoadoutPreset, string> onLoadPreset, Action onClosed)
    {
        _onLoadPreset = onLoadPreset;
        _onClosed = onClosed;
    }

    internal static Control Open(
        Control host,
        Action<SpireLabLoadoutPreset, string> onLoadPreset,
        Action onClosed)
    {
        var browser = new SpireLabSnapshotBrowser(onLoadPreset, onClosed);
        browser.Build(host);
        return browser._root;
    }

    private void Build(Control host)
    {
        _root = new ColorRect
        {
            Name = "SpireLabSnapshotBrowser",
            Color = new Color(0.02f, 0.025f, 0.035f, 0.96f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        host.AddChild(_root);

        var margins = new MarginContainer();
        margins.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        SetMargins(margins, left: 48, right: 48, top: 72, bottom: 72);
        _root.AddChild(margins);

        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 12);
        margins.AddChild(page);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        page.AddChild(header);

        MegaLabel title = Heading(Text("爬塔战前快照与历史决策分叉", "Run Snapshots & Decision Branching"), 34);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(Chip(Text("刷新列表", "Refresh"), () => RefreshList(_selected?.SnapshotId), compact: true));
        header.AddChild(Chip(Text("关闭", "Close"), Close, compact: true));

        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 20);
        page.AddChild(columns);

        // Left: Snapshot list
        var leftPanel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 0.95f };
        leftPanel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 12, 16));
        columns.AddChild(leftPanel);
        var leftBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        leftBox.AddThemeConstantOverride("separation", 8);
        leftPanel.AddChild(leftBox);

        leftBox.AddChild(MakeLabel(Text("已录制局次", "Recorded Runs"), 20, StsColors.gold));
        _snapshotScroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, 340)
        };
        _snapshotList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _snapshotList.AddThemeConstantOverride("separation", 5);
        _snapshotScroll.AddChild(_snapshotList);
        leftBox.AddChild(_snapshotScroll);

        Label boundary = WrappingLabel(16, MutedText);
        boundary.Text = Text(
            "录制开启时保存正常爬塔的战前快照、选牌和普通事件。若原选牌有后续改牌记录，分叉时会列出冲突。",
            "Recording saves normal-run combat snapshots, card choices, and regular events. Branching reports conflicts with later changes to the originally picked card.");
        leftBox.AddChild(boundary);

        // Right: Details & Branching
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.15f };
        rightPanel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 12, 16));
        columns.AddChild(rightPanel);
        var rightOuter = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rightOuter.AddThemeConstantOverride("separation", 8);
        rightPanel.AddChild(rightOuter);

        _detailLabel = WrappingLabel(19, StsColors.cream);
        rightOuter.AddChild(_detailLabel);

        var actionRow = new HBoxContainer();
        actionRow.AddThemeConstantOverride("separation", 10);
        _loadBtn = Chip(Text("载入到实验室", "Load in Lab"), LoadSelectedInLab, compact: true);
        _loadBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _launchBtn = Chip(Text("按快照 RNG 直接开战", "Launch with Snapshot RNG"), () => TaskHelper.RunSafely(LaunchSelected()), primary: true, compact: true);
        _launchBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        actionRow.AddChild(_loadBtn);
        actionRow.AddChild(_launchBtn);
        _deleteBtn = Chip(Text("删除", "Delete"), ConfirmSelectedDeletion, compact: true);
        actionRow.AddChild(_deleteBtn);
        rightOuter.AddChild(actionRow);

        var confirmPanel = new PanelContainer { Visible = false };
        confirmPanel.AddThemeStyleboxOverride("panel", Panel(new Color("38272C"), new Color("936756"), 8, 8));
        _confirmation = new VBoxContainer();
        confirmPanel.AddChild(_confirmation);
        rightOuter.AddChild(confirmPanel);

        _message = WrappingLabel(17, StsColors.gold);
        rightOuter.AddChild(_message);

        rightOuter.AddChild(new HSeparator());
        rightOuter.AddChild(MakeLabel(Text("历史决策（选牌与事件 · 悬停查看效果）", "Decision History (Cards and Events · Hover for Effects)"), 19, StsColors.gold));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightOuter.AddChild(scroll);
        _decisionsBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _decisionsBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_decisionsBox);

        RefreshList(null);
    }

    private void RefreshList(string? selectId, IReadOnlyList<string>? neighbors = null, bool reveal = false)
    {
        HideConfirmation();
        _entries = SpireLabSnapshotStore.Scan(SpireLabSnapshotStore.DefaultDirectory);
        var runs = OrderedRuns();
        if (!_initialized && runs.Count > 0)
        {
            _expandedRuns.Add(runs[0].Key);
            _initialized = true;
        }

        var byId = _entries.ToDictionary(entry => entry.Snapshot.SnapshotId, entry => entry.Snapshot, StringComparer.Ordinal);
        _selected = selectId == null ? null : byId.GetValueOrDefault(selectId);
        if (_selected == null && neighbors != null)
        {
            _selected = neighbors.Select(id => byId.GetValueOrDefault(id)).FirstOrDefault(snap => snap != null);
        }
        if (_selected == null && runs.Count > 0)
        {
            var firstRun = runs.FirstOrDefault(run => _expandedRuns.Contains(run.Key)) ?? runs[0];
            _selected = OrderedOriginals(firstRun.Select(entry => entry.Snapshot)).FirstOrDefault() ?? firstRun.First().Snapshot;
        }

        if (reveal && _selected is { } selected)
        {
            _expandedRuns.Add(SpireLabSnapshotStore.RunGroupKey(selected));
            if (selected.IsBranch && FindRoot(selected, byId) is { } parent)
            {
                _expandedBranchParents.Add(parent);
            }
        }
        RenderRuns(runs);
        RenderSelected();
        if (reveal && _selected != null && _snapshotRows.TryGetValue(_selected.SnapshotId, out Button? row))
        {
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(row) && row.IsInsideTree())
                {
                    _snapshotScroll.EnsureControlVisible(row);
                }
            }).CallDeferred();
        }
    }

    private List<IGrouping<string, SpireLabSnapshotEntry>> OrderedRuns() =>
        _entries.GroupBy(entry => SpireLabSnapshotStore.RunGroupKey(entry.Snapshot), StringComparer.Ordinal)
            .OrderByDescending(run => (run.FirstOrDefault(entry => !entry.Snapshot.IsBranch) ?? run.First()).Snapshot.CapturedAtUtc)
            .ToList();

    private static IOrderedEnumerable<SpireLabRunSnapshot> OrderedOriginals(IEnumerable<SpireLabRunSnapshot> snapshots) =>
        snapshots.Where(snap => !snap.IsBranch).OrderByDescending(snap => snap.Floor).ThenByDescending(snap => snap.CapturedAtUtc);

    private void RenderRuns(List<IGrouping<string, SpireLabSnapshotEntry>>? runs = null)
    {
        HideConfirmation();
        RemoveChildren(_snapshotList);
        _snapshotRows.Clear();
        _visibleSnapshots.Clear();

        foreach (var run in runs ?? OrderedRuns())
        {
            List<SpireLabRunSnapshot> snapshots = run.Select(entry => entry.Snapshot).ToList();
            var originals = OrderedOriginals(snapshots).ToList();
            var branches = snapshots.Where(snap => snap.IsBranch).ToList();
            bool expanded = _expandedRuns.Contains(run.Key);
            SpireLabRunSnapshot highest = snapshots.MaxBy(snap => (snap.Floor, snap.ActIndex))!;
            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", 5);
            _snapshotList.AddChild(header);

            CharacterModel? character = FindModel<CharacterModel>(highest.Preset.CharacterId, "CHARACTER");
            string charName = character == null ? ModelEntry(highest.Preset.CharacterId, "CHARACTER")
                : SafeVisual(() => ModelTitle(character.Title, character.Id), character.Id.Entry);
            string seed = highest.Preset.Seed ?? Text("随机", "Random");
            string count = Text($"{originals.Count} 战", $"{originals.Count} fights");
            if (branches.Count > 0)
            {
                count += Text($" / {branches.Count} 分叉", $" / {branches.Count} branches");
            }
            string title = $"{(expanded ? "▾" : "▸")} {charName} · A{highest.ActIndex + 1}-F{highest.Floor}\n"
                + $"{Text("种子", "Seed")} {seed} · {count}";
            Button toggle = ListButton(title, () =>
            {
                Toggle(_expandedRuns, run.Key);
                RenderRuns();
            });
            Texture2D? icon = character == null ? null : SafeVisual<Texture2D?>(() => character.IconTexture, null);
            if (icon != null)
            {
                AddIcon(toggle, icon);
            }
            else
            {
                toggle.Text = $"{Text("[角]", "[CHAR]")} {toggle.Text}";
            }

            List<string> runIds = snapshots.Select(snap => snap.RunId).Distinct(StringComparer.Ordinal).ToList();
            header.AddChild(toggle);
            header.AddChild(Chip(Text("删除整局", "Delete Run"),
                () => ConfirmDeletion(null, runIds, originals.Count, branches.Count), compact: true));
            if (!expanded)
            {
                continue;
            }

            var byId = snapshots.ToDictionary(snap => snap.SnapshotId, StringComparer.Ordinal);
            var byRoot = branches.ToLookup(branch => FindRoot(branch, byId), StringComparer.Ordinal);
            foreach (SpireLabRunSnapshot original in originals)
            {
                RenderOriginalRow(original, byRoot[original.SnapshotId].ToList());
            }
            foreach (SpireLabRunSnapshot orphan in byRoot[null])
            {
                RenderBranchRow(orphan, independent: true);
            }
        }
    }

    private void RenderOriginalRow(SpireLabRunSnapshot snap, List<SpireLabRunSnapshot> branches)
    {
        EncounterModel? encounter = FindModel<EncounterModel>(snap.Preset.EncounterId, "ENCOUNTER");
        string encounterName = encounter == null ? ModelEntry(snap.Preset.EncounterId, "ENCOUNTER")
            : SafeVisual(() => ModelTitle(encounter.Title, encounter.Id), encounter.Id.Entry);
        RoomType room = SafeVisual(() => encounter?.RoomType, null)
            ?? (Enum.TryParse(snap.RoomType, ignoreCase: true, out RoomType savedRoom) ? savedRoom : RoomType.Monster);
        var (mapPoint, badge) = room switch
        {
            RoomType.Boss => (MapPointType.Boss, Text("[首领]", "[Boss]")),
            RoomType.Elite => (MapPointType.Elite, Text("[精英]", "[Elite]")),
            _ => (MapPointType.Monster, Text("[普通]", "[Fight]"))
        };
        Texture2D? icon = SafeVisual<Texture2D?>(() =>
        {
            string? path = ImageHelper.GetRoomIconPath(mapPoint, room, room == RoomType.Boss ? encounter?.Id : null);
            return path != null && ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        }, null);

        string summary = Text($"选牌:{snap.RewardHistory.Count} · 事件:{snap.EventHistory.Count}",
            $"Cards:{snap.RewardHistory.Count} · Events:{snap.EventHistory.Count}");
        string title = $"A{snap.ActIndex + 1}-F{snap.Floor} · {encounterName}\n{summary}";
        if (icon == null)
        {
            title = $"{badge} {title}";
        }
        var row = IndentedRow(13);
        Button select = AddSnapshotRow(row, snap, title);
        if (icon != null)
        {
            AddIcon(select, icon);
        }

        if (branches.Count == 0)
        {
            return;
        }
        bool expanded = _expandedBranchParents.Contains(snap.SnapshotId);
        string arrow = expanded ? "▾" : "▸";
        row.AddChild(Chip(Text($"{arrow} {branches.Count} 分叉", $"{arrow} {branches.Count} branches"), () =>
        {
            Toggle(_expandedBranchParents, snap.SnapshotId);
            RenderRuns();
        }, compact: true));
        if (expanded)
        {
            foreach (SpireLabRunSnapshot branch in branches)
            {
                RenderBranchRow(branch, independent: false);
            }
        }
    }

    private void RenderBranchRow(SpireLabRunSnapshot snap, bool independent)
    {
        string label = independent ? Text("[独立分叉] ", "[Independent branch] ") : "↳ ";
        AddSnapshotRow(IndentedRow(independent ? 13 : 34), snap, label + LocalizedBranchLabel(snap));
    }

    private HBoxContainer IndentedRow(int left)
    {
        var margin = new MarginContainer();
        SetMargins(margin, left, 0, 0, 0);
        _snapshotList.AddChild(margin);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 5);
        margin.AddChild(row);
        return row;
    }

    private static Button ListButton(string title, Action pressed, bool selected = false)
    {
        Button button = Chip(title, pressed, compact: true);
        button.Alignment = HorizontalAlignment.Left;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (selected)
        {
            StyleSelectedRow(button, selected: true);
        }
        return button;
    }

    private static void StyleSelectedRow(Button button, bool selected)
    {
        button.AddThemeStyleboxOverride("normal",
            Panel(new Color(selected ? "574526" : "1E333C"), selected ? StsColors.gold : RowBorderColor, 8, 8));
        button.AddThemeStyleboxOverride("hover",
            Panel(new Color(selected ? "71562D" : "294552"), StsColors.gold, 8, 8));
        button.AddThemeColorOverride("font_color", selected ? StsColors.gold : StsColors.cream);
    }

    private Button AddSnapshotRow(HBoxContainer row, SpireLabRunSnapshot snap, string title)
    {
        Button button = ListButton(title, () => SelectSnapshot(snap), _selected?.SnapshotId == snap.SnapshotId);
        row.AddChild(button);
        _snapshotRows.Add(snap.SnapshotId, button);
        _visibleSnapshots.Add(snap.SnapshotId);
        return button;
    }

    private static void AddIcon(Button button, Texture2D icon)
    {
        button.Icon = icon;
        button.ExpandIcon = true;
        button.AddThemeConstantOverride("icon_max_width", 25);
    }

    private static string? FindRoot(SpireLabRunSnapshot branch, IReadOnlyDictionary<string, SpireLabRunSnapshot> byId)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { branch.SnapshotId };
        string? parentId = branch.ParentSnapshotId;
        while (parentId != null && visited.Add(parentId) && byId.TryGetValue(parentId, out SpireLabRunSnapshot? parent))
        {
            if (parent.RunId != branch.RunId)
            {
                break;
            }
            if (!parent.IsBranch)
            {
                return parentId;
            }
            parentId = parent.ParentSnapshotId;
        }
        return null;
    }

    private static string LocalizedBranchLabel(SpireLabRunSnapshot snap)
    {
        string? label = snap.BranchLabel;
        int separator = label?.IndexOf('_') ?? -1;
        if (label == null || separator < 2 || label[0] != 'F' || !int.TryParse(label.AsSpan(1, separator - 1), out _))
        {
            return $"F{snap.Floor} · {Text("历史选牌分叉", "Card choice branch")}";
        }
        string floor = label[..separator];
        string action = label[(separator + 1)..];
        if (action == "skip")
        {
            return $"{floor} {Text("跳过", "Skip")}";
        }
        if (action.StartsWith("pick_", StringComparison.Ordinal))
        {
            action = action[5..];
        }
        string card = FormatCard(new SpireLabRewardOption(action, 0));
        return $"{floor} {Text("改选", "Pick")} {card}";
    }

    private static void Toggle(HashSet<string> expanded, string id)
    {
        if (!expanded.Remove(id))
        {
            expanded.Add(id);
        }
    }

    private void SelectSnapshot(SpireLabRunSnapshot snapshot)
    {
        HideConfirmation();
        if (_selected?.SnapshotId == snapshot.SnapshotId)
        {
            return;
        }
        if (_selected != null && _snapshotRows.TryGetValue(_selected.SnapshotId, out Button? previous))
        {
            StyleSelectedRow(previous, selected: false);
        }
        _selected = snapshot;
        StyleSelectedRow(_snapshotRows[snapshot.SnapshotId], selected: true);
        _message.Text = "";
        RenderSelected();
    }

    private void ConfirmSelectedDeletion()
    {
        if (_selected is { } snap)
        {
            int children = snap.IsBranch ? 0 : SpireLabSnapshotStore.DescendantIds(_entries, snap.SnapshotId).Count;
            ConfirmDeletion(snap, [snap.RunId], 1, children);
        }
    }

    private void ConfirmDeletion(SpireLabRunSnapshot? snap, IReadOnlyList<string> runIds, int originalCount, int branchCount)
    {
        HideConfirmation();
        string prompt = snap switch
        {
            null => Text($"确认删除本局全部 {originalCount} 条快照与 {branchCount} 条分叉？",
                $"Delete all {originalCount} snapshots and {branchCount} branches from this run?"),
            { IsBranch: true } => Text("确认删除此分叉记录？", "Delete this branch?"),
            _ => Text("确认删除此快照？", "Delete this snapshot?")
        };
        Label message = WrappingLabel(16, StsColors.cream);
        message.Text = prompt;
        _confirmation.AddChild(message);

        CheckBox? includeBranches = null;
        if (snap is { IsBranch: false } && branchCount > 0)
        {
            includeBranches = new CheckBox
            {
                Text = Text($"同时删除下属 {branchCount} 条分叉", $"Also delete {branchCount} descendant branches"),
                ButtonPressed = true
            };
            includeBranches.AddThemeFontSizeOverride("font_size", 16);
            if (GameFont is { } font)
            {
                includeBranches.AddThemeFontOverride("font", font);
            }
            _confirmation.AddChild(includeBranches);
        }

        var actions = new HBoxContainer();
        _confirmation.AddChild(actions);
        actions.AddChild(Chip(Text("确认删除", "Confirm Delete"), () =>
            Delete(snap, runIds, includeBranches?.ButtonPressed ?? true), primary: true, compact: true));
        actions.AddChild(Chip(Text("取消", "Cancel"), HideConfirmation, compact: true));
        ((Control)_confirmation.GetParent()).Show();
    }

    private void HideConfirmation()
    {
        ((Control)_confirmation.GetParent()).Hide();
        RemoveChildren(_confirmation);
    }

    private void Delete(SpireLabRunSnapshot? snap, IReadOnlyList<string> runIds, bool includeBranches)
    {
        string? preferred = _selected?.SnapshotId;
        int position = preferred == null ? -1 : _visibleSnapshots.IndexOf(preferred);
        List<string> neighbors = _visibleSnapshots.Skip(position + 1)
            .Concat(_visibleSnapshots.Take(Math.Max(0, position)).Reverse()).ToList();
        string directory = SpireLabSnapshotStore.DefaultDirectory;
        try
        {
            int deletedFiles;
            if (snap == null)
            {
                deletedFiles = runIds.Sum(id => SpireLabSnapshotStore.DeleteRun(directory, id).FileCount);
            }
            else
            {
                deletedFiles = SpireLabSnapshotStore.DeleteSnapshot(directory, snap.SnapshotId, includeBranches).FileCount;
            }
            RefreshList(preferred, neighbors, reveal: true);
            _message.Text = Text($"已删除 {deletedFiles} 个文件。", $"Deleted {deletedFiles} files.");
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not delete snapshots: {error}");
            RefreshList(preferred, neighbors, reveal: true);
            _message.Text = Text("删除快照失败。", "Could not delete snapshots.") + "\n" + error.Message;
        }
    }

    private static void RemoveChildren(Control parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static T SafeVisual<T>(Func<T> render, T fallback)
    {
        try
        {
            return render();
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private void RenderSelected()
    {
        NHoverTipSet.Clear();
        RemoveChildren(_decisionsBox);

        bool hasSelection = _selected != null;
        _loadBtn.Disabled = !hasSelection;
        _launchBtn.Disabled = !hasSelection;
        _deleteBtn.Disabled = !hasSelection;

        if (_selected is not { } snap)
        {
            _detailLabel.Text = Text(
                "暂无已录制快照。请在正常爬塔时开启右上角「录制本局快照」，或在实验室勾选「正常爬塔默认录制快照」。",
                "No snapshots yet. Enable per-run recording in a normal run or enable default recording in Spire Lab.");
            return;
        }

        string branchInfo = snap.IsBranch ? LocalizedBranchLabel(snap) : Text("原始战前快照", "Original pre-combat snapshot");
        string rngInfo = snap.RunRngCounters != null && snap.PlayerRngCounters != null
            ? Text("已含战前 RNG 计数器", "Pre-combat RNG counters saved")
            : Text("无 RNG 计数器", "No RNG counters");

        _detailLabel.Text = Text(
            $"{branchInfo} · A{snap.ActIndex + 1}-F{snap.Floor}  |  种子: {snap.Preset.Seed ?? "随机"}\nHP: {snap.Preset.CurrentHp}/{snap.Preset.MaxHp}  金币: {snap.Preset.Gold}  牌组: {snap.Preset.Deck.Count} 张  遗物: {snap.Preset.Relics.Count} 个  |  {rngInfo}",
            $"{branchInfo} · A{snap.ActIndex + 1}-F{snap.Floor}  |  Seed: {snap.Preset.Seed ?? "Random"}\nHP: {snap.Preset.CurrentHp}/{snap.Preset.MaxHp}  Gold: {snap.Preset.Gold}  Deck: {snap.Preset.Deck.Count}  Relics: {snap.Preset.Relics.Count}  |  {rngInfo}");

        if (snap.RewardHistory.Count == 0 && snap.EventHistory.Count == 0)
        {
            Label empty = WrappingLabel(17, MutedText);
            empty.Text = Text("此快照之前尚未记录到选牌或普通事件。", "No card choices or regular events were recorded before this snapshot.");
            _decisionsBox.AddChild(empty);
            return;
        }

        var timeline = snap.RewardHistory
            .Select(reward => (reward.Floor, reward.DecisionSequence, Render: (Action)(() => RenderReward(snap, reward))))
            .Concat(snap.EventHistory.Select(decision =>
                (decision.Floor, decision.DecisionSequence, Render: (Action)(() => RenderEvent(decision)))));
        foreach (var entry in timeline.OrderBy(entry => entry.Floor).ThenBy(entry => entry.DecisionSequence ?? 0))
        {
            entry.Render();
        }
    }

    private VBoxContainer AddDecisionPanel()
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("10131A"), RowBorderColor, 8, 10));
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 6);
        panel.AddChild(content);
        _decisionsBox.AddChild(panel);
        return content;
    }

    private void RenderReward(SpireLabRunSnapshot snap, SpireLabRewardNode reward)
    {
        VBoxContainer content = AddDecisionPanel();
        string picked = reward.PickedIndex >= 0 && reward.PickedIndex < reward.Options.Count
            ? FormatCard(reward.Options[reward.PickedIndex])
            : Text("跳过", "Skipped");
        Label title = WrappingLabel(18, StsColors.gold);
        title.Text = Text($"[选牌] 第 {reward.Floor} 层 · 原选 {picked}", $"[Card choice] Floor {reward.Floor} · Picked {picked}");
        content.AddChild(title);

        int conflicts = string.IsNullOrEmpty(reward.PickedInstanceUid)
            ? 0
            : snap.CardLineage.Count(e => e.InstanceUid == reward.PickedInstanceUid);
        if (conflicts > 0)
        {
            content.AddChild(MakeLabel(Text($"已有 {conflicts} 条后续改牌记录", $"{conflicts} downstream card changes"), 15, new Color("F08A6C")));
        }

        var options = new HFlowContainer();
        options.AddThemeConstantOverride("h_separation", 6);
        options.AddThemeConstantOverride("v_separation", 4);
        content.AddChild(options);

        for (int i = 0; i < reward.Options.Count; i++)
        {
            int optIndex = i;
            SpireLabRewardOption option = reward.Options[i];
            string cardName = FormatCard(option);
            bool chosen = optIndex == reward.PickedIndex;
            Button btn = Chip(chosen ? $"✓ {cardName}" : Text($"改选 {cardName}", $"Pick {cardName}"),
                () => CreateBranch(reward.RewardNodeId, optIndex), compact: true);
            btn.Disabled = chosen;
            btn.MouseFilter = Control.MouseFilterEnum.Stop;
            AddCardPreview(btn, option, cardName);
            options.AddChild(btn);
        }

        if (reward.PickedIndex >= 0)
        {
            options.AddChild(Chip(Text("改为跳过", "Change to Skip"),
                () => CreateBranch(reward.RewardNodeId, -1), compact: true));
        }
    }

    private void RenderEvent(SpireLabEventDecisionNode decision)
    {
        VBoxContainer content = AddDecisionPanel();
        Label title = WrappingLabel(18, EventColor);
        title.Text = Text($"[事件] 第 {decision.Floor} 层 · {PlainText(decision.EventTitle)}",
            $"[Event] Floor {decision.Floor} · {PlainText(decision.EventTitle)}");
        content.AddChild(title);

        for (int i = 0; i < decision.Options.Count; i++)
        {
            SpireLabEventOptionRecord option = decision.Options[i];
            bool chosen = i == decision.ChosenIndex;
            string labelText = PlainText(option.Title);
            if (option.IsLocked)
            {
                labelText += Text("（锁定）", " (Locked)");
            }
            Label label = WrappingLabel(16, option.IsLocked ? MutedText : chosen ? EventColor : StsColors.cream);
            label.Text = chosen ? $"✓ {labelText}" : labelText;
            label.MouseFilter = Control.MouseFilterEnum.Stop;
            label.TooltipText = $"{PlainText(option.Title)}\n{PlainText(option.Description)}";
            label.MouseEntered += () =>
            {
                try
                {
                    var locTitle = LocString.GetIfExists("events", option.TextKey + ".title");
                    if (locTitle != null && locTitle.GetFormattedText() == option.Title)
                    {
                        NHoverTipSet.CreateAndShow(label, new HoverTip(locTitle, option.Description), HoverTipAlignment.Left);
                    }
                }
                catch (Exception)
                {
                    // TooltipText uses the recorded text when a live localization lookup fails.
                }
            };
            label.MouseExited += () => NHoverTipSet.Remove(label);
            content.AddChild(label);
        }

        if (!string.IsNullOrWhiteSpace(decision.OutcomeSummary))
        {
            Label outcome = WrappingLabel(16, StsColors.cream);
            outcome.Text = PlainText(decision.OutcomeSummary);
            content.AddChild(outcome);
        }
    }

    private static void AddCardPreview(Button button, SpireLabRewardOption option, string title)
    {
        button.TooltipText = title;
        CardModel? model = FindModel<CardModel>(option.CardId, "CARD");
        if (model == null)
        {
            return;
        }

        button.TooltipText = SafeVisual(() =>
        {
            CardModel preview = model;
            if (option.UpgradeLevel > 0)
            {
                preview = model.ToMutable();
                int level = Math.Min(option.UpgradeLevel, preview.MaxUpgradeLevel);
                for (int i = 0; i < level; i++)
                {
                    preview.UpgradeInternal();
                    preview.FinalizeUpgradeInternal();
                }
            }
            string cost = preview.EnergyCost.CostsX ? "X" : preview.EnergyCost.GetWithModifiers(CostModifiers.None).ToString();
            string description = PlainText(preview.GetDescriptionForPile(PileType.None));
            return Text($"{title} · 费用 {cost} · {preview.Type}\n{description}", $"{title} · Cost {cost} · {preview.Type}\n{description}");
        }, title);

        button.MouseEntered += () =>
        {
            try
            {
                NHoverTipSet.CreateAndShow(button,
                    HoverTipFactory.FromCardWithCardHoverTips(model, upgrade: option.UpgradeLevel > 0),
                    HoverTipAlignment.Left);
            }
            catch (Exception)
            {
                // The built-in control tooltip remains available with name and card effect.
            }
        };
        button.MouseExited += () => NHoverTipSet.Remove(button);
    }

    private static string PlainText(string text) => BbCode.Replace(text, "");

    private void CreateBranch(string rewardNodeId, int targetOptionIndex)
    {
        if (_selected == null)
        {
            return;
        }
        SpireLabBranchResult result = SpireLabBranchEngine.CreateBranch(_selected, rewardNodeId, targetOptionIndex);
        if (!result.Success || result.BranchSnapshot == null)
        {
            _message.Text = Text("分叉被拒绝：", "Branch refused: ") + result.Message;
            return;
        }

        try
        {
            SpireLabSnapshotStore.Save(SpireLabSnapshotStore.DefaultDirectory, result.BranchSnapshot, isBranch: true);
            _message.Text = Text(
                $"已生成分叉快照 {result.BranchSnapshot.SnapshotId}（原快照未修改）。注意：改牌后抽牌序列会随牌组变化自然分叉。",
                $"Created branch {result.BranchSnapshot.SnapshotId} (original snapshot preserved).");
            RefreshList(result.BranchSnapshot.SnapshotId, reveal: true);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not save branch snapshot: {error}");
            _message.Text = Text("保存分叉失败。", "Could not save branch.") + "\n" + error.Message;
        }
    }

    private void LoadSelectedInLab()
    {
        if (_selected == null)
        {
            return;
        }
        SpireLabRunSnapshot snap = _selected;
        NHoverTipSet.Clear();
        _root.QueueFreeSafely();
        _onLoadPreset(snap.Preset, snap.SnapshotId);
        _onClosed();
    }

    private async Task LaunchSelected()
    {
        if (_selected == null)
        {
            return;
        }
        SpireLabRunSnapshot snap = _selected;
        _loadBtn.Disabled = true;
        _launchBtn.Disabled = true;
        _deleteBtn.Disabled = true;
        try
        {
            _message.Text = Text("正在按快照 RNG 启动战斗…", "Launching snapshot combat…");
            await SpireLabLauncher.LaunchSnapshot(snap);
            if (GodotObject.IsInstanceValid(_root))
            {
                NHoverTipSet.Clear();
                _root.QueueFreeSafely();
            }
            _onClosed();
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not launch snapshot: {error}");
            if (GodotObject.IsInstanceValid(_message))
            {
                _message.Text = Text("无法启动快照战斗。", "Could not launch snapshot.") + "\n" + error.Message;
                _loadBtn.Disabled = false;
                _launchBtn.Disabled = false;
                _deleteBtn.Disabled = false;
            }
        }
    }

    private void Close()
    {
        NHoverTipSet.Clear();
        _root.QueueFreeSafely();
        _onClosed();
    }

    private static string FormatCard(SpireLabRewardOption option)
    {
        CardModel? model = FindModel<CardModel>(option.CardId, "CARD");
        string fallback = ModelEntry(option.CardId, "CARD");
        string title = model == null ? fallback : SafeVisual(() => PlainText(model.Title), fallback);
        return option.UpgradeLevel > 0 ? $"{title}+{option.UpgradeLevel}" : title;
    }

    private static T? FindModel<T>(string id, string category) where T : AbstractModel =>
        SafeVisual(() => ModelDb.GetByIdOrNull<T>(SpireLabLoadoutPreset.ParseId(id, category)), null);

    private static string ModelEntry(string id, string category) =>
        SafeVisual(() => SpireLabLoadoutPreset.ParseId(id, category).Entry, id);
}
