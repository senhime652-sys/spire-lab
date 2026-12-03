using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

internal sealed class SpireLabLoadoutEditor
{
    private enum CatalogTab
    {
        Cards,
        Relics,
        Potions
    }

    private sealed record CatalogItem(ModelId Id, string Title, string SearchText, string DisplayText);

    private readonly CharacterModel _character;
    private readonly SpireLabLoadoutPreset _basePreset;
    private readonly Action<SpireLabLoadoutPreset> _onCommit;
    private readonly Action _onClosed;
    private readonly List<SerializableCard> _deck;
    private readonly List<SerializableRelic> _relics;
    private readonly List<SerializablePotion> _potions;
    private int _gold;
    private CatalogTab _tab = CatalogTab.Cards;
    private bool _characterOnly = true;

    private ColorRect _root = null!;
    private LineEdit _search = null!;
    private ItemList _catalogList = null!;
    private VBoxContainer _currentList = null!;
    private Label _countsLabel = null!;
    private Label _feedback = null!;
    private SpinBox _goldSpin = null!;
    private Button _cardsTabBtn = null!;
    private Button _relicsTabBtn = null!;
    private Button _potionsTabBtn = null!;
    private Button _scopeBtn = null!;

    private List<CatalogItem> _visibleCatalog = [];

    private SpireLabLoadoutEditor(
        CharacterModel character,
        SpireLabLoadoutPreset preset,
        Action<SpireLabLoadoutPreset> onCommit,
        Action onClosed)
    {
        _character = character;
        _basePreset = preset;
        _onCommit = onCommit;
        _onClosed = onClosed;
        _gold = preset.Gold;
        _deck = preset.Deck.Select(CloneCard).ToList();
        _relics = preset.Relics.Select(CloneRelic).ToList();
        _potions = preset.Potions.Select(ClonePotion).ToList();
    }

    internal static Control Open(
        Control host,
        CharacterModel character,
        SpireLabLoadoutPreset preset,
        Action<SpireLabLoadoutPreset> onCommit,
        Action onClosed)
    {
        var editor = new SpireLabLoadoutEditor(character, preset, onCommit, onClosed);
        editor.Build(host);
        return editor._root;
    }

    private void Build(Control host)
    {
        _root = new ColorRect
        {
            Name = "SpireLabLoadoutEditor",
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

        string charTitle = ModelTitle(_character.Title, _character.Id);
        MegaLabel title = Heading(Text($"自选构筑编辑 · {charTitle}", $"Loadout Editor · {charTitle}"), 34);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);

        header.AddChild(MakeLabel(Text("金币", "Gold"), 20, StsColors.gold));
        _goldSpin = new SpinBox { MinValue = 0, MaxValue = 99999, Value = _gold, Step = 1, CustomMinimumSize = new Vector2(110, 40) };
        StyleField(_goldSpin.GetLineEdit());
        _goldSpin.ValueChanged += value => _gold = (int)value;
        header.AddChild(_goldSpin);

        header.AddChild(Chip(Text("恢复初始", "Reset Starter"), ResetToStarter, compact: true));
        header.AddChild(Chip(Text("取消", "Cancel"), CloseWithoutSave, compact: true));
        header.AddChild(Chip(Text("完成并应用", "Apply & Close"), CommitAndClose, primary: true, compact: true));

        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 20);
        page.AddChild(columns);

        // Left: Catalog
        VBoxContainer left = AddColumn(columns, 1.05f);
        var tabRow = new HBoxContainer();
        tabRow.AddThemeConstantOverride("separation", 8);
        left.AddChild(tabRow);
        _cardsTabBtn = Chip(Text("卡牌", "Cards"), () => SwitchTab(CatalogTab.Cards), compact: true);
        _relicsTabBtn = Chip(Text("遗物", "Relics"), () => SwitchTab(CatalogTab.Relics), compact: true);
        _potionsTabBtn = Chip(Text("药水", "Potions"), () => SwitchTab(CatalogTab.Potions), compact: true);
        _scopeBtn = Chip("", ToggleScope, compact: true);
        tabRow.AddChild(_cardsTabBtn);
        tabRow.AddChild(_relicsTabBtn);
        tabRow.AddChild(_potionsTabBtn);
        tabRow.AddChild(_scopeBtn);

        _search = Field(Text("搜索名称、稀有度或 ID（点击条目即添加）", "Search name, rarity, or ID (click item to add)"));
        _search.TextChanged += _ => RefreshCatalog();
        left.AddChild(_search);

