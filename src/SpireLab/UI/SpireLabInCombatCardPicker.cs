using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

internal sealed class SpireLabInCombatCardPicker
{
    private const string PickerName = "SpireLabInCombatCardPicker";

    private readonly Player _player;
    private readonly IReadOnlyList<LabCardPoolFilterOption> _poolOptions;
    private int _selectedPoolIndex;
    private PileType _targetPile = PileType.Hand;
    private bool _upgraded;
    private bool _busy;

    private ColorRect _root = null!;
    private OptionButton _poolChoice = null!;
    private OptionButton _pileChoice = null!;
    private Button _upgradeBtn = null!;
    private LineEdit _search = null!;
    private ItemList _list = null!;
    private Label _feedback = null!;
    private List<LabCardCatalogEntry> _visibleEntries = [];

    private SpireLabInCombatCardPicker(Player player)
    {
        _player = player;
        _poolOptions = SpireLabCardCatalog.BuildFilterOptions(player.Character);
        _selectedPoolIndex = 0;
    }

    internal static void Open(Control host, Player player)
    {
        if (host.GetNodeOrNull(PickerName) is Control existing)
        {
            existing.QueueFreeSafely();
            return;
        }
        var picker = new SpireLabInCombatCardPicker(player);
        picker.Build(host);
    }

    private void Build(Control host)
    {
        _root = new ColorRect
        {
            Name = PickerName,
            Color = new Color(0.01f, 0.015f, 0.025f, 0.78f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        host.AddChildSafely(_root);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(center);

        var cardPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(820, 620)
        };
        cardPanel.AddThemeStyleboxOverride("panel", Panel(new Color("141922F5"), RowBorderColor, 12, 18));
        center.AddChild(cardPanel);

        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 10);
        cardPanel.AddChild(page);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        page.AddChild(header);

        MegaLabel title = Heading(Text("战中加入任意卡牌", "Add Any Card to Combat"), 28);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(Chip(Text("关闭", "Close"), () => _root.QueueFreeSafely(), compact: true));

        var controls = new HBoxContainer();
        controls.AddThemeConstantOverride("separation", 8);
        page.AddChild(controls);

        _poolChoice = Choice();
        _poolChoice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _poolChoice.CustomMinimumSize = new Vector2(220, 38);
        foreach (LabCardPoolFilterOption option in _poolOptions)
        {
            _poolChoice.AddItem(Text(option.LabelZh, option.LabelEn));
        }
        _poolChoice.Select(_selectedPoolIndex);
        _poolChoice.ItemSelected += idx =>
        {
            _selectedPoolIndex = (int)idx;
            RefreshList();
        };
        controls.AddChild(_poolChoice);

        _pileChoice = Choice();
        _pileChoice.CustomMinimumSize = new Vector2(160, 38);
        _pileChoice.AddItem(Text("加入: 手牌", "To: Hand"), (int)PileType.Hand);
        _pileChoice.AddItem(Text("加入: 抽牌堆顶", "To: Draw Top"), (int)PileType.Draw);
        _pileChoice.AddItem(Text("加入: 弃牌堆", "To: Discard"), (int)PileType.Discard);
        _pileChoice.Select(0);
        _pileChoice.ItemSelected += idx =>
        {
            _targetPile = (PileType)_pileChoice.GetItemId((int)idx);
        };
        controls.AddChild(_pileChoice);

        _upgradeBtn = Chip("", ToggleUpgrade, compact: true);
        UpdateUpgradeButton();
        controls.AddChild(_upgradeBtn);

        _search = Field(Text("搜索卡牌名称、角色/无色/远古、稀有度或 ID（点击即加入）", "Search name, hero/colorless/ancient, rarity, or ID (click to add)"));
        _search.TextChanged += _ => RefreshList();
        page.AddChild(_search);

        _list = new ItemList
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 380),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _list.AddThemeStyleboxOverride("panel", Panel(new Color("0E1219"), RowBorderColor, 8, 8));
        _list.AddThemeColorOverride("font_color", StsColors.cream);
        _list.AddThemeFontSizeOverride("font_size", 19);
        if (GameFont is { } font)
        {
            _list.AddThemeFontOverride("font", font);
        }
        _list.ItemSelected += index => TaskHelper.RunSafely(AddSelectedCardAsync((int)index));
        page.AddChild(_list);

        _feedback = WrappingLabel(17, StsColors.gold);
        page.AddChild(_feedback);

        RefreshList();
    }

    private void ToggleUpgrade()
    {
        _upgraded = !_upgraded;
        UpdateUpgradeButton();
    }

    private void UpdateUpgradeButton()
    {
        _upgradeBtn.Text = _upgraded ? Text("● 升级 +1", "● Upgraded +1") : Text("未升级", "Base");
    }

    private void RefreshList()
    {
        string query = _search.Text.Trim();
        LabCardPoolFilterOption filter = _selectedPoolIndex >= 0 && _selectedPoolIndex < _poolOptions.Count
            ? _poolOptions[_selectedPoolIndex]
            : new LabCardPoolFilterOption(LabCardPoolFilterKind.All, "全部卡牌", "All Cards");

        _visibleEntries = SpireLabCardCatalog.BuildEntries(filter, _player.Character)
            .Where(entry => NSpireLabScreen.MatchesEncounter(query, entry.SearchText, entry.Id.ToString()))
            .ToList();

        _list.Clear();
        foreach (LabCardCatalogEntry entry in _visibleEntries)
        {
            _list.AddItem("+  " + entry.DisplayText);
        }
    }

    private async Task AddSelectedCardAsync(int index)
    {
        if (_busy || index < 0 || index >= _visibleEntries.Count)
        {
            return;
        }
        if (!SpireLabRunRegistry.IsCurrentRunLab() || !CombatManager.Instance.IsInProgress)
        {
            _feedback.Text = Text("当前不在实验室战斗中。", "No active SpireLab combat.");
            return;
        }

        _busy = true;
        try
        {
            LabCardCatalogEntry entry = _visibleEntries[index];
            int upgradeLevel = _upgraded ? 1 : 0;
            await SpireLabCombatCheats.AddCardInCombatAsync(_player, entry.Card, _targetPile, upgradeLevel);
            string pileLabel = _targetPile switch
            {
                PileType.Hand => Text("手牌", "Hand"),
                PileType.Draw => Text("抽牌堆顶", "Draw Pile (Top)"),
                PileType.Discard => Text("弃牌堆", "Discard Pile"),
                _ => _targetPile.ToString()
            };
            string suffix = upgradeLevel > 0 && entry.Card.MaxUpgradeLevel > 0 ? "+" : "";
            _feedback.Text = Text($"已加入{pileLabel}：{entry.Title}{suffix}", $"Added to {pileLabel}: {entry.Title}{suffix}");
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not add combat card: {error}");
            if (GodotObject.IsInstanceValid(_feedback))
            {
                _feedback.Text = error.Message;
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
