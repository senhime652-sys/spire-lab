using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

internal sealed class SpireLabSnapshotBrowser
{
    private readonly Action<SpireLabLoadoutPreset, string> _onLoadPreset;
    private readonly Action _onClosed;

    private ColorRect _root = null!;
    private ItemList _snapshotList = null!;
    private Label _detailLabel = null!;
    private VBoxContainer _rewardsBox = null!;
    private Label _message = null!;
    private Button _loadBtn = null!;
    private Button _launchBtn = null!;

    private IReadOnlyList<SpireLabSnapshotEntry> _entries = [];
    private SpireLabRunSnapshot? _selected;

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

        leftBox.AddChild(MakeLabel(Text("已录制快照与分叉（最新在前）", "Captured Snapshots & Branches (Newest First)"), 20, StsColors.gold));
        _snapshotList = new ItemList
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 340),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _snapshotList.AddThemeStyleboxOverride("panel", Panel(new Color("10131A"), RowBorderColor, 8, 8));
        _snapshotList.AddThemeColorOverride("font_color", StsColors.cream);
        _snapshotList.AddThemeFontSizeOverride("font_size", 18);
        if (GameFont is { } font)
        {
            _snapshotList.AddThemeFontOverride("font", font);
        }
        _snapshotList.ItemSelected += index => SelectSnapshot((int)index);
        leftBox.AddChild(_snapshotList);

        Label boundary = WrappingLabel(16, MutedText);
        boundary.Text = Text(
            "边界说明：仅在「录制本局快照」开启期间捕获正常爬塔的战前快照与选牌/改牌血缘；关闭时不落盘。原快照复原开局 RNG 计数器；历史分叉会生成独立分叉文件（原快照不变），若原选牌后续已被升级/删除/变化/附魔则拒绝静默修改并列出冲突链。",
            "Boundaries: Captures normal runs only while recording is ON. Unmodified snapshots restore opening RNG counters; branches save to separate files and refuse silent edits when downstream lineage conflicts exist.");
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
        rightOuter.AddChild(actionRow);

        _message = WrappingLabel(17, StsColors.gold);
        rightOuter.AddChild(_message);

        rightOuter.AddChild(new HSeparator());
        rightOuter.AddChild(MakeLabel(Text("历史选牌决策（点击其他候选生成反事实分叉）", "Recorded Card Choices (Click alternative to branch)"), 19, StsColors.gold));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightOuter.AddChild(scroll);
        _rewardsBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _rewardsBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_rewardsBox);

        RefreshList(null);
    }

    private void RefreshList(string? selectId)
    {
        _entries = SpireLabSnapshotStore.Scan(SpireLabSnapshotStore.DefaultDirectory);
        _snapshotList.Clear();
        int targetIndex = -1;
        for (int i = 0; i < _entries.Count; i++)
        {
            SpireLabRunSnapshot snap = _entries[i].Snapshot;
            string tag = string.IsNullOrEmpty(snap.BranchLabel) ? "" : $"[{Text("分叉", "Branch")}:{snap.BranchLabel}] ";
            string charEntry = SpireLabLoadoutPreset.ParseId(snap.Preset.CharacterId, "CHARACTER").Entry;
            string encEntry = SpireLabLoadoutPreset.ParseId(snap.Preset.EncounterId, "ENCOUNTER").Entry;
            _snapshotList.AddItem($"{tag}A{snap.ActIndex + 1}-F{snap.Floor} · {charEntry} vs {encEntry} · {Text("选牌", "Picks")}:{snap.RewardHistory.Count}");
            if (selectId != null && snap.SnapshotId == selectId)
            {
                targetIndex = i;
            }
        }

        if (_entries.Count == 0)
        {
            _selected = null;
            RenderSelected();
            return;
        }

        int index = targetIndex >= 0 ? targetIndex : 0;
        _snapshotList.Select(index);
        SelectSnapshot(index);
    }

    private void SelectSnapshot(int index)
    {
        if (index < 0 || index >= _entries.Count)
        {
            _selected = null;
        }
        else
        {
            _selected = _entries[index].Snapshot;
        }
        RenderSelected();
    }

    private void RenderSelected()
    {
        foreach (Node child in _rewardsBox.GetChildren().ToList())
        {
            _rewardsBox.RemoveChild(child);
            child.QueueFree();
        }

        bool has = _selected != null;
        _loadBtn.Disabled = !has;
        _launchBtn.Disabled = !has;

        if (_selected == null)
        {
            _detailLabel.Text = Text(
                "暂无已录制快照。请在正常爬塔时开启右上角「录制本局快照」，或在实验室勾选「正常爬塔默认录制快照」。",
                "No snapshots yet. Enable per-run recording in a normal run or enable default recording in Spire Lab.");
            return;
        }

        SpireLabRunSnapshot snap = _selected;
        string branchInfo = string.IsNullOrEmpty(snap.ParentSnapshotId)
            ? Text("原始战前快照", "Original pre-combat snapshot")
            : Text($"反事实分叉（源快照: {snap.ParentSnapshotId} · {snap.BranchLabel}）", $"Counterfactual branch (parent: {snap.ParentSnapshotId} · {snap.BranchLabel})");
        string rngInfo = snap.RunRngCounters != null && snap.PlayerRngCounters != null
            ? Text("已含战前 RNG 计数器", "Pre-combat RNG counters saved")
            : Text("无 RNG 计数器", "No RNG counters");

        _detailLabel.Text = Text(
            $"ID: {snap.SnapshotId}\n类型: {branchInfo}\n幕/层: Act {snap.ActIndex + 1} · F{snap.Floor} ({snap.RoomType})  |  种子: {snap.Preset.Seed ?? "随机"}\nHP: {snap.Preset.CurrentHp}/{snap.Preset.MaxHp}  金币: {snap.Preset.Gold}  牌组: {snap.Preset.Deck.Count} 张  遗物: {snap.Preset.Relics.Count} 个  |  {rngInfo}",
            $"ID: {snap.SnapshotId}\nType: {branchInfo}\nAct/Floor: Act {snap.ActIndex + 1} · F{snap.Floor} ({snap.RoomType})  |  Seed: {snap.Preset.Seed ?? "Random"}\nHP: {snap.Preset.CurrentHp}/{snap.Preset.MaxHp}  Gold: {snap.Preset.Gold}  Deck: {snap.Preset.Deck.Count}  Relics: {snap.Preset.Relics.Count}  |  {rngInfo}");

        if (snap.RewardHistory.Count == 0)
        {
            Label empty = WrappingLabel(17, MutedText);
            empty.Text = Text("此快照之前尚未记录到三选一选牌决策。", "No card reward choices were recorded before this snapshot.");
            _rewardsBox.AddChild(empty);
            return;
        }

        foreach (SpireLabRewardNode reward in snap.RewardHistory)
        {
            var cardPanel = new PanelContainer();
            cardPanel.AddThemeStyleboxOverride("panel", Panel(new Color("10131A"), RowBorderColor, 8, 10));
            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 6);
            cardPanel.AddChild(vbox);

            string pickedText = reward.PickedIndex >= 0 && reward.PickedIndex < reward.Options.Count
                ? FormatCard(reward.Options[reward.PickedIndex])
                : Text("跳过", "Skipped");

            int conflictCount = string.IsNullOrEmpty(reward.PickedInstanceUid)
                ? 0
                : snap.CardLineage.Count(e => e.InstanceUid == reward.PickedInstanceUid);
            string conflictTag = conflictCount > 0
                ? Text($"  [已有 {conflictCount} 条后续改牌记录]", $"  [{conflictCount} downstream lineage events]")
                : "";

            vbox.AddChild(MakeLabel(
                Text($"第 {reward.Floor} 层 ({reward.RewardNodeId}) · 原选: {pickedText}{conflictTag}",
                     $"Floor {reward.Floor} ({reward.RewardNodeId}) · Picked: {pickedText}{conflictTag}"),
                18,
                conflictCount > 0 ? new Color("F08A6C") : StsColors.gold));

            var btnRow = new HBoxContainer();
            btnRow.AddThemeConstantOverride("separation", 6);
            vbox.AddChild(btnRow);

            for (int i = 0; i < reward.Options.Count; i++)
            {
                int optIdx = i;
                string optTitle = FormatCard(reward.Options[optIdx]);
                bool isCurrent = optIdx == reward.PickedIndex;
                Button btn = Chip(
                    isCurrent ? $"✓ {optTitle}" : Text($"改选 {optTitle}", $"Pick {optTitle}"),
                    () => CreateBranch(reward.RewardNodeId, optIdx),
                    compact: true);
                btn.Disabled = isCurrent;
                btnRow.AddChild(btn);
            }

            if (reward.PickedIndex >= 0)
            {
                btnRow.AddChild(Chip(Text("改为跳过", "Change to Skip"), () => CreateBranch(reward.RewardNodeId, -1), compact: true));
            }
            _rewardsBox.AddChild(cardPanel);
        }
    }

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
            RefreshList(result.BranchSnapshot.SnapshotId);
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
        try
        {
            _message.Text = Text("正在按快照 RNG 启动战斗…", "Launching snapshot combat…");
            await SpireLabLauncher.LaunchSnapshot(snap);
            if (GodotObject.IsInstanceValid(_root))
            {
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
            }
        }
    }

    private void Close()
    {
        _root.QueueFreeSafely();
        _onClosed();
    }

    private static string FormatCard(SpireLabRewardOption option)
    {
        ModelId id = SpireLabLoadoutPreset.ParseId(option.CardId, "CARD");
        CardModel? model = ModelDb.GetByIdOrNull<CardModel>(id);
        string title = model != null && !string.IsNullOrWhiteSpace(model.Title) ? model.Title : id.Entry;
        return option.UpgradeLevel > 0 ? $"{title}+{option.UpgradeLevel}" : title;
    }
}