        _catalogList = new ItemList
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 320),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _catalogList.AddThemeStyleboxOverride("panel", Panel(new Color("10131A"), RowBorderColor, 8, 8));
        _catalogList.AddThemeColorOverride("font_color", StsColors.cream);
        _catalogList.AddThemeFontSizeOverride("font_size", 19);
        if (GameFont is { } font)
        {
            _catalogList.AddThemeFontOverride("font", font);
        }
        _catalogList.ItemSelected += index => AddCatalogItem((int)index);
        left.AddChild(_catalogList);

        _feedback = WrappingLabel(17, StsColors.gold);
        left.AddChild(_feedback);

        // Right: Current Loadout
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1f };
        rightPanel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 12, 16));
        columns.AddChild(rightPanel);
        var rightOuter = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rightOuter.AddThemeConstantOverride("separation", 8);
        rightPanel.AddChild(rightOuter);

        _countsLabel = MakeLabel("", 20, StsColors.gold);
        rightOuter.AddChild(_countsLabel);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightOuter.AddChild(scroll);
        _currentList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _currentList.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_currentList);

        UpdateTabButtons();
        RefreshCatalog();
        RefreshCurrentList();
    }

    private static VBoxContainer AddColumn(HBoxContainer columns, float ratio)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = ratio };
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 12, 16));
        columns.AddChild(panel);
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 8);
        panel.AddChild(content);
        return content;
    }

    private void SwitchTab(CatalogTab tab)
    {
        _tab = tab;
        _search.Text = "";
        UpdateTabButtons();
        RefreshCatalog();
    }

    private void ToggleScope()
    {
        _characterOnly = !_characterOnly;
        UpdateTabButtons();
        RefreshCatalog();
    }

    private void UpdateTabButtons()
    {
        _cardsTabBtn.Text = _tab == CatalogTab.Cards ? Text("● 卡牌", "● Cards") : Text("卡牌", "Cards");
        _relicsTabBtn.Text = _tab == CatalogTab.Relics ? Text("● 遗物", "● Relics") : Text("遗物", "Relics");
        _potionsTabBtn.Text = _tab == CatalogTab.Potions ? Text("● 药水", "● Potions") : Text("药水", "Potions");
        _scopeBtn.Text = _characterOnly ? Text("范围: 角色专属", "Scope: Character") : Text("范围: 全部", "Scope: All");
    }

    private void RefreshCatalog()
    {
        string query = _search.Text.Trim();
        IEnumerable<CatalogItem> source = _tab switch
        {
            CatalogTab.Cards => BuildCardCatalog(),
            CatalogTab.Relics => BuildRelicCatalog(),
            _ => BuildPotionCatalog()
        };

        _visibleCatalog = source
            .Where(item => NSpireLabScreen.MatchesEncounter(query, item.SearchText, item.Id.ToString()))
            .ToList();

        _catalogList.Clear();
        foreach (CatalogItem item in _visibleCatalog)
        {
            _catalogList.AddItem("+  " + item.DisplayText);
        }
    }

    private IEnumerable<CatalogItem> BuildCardCatalog()
    {
        IEnumerable<CardModel> pool = _characterOnly
            ? _character.CardPool.AllCards.Concat(_character.StartingDeck)
            : ModelDb.AllCards;
        return pool
            .DistinctBy(card => card.Id)
            .OrderBy(card => RarityRank(card.Rarity))
            .ThenBy(card => card.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(card =>
            {
                string title = string.IsNullOrWhiteSpace(card.Title) ? card.Id.Entry : card.Title;
                string rarity = RarityLabel(card.Rarity);
                string type = CardTypeLabel(card.Type);
                return new CatalogItem(
                    card.Id,
                    title,
                    $"{title} {rarity} {type} {card.Rarity} {card.Type}",
                    $"[{rarity}/{type}] {title}  ·  {card.Id.Entry}");
            });
    }

    private IEnumerable<CatalogItem> BuildRelicCatalog()
    {
        IEnumerable<RelicModel> pool = _characterOnly
            ? _character.RelicPool.AllRelics.Concat(_character.StartingRelics)
            : ModelDb.AllRelics;
        return pool
            .DistinctBy(relic => relic.Id)
            .OrderBy(relic => ModelTitle(relic.Title, relic.Id), StringComparer.CurrentCultureIgnoreCase)
            .Select(relic =>
            {
                string title = ModelTitle(relic.Title, relic.Id);
                return new CatalogItem(relic.Id, title, title, $"{title}  ·  {relic.Id.Entry}");
            });
    }

    private IEnumerable<CatalogItem> BuildPotionCatalog()
    {
        IEnumerable<PotionModel> pool = _characterOnly
            ? _character.PotionPool.AllPotions
            : ModelDb.AllPotions;
        return pool
            .DistinctBy(potion => potion.Id)
            .OrderBy(potion => ModelTitle(potion.Title, potion.Id), StringComparer.CurrentCultureIgnoreCase)
            .Select(potion =>
            {
                string title = ModelTitle(potion.Title, potion.Id);
                return new CatalogItem(potion.Id, title, title, $"{title}  ·  {potion.Id.Entry}");
            });
    }

    private void AddCatalogItem(int index)
    {
        if (index < 0 || index >= _visibleCatalog.Count)
        {
            return;
        }
        CatalogItem item = _visibleCatalog[index];
        switch (_tab)
        {
            case CatalogTab.Cards:
                _deck.Add(new SerializableCard { Id = item.Id, CurrentUpgradeLevel = 0 });
                _feedback.Text = Text($"已添加卡牌: {item.Title}", $"Added card: {item.Title}");
                break;
            case CatalogTab.Relics:
                if (_relics.Any(r => r.Id == item.Id))
                {
                    _feedback.Text = Text($"已拥有遗物: {item.Title}", $"Relic already owned: {item.Title}");
                    return;
                }
                _relics.Add(new SerializableRelic { Id = item.Id });
                _feedback.Text = Text($"已添加遗物: {item.Title}", $"Added relic: {item.Title}");
                break;
            case CatalogTab.Potions:
                int freeSlot = FindFreePotionSlot();
                if (freeSlot < 0)
                {
                    _feedback.Text = Text($"药水槽位已满（上限 {_basePreset.MaxPotionSlots}）。", $"Potion slots full (max {_basePreset.MaxPotionSlots}).");
                    return;
                }
                _potions.Add(new SerializablePotion { Id = item.Id, SlotIndex = freeSlot });
                _feedback.Text = Text($"已添加药水: {item.Title}", $"Added potion: {item.Title}");
                break;
        }
        RefreshCurrentList();
    }

    private int FindFreePotionSlot()
    {
        for (int slot = 0; slot < _basePreset.MaxPotionSlots; slot++)
        {
            if (_potions.All(p => p.SlotIndex != slot))
            {
                return slot;
            }
        }
        return -1;
    }

    private void RefreshCurrentList()
    {
        _countsLabel.Text = Text(
            $"牌组 {_deck.Count} 张  ·  遗物 {_relics.Count} 个  ·  药水 {_potions.Count}/{_basePreset.MaxPotionSlots} 瓶",
            $"Deck {_deck.Count}  ·  Relics {_relics.Count}  ·  Potions {_potions.Count}/{_basePreset.MaxPotionSlots}");

        foreach (Node child in _currentList.GetChildren().ToList())
        {
            _currentList.RemoveChild(child);
            child.QueueFree();
        }

        _currentList.AddChild(MakeLabel(Text("— 牌组 —", "— Deck —"), 18, StsColors.gold));
        for (int i = 0; i < _deck.Count; i++)
        {
            int idx = i;
            SerializableCard card = _deck[idx];
            CardModel? model = card.Id != null ? ModelDb.GetByIdOrNull<CardModel>(card.Id) : null;
            string name = model != null && !string.IsNullOrWhiteSpace(model.Title)
                ? model.Title
                : card.Id?.Entry ?? "?";
            string suffix = card.CurrentUpgradeLevel > 0 ? $" +{card.CurrentUpgradeLevel}" : "";
            int maxUpgrade = model?.MaxUpgradeLevel ?? 1;

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            Label lbl = MakeLabel($"{idx + 1}. {name}{suffix}", 18, card.CurrentUpgradeLevel > 0 ? new Color("7CE88B") : StsColors.cream);
            lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            lbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(lbl);

            if (card.CurrentUpgradeLevel < maxUpgrade)
            {
                row.AddChild(Chip("+", () =>
                {
                    _deck[idx].CurrentUpgradeLevel++;
                    RefreshCurrentList();
                }, compact: true));
            }
            if (card.CurrentUpgradeLevel > 0)
            {
                row.AddChild(Chip("−", () =>
                {
                    _deck[idx].CurrentUpgradeLevel--;
                    RefreshCurrentList();
                }, compact: true));
            }
            row.AddChild(Chip("+1", () =>
            {
                _deck.Insert(idx + 1, CloneCard(_deck[idx]));
                RefreshCurrentList();
            }, compact: true));
            row.AddChild(Chip("×", () =>
            {
                if (_deck.Count <= 1)
                {
                    _feedback.Text = Text("牌组至少需要保留 1 张牌。", "Deck must contain at least 1 card.");
                    return;
                }
                _deck.RemoveAt(idx);
                RefreshCurrentList();
            }, compact: true));
            _currentList.AddChild(row);
        }

        _currentList.AddChild(new HSeparator());
        _currentList.AddChild(MakeLabel(Text("— 遗物 —", "— Relics —"), 18, StsColors.gold));
        for (int i = 0; i < _relics.Count; i++)
        {
            int idx = i;
            SerializableRelic relic = _relics[idx];
            RelicModel? model = relic.Id != null ? ModelDb.GetByIdOrNull<RelicModel>(relic.Id) : null;
            string name = model != null ? ModelTitle(model.Title, model.Id) : relic.Id?.Entry ?? "?";

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            Label lbl = MakeLabel(name, 18, StsColors.cream);
            lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            lbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(lbl);
            row.AddChild(Chip("×", () =>
            {
                _relics.RemoveAt(idx);
                RefreshCurrentList();
            }, compact: true));
            _currentList.AddChild(row);
        }

        _currentList.AddChild(new HSeparator());
        _currentList.AddChild(MakeLabel(Text("— 药水 —", "— Potions —"), 18, StsColors.gold));
        for (int i = 0; i < _potions.Count; i++)
        {
            int idx = i;
            SerializablePotion potion = _potions[idx];
            PotionModel? model = potion.Id != null ? ModelDb.GetByIdOrNull<PotionModel>(potion.Id) : null;
            string name = model != null ? ModelTitle(model.Title, model.Id) : potion.Id?.Entry ?? "?";

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            Label lbl = MakeLabel($"#{potion.SlotIndex + 1}  {name}", 18, StsColors.cream);
            lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            lbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(lbl);
            row.AddChild(Chip("×", () =>
            {
                _potions.RemoveAt(idx);
                RefreshCurrentList();
            }, compact: true));
            _currentList.AddChild(row);
        }
    }

    private void ResetToStarter()
    {
        SpireLabLoadoutPreset starter = SpireLabLoadoutPreset.CreateStarter(_character);
        _deck.Clear();
        _deck.AddRange(starter.Deck.Select(CloneCard));
        _relics.Clear();
        _relics.AddRange(starter.Relics.Select(CloneRelic));
        _potions.Clear();
        _gold = starter.Gold;
        _goldSpin.Value = _gold;
        _feedback.Text = Text("已恢复当前角色初始牌组与遗物。", "Reset to character starter deck and relics.");
        RefreshCurrentList();
    }

    private void CommitAndClose()
    {
        if (_deck.Count == 0)
        {
            _feedback.Text = Text("牌组不能为空，请至少添加 1 张牌。", "Deck cannot be empty. Add at least 1 card.");
            return;
        }
        SpireLabLoadoutPreset updated = _basePreset with
        {
            Gold = _gold,
            Deck = _deck.Select(CloneCard).ToList(),
            Relics = _relics.Select(CloneRelic).ToList(),
            Potions = _potions.Select(ClonePotion).ToList()
        };
        _root.QueueFreeSafely();
        _onCommit(updated);
        _onClosed();
    }

    private void CloseWithoutSave()
    {
        _root.QueueFreeSafely();
        _onClosed();
    }

    private static SerializableCard CloneCard(SerializableCard card) => new()
    {
        Id = card.Id,
        CurrentUpgradeLevel = card.CurrentUpgradeLevel,
        Enchantment = card.Enchantment == null ? null : new SerializableEnchantment
        {
            Id = card.Enchantment.Id,
            Amount = card.Enchantment.Amount
        },
        Props = card.Props,
        FloorAddedToDeck = card.FloorAddedToDeck
    };

    private static SerializableRelic CloneRelic(SerializableRelic relic) => new()
    {
        Id = relic.Id,
        Props = relic.Props,
        FloorAddedToDeck = relic.FloorAddedToDeck
    };

    private static SerializablePotion ClonePotion(SerializablePotion potion) => new()
    {
        Id = potion.Id,
        SlotIndex = potion.SlotIndex
    };

    private static int RarityRank(CardRarity rarity) => rarity switch
    {
        CardRarity.Basic => 0,
        CardRarity.Common => 1,
        CardRarity.Uncommon => 2,
        CardRarity.Rare => 3,
        CardRarity.Ancient => 4,
        _ => 5
    };

    private static string RarityLabel(CardRarity rarity) => rarity switch
    {
        CardRarity.Basic => Text("基础", "Basic"),
        CardRarity.Common => Text("普通", "Common"),
        CardRarity.Uncommon => Text("罕见", "Uncommon"),
        CardRarity.Rare => Text("稀有", "Rare"),
        CardRarity.Ancient => Text("远古", "Ancient"),
        _ => rarity.ToString()
    };

    private static string CardTypeLabel(CardType type) => type switch
    {
        CardType.Attack => Text("攻击", "Attack"),
        CardType.Skill => Text("技能", "Skill"),
        CardType.Power => Text("能力", "Power"),
        CardType.Status => Text("状态", "Status"),
        CardType.Curse => Text("诅咒", "Curse"),
        _ => type.ToString()
    };
}
