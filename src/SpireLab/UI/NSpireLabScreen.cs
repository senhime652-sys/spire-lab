/*
Adapted from STS2Dojo/STS2DojoCode/DojoScreen.cs (f13dd9b).

MIT License

Copyright (c) 2026 carlineng

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/

using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Adapters;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

public sealed partial class NSpireLabScreen : NSubmenu
{
    private static readonly int MaxAscension = AscensionManager.GetMaxAllowed(GameMode.Standard);
    private static NSpireLabScreen? _instance;
    private readonly List<(CharacterModel Model, ModelId Id, string Title)> _characters = [];
    private readonly List<(ModelId Id, string Title)> _encounters = [];
    private IReadOnlyList<SpireLabPresetEntry> _presets = [];
    private List<(ModelId Id, string Title)> _visibleEncounters = [];
    private SpireLabLoadoutPreset _preset = null!;
    private SpireLabLoadoutPreset? _previousPreset;
    private OptionButton _presetPicker = null!;
    private OptionButton _characterPicker = null!;
    private ItemList _encounterPicker = null!;
    private LineEdit _encounterSearch = null!;
    private LineEdit _seed = null!;
    private LineEdit _presetName = null!;
    private SpinBox _currentHp = null!;
    private SpinBox _maxHp = null!;
    private Label _ascension = null!;
    private Label _summary = null!;
    private Label _status = null!;
    private Label _message = null!;
    private NBackButton? _back;
    private Control? _activeOverlay;
    private bool _loading;
    private bool _launching;

    protected override Control InitialFocusedControl => _presetPicker;

    public static void Open(NGame game) => Open(game, null);

    internal static void Open(NGame game, SpireLabLoadoutPreset? previous)
    {
        if (game.MainMenu?.SubmenuStack is not { } stack || stack.Peek() is NSpireLabScreen)
        {
            return;
        }
        try
        {
            if (_instance == null || !IsInstanceValid(_instance) || _instance.GetParent() != stack)
            {
                var screen = new NSpireLabScreen { Name = "SpireLabScreen", Visible = false };
                try
                {
                    screen.BuildLayout(stack);
                    stack.AddChild(screen);
                    screen.VisibilityChanged += screen.UpdateBack;
                }
                catch
                {
                    screen.QueueFreeSafely();
                    throw;
                }
                _instance = screen;
            }
            if (previous != null)
            {
                _instance._preset = previous;
                _instance._previousPreset = previous;
            }
            stack.Push(_instance);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not open lab: {error}");
        }
    }

    // Build and wire the layout directly. No mod-owned Godot callback builds the UI.
    public override void _Ready() { }

    public override void OnSubmenuOpened()
    {
        RefreshPresets(ReferenceEquals(_previousPreset, _preset) ? LastSetupName() : null);
        LoadControls();
        SpireLabAdapterRegistry.EnsureInitialized();
        string state = ModEntry.IsolationInstalled ? Text("已启用", "active") : Text("不可用", "unavailable");
        bool chinese = LocManager.Instance.Language is "zhs" or "zht";
        _status.Text = Text(
            $"6 项核心隔离 {state}  ·  胜利结算 / 失败结算 / 进度保存 / 胜利进度 / 失败发现 / 爬塔历史\n",
            $"6 isolation hooks {state}  ·  Win / Loss / Progress Save / Win Progress / Loss Discovery / Run History\n")
            + SpireLabAdapterRegistry.BuildStatusSummary(chinese);
    }

    private void BuildLayout(Node submenuStack)
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var backdrop = new ColorRect { Color = new Color(0.03f, 0.035f, 0.045f, 0.88f), MouseFilter = MouseFilterEnum.Stop };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        _back = TryCloneBackButton(submenuStack);
        if (_back != null)
        {
            // Keep the native BackButton tucked cleanly at the bottom-left so the main panels have full height.
            if (_back.AnchorTop >= 0.5f && _back.OffsetTop < -105)
            {
                float height = _back.OffsetBottom - _back.OffsetTop;
                if (height is > 20 and < 140)
                {
                    _back.OffsetBottom = -14;
                    _back.OffsetTop = -14 - height;
                }
            }
            _back.Released += _ =>
            {
                if (!_launching && _stack.Peek() == this && SpireLabDeckViewer.HostedScreen == null)
                {
                    _stack.Pop();
                }
            };
        }

        int backClearance = _back != null && _back.AnchorTop >= 0.5f && _back.OffsetTop < 0
            ? Math.Clamp((int)MathF.Ceiling(-_back.OffsetTop) + 12, 96, 126)
            : 108;

        var margins = new MarginContainer();
        margins.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        SetMargins(margins, left: 44, right: 44, top: 40, bottom: backClearance);
        backdrop.AddChild(margins);

        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 10);
        margins.AddChild(page);
        page.AddChild(Heading(Text("尖塔实验室", "Spire Lab"), 34));

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 20);
        page.AddChild(columns);
        VBoxContainer settings = AddColumn(columns, 1.05f);
        VBoxContainer build = AddColumn(columns, 1f);
        BuildSettings(settings);
        BuildSummary(build);
        if (_back != null)
        {
            AddChild(_back);
        }
        else
        {
            Button fallbackBack = Chip(Text("← 返回主菜单", "← Back"), () =>
            {
                if (!_launching && _stack.Peek() == this && SpireLabDeckViewer.HostedScreen == null)
                {
                    _stack.Pop();
                }
            });
            fallbackBack.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
            fallbackBack.OffsetLeft = 48;
            fallbackBack.OffsetRight = 240;
            fallbackBack.OffsetTop = -120;
            fallbackBack.OffsetBottom = -64;
            AddChild(fallbackBack);
        }
    }

    private static NBackButton? TryCloneBackButton(Node submenuStack)
    {
        // Prefer cloning an already-instantiated main-menu BackButton to avoid synchronous scene loads
        // right after ReturnToMainMenu(), which can trigger Godot's WorkerThreadPool task crash.
        try
        {
            if (FindExistingBackButton(submenuStack) is { } existing)
            {
                var cloned = (NBackButton)existing.Duplicate(SpireLabNodeDuplication.WithoutSignals);
                SpireLabNodeDuplication.ReownRecursively(cloned);
                return cloned;
            }
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not clone existing main-menu BackButton: {error.Message}");
        }

        try
        {
            using var path = new NodePath("BackButton");
            NDeckViewScreen template = PreloadManager.Cache
                .GetScene(SceneHelper.GetScenePath("screens/deck_view_screen")).Instantiate<NDeckViewScreen>();
            try
            {
                var cloned = (NBackButton)template.GetNode<NBackButton>(path).Duplicate(SpireLabNodeDuplication.WithoutSignals);
                SpireLabNodeDuplication.ReownRecursively(cloned);
                return cloned;
            }
            finally
            {
                template.Free();
            }
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not clone deck_view_screen BackButton; using fallback button: {error.Message}");
            return null;
        }
    }

    private static NBackButton? FindExistingBackButton(Node root)
    {
        foreach (Node child in root.GetChildren())
        {
            if (child is NBackButton button)
            {
                return button;
            }
            if (FindExistingBackButton(child) is { } nested)
            {
                return nested;
            }
        }
        return null;
    }

    private void UpdateBack()
    {
        if (_back == null || !IsInstanceValid(_back))
        {
            return;
        }
        if (IsVisibleInTree() && !_launching && SpireLabDeckViewer.HostedScreen == null &&
            (_activeOverlay == null || !IsInstanceValid(_activeOverlay)))
        {
            _back.Enable();
        }
        else
        {
            _back?.Disable();
        }
    }

    private static VBoxContainer AddColumn(HBoxContainer columns, float ratio)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = ratio };
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("152127F0"), RowBorderColor, 10, 14));
        columns.AddChild(panel);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 7);
        panel.AddChild(content);
        return content;
    }

    private void BuildSettings(VBoxContainer box)
    {
        AddCaption(box, Text("角色", "Character"));
        _characterPicker = Choice();
        box.AddChild(_characterPicker);
        foreach (CharacterModel character in ModelDb.AllCharacters.DistinctBy(model => model.Id))
        {
            _characters.Add((character, character.Id, ModelTitle(character.Title, character.Id)));
            _characterPicker.AddItem(_characters[^1].Title);
        }
        _preset = _characters.Count > 0
            ? SpireLabLoadoutPreset.CreateStarter(_characters[0].Model)
            : SpireLabLoadoutPreset.Load("vanilla_basic");
        _characterPicker.ItemSelected += index =>
        {
            CharacterModel character = _characters[(int)index].Model;
            _preset = SpireLabLoadoutPreset.CreateStarter(
                character,
                encounterId: _preset.EncounterId,
                ascension: _preset.Ascension,
                seed: _preset.Seed);
            _message.Text = "";
            RefreshPresets(StarterPresetName());
            LoadControls();
        };

        AddCaption(box, Text("构筑预设", "Loadout Preset"));
        _presetPicker = Choice();
        box.AddChild(_presetPicker);
        _presetPicker.ItemSelected += index =>
        {
            _preset = _presets[(int)index].Preset;
            _message.Text = "";
            LoadControls();
        };

        AddCaption(box, Text("敌人遭遇", "Encounter"));
        _encounterSearch = Field(Text("搜索名称或 ID", "Search name or ID"));
        box.AddChild(_encounterSearch);
        _encounterPicker = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 140),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _encounterPicker.AddThemeStyleboxOverride("panel", Panel(new Color("10131A"), RowBorderColor, 8, 8));
        _encounterPicker.AddThemeColorOverride("font_color", StsColors.cream);
        _encounterPicker.AddThemeFontSizeOverride("font_size", 20);
        if (GameFont is { } font)
        {
            _encounterPicker.AddThemeFontOverride("font", font);
        }
        box.AddChild(_encounterPicker);
        _encounters.AddRange(ModelDb.AllEncounters
            .Where(model => model.RoomType is RoomType.Monster or RoomType.Elite or RoomType.Boss)
            .Select(model => (model.Id, ModelTitle(model.Title, model.Id)))
            .OrderBy(model => model.Id.Entry switch { "BOWLBUGS_WEAK" => 0, "BOWLBUGS_NORMAL" => 1, _ => 2 })
            .ThenBy(model => model.Item2, StringComparer.CurrentCultureIgnoreCase));
        _encounterSearch.TextChanged += _ => RefreshEncounters();
        _encounterPicker.ItemSelected += index =>
        {
            _preset = _preset with { EncounterId = _visibleEncounters[(int)index].Id.ToString() };
            RefreshSummary();
        };

        var ascensionRow = Row(box);
        AddCaption(ascensionRow, Text("进阶", "Ascension"));
        ascensionRow.AddChild(Chip("−", () => StepAscension(-1)));
        _ascension = MakeLabel("", 20, StsColors.gold);
        _ascension.CustomMinimumSize = new Vector2(60, 0);
        _ascension.HorizontalAlignment = HorizontalAlignment.Center;
        ascensionRow.AddChild(_ascension);
        ascensionRow.AddChild(Chip("+", () => StepAscension(1)));

        var seedRow = Row(box);
        AddCaption(seedRow, Text("种子", "Seed"));
        _seed = Field(Text("留空则随机", "Blank for random"));
        _seed.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _seed.TextChanged += value =>
        {
            if (!_loading)
            {
                _preset = _preset with { Seed = value.Trim() };
                RefreshSummary();
            }
        };
        seedRow.AddChild(_seed);
        seedRow.AddChild(Chip(Text("随机", "Randomize"), () =>
        {
            _seed.Text = SeedHelper.GetRandomSeed();
            _preset = _preset with { Seed = _seed.Text };
            RefreshSummary();
        }));

        var hpRow = Row(box);
        AddCaption(hpRow, Text("当前 HP", "Current HP"));
        _currentHp = HealthField(hpRow);
        AddCaption(hpRow, Text("最大 HP", "Max HP"));
        _maxHp = HealthField(hpRow);
        _currentHp.ValueChanged += _ => ChangeHealth();
        _maxHp.ValueChanged += _ => ChangeHealth();
    }

    private void BuildSummary(VBoxContainer box)
    {
        AddCaption(box, Text("构筑摘要", "Loadout Summary"));
        _summary = WrappingLabel(19, StsColors.cream);
        box.AddChild(_summary);
        box.AddChild(new HSeparator());
        _status = WrappingLabel(16, MutedText);
        box.AddChild(_status);
        box.AddChild(new HSeparator());
        var recordCheck = new CheckBox
        {
            Text = Text("新开正常爬塔默认开启快照录制（选人界面右上角可切换）", "Default-record normal runs (toggleable on Character Select)"),
            ButtonPressed = SpireLabSettings.Current.DefaultRecordNormalRuns
        };
        recordCheck.AddThemeFontSizeOverride("font_size", 16);
        recordCheck.AddThemeColorOverride("font_color", StsColors.cream);
        if (GameFont is { } font)
        {
            recordCheck.AddThemeFontOverride("font", font);
        }
        recordCheck.Toggled += pressed =>
        {
            SpireLabSettings.Save(SpireLabSettings.Current with { DefaultRecordNormalRuns = pressed });
            _message.Text = pressed
                ? Text("已开启：新开正常爬塔将默认记录战前快照与选牌决策。", "Enabled: new normal runs will default to recording snapshots.")
                : Text("已关闭：新开正常爬塔默认不录制快照。", "Disabled: normal runs will not record unless toggled on.");
        };
        box.AddChild(recordCheck);

        var toolsRow = Row(box);
        Button viewDeckBtn = Chip(Text("查看卡组", "View Deck"), ViewDeck, compact: true);
        viewDeckBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Button editLoadoutBtn = Chip(Text("自选卡牌与遗物", "Edit Loadout"), OpenLoadoutEditor, compact: true);
        editLoadoutBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        toolsRow.AddChild(viewDeckBtn);
        toolsRow.AddChild(editLoadoutBtn);

        var toolsRow2 = Row(box);
        Button draftBtn = Chip(Text("原版随机选秀", "Native Draft"), OpenDraftOverlay, compact: true);
        draftBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Button snapshotsBtn = Chip(Text("快照与决策分叉", "Snapshots & Branch"), OpenSnapshotBrowser, compact: true);
        snapshotsBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        toolsRow2.AddChild(draftBtn);
        toolsRow2.AddChild(snapshotsBtn);

        var saveRow = Row(box);
        _presetName = Field(Text("自定义预设名称", "Custom Preset Name"));
        _presetName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _presetName.MaxLength = 80;
        saveRow.AddChild(_presetName);
        saveRow.AddChild(Chip(Text("保存预设", "Save Preset"), SavePreset, compact: true));
        saveRow.AddChild(Chip(Text("导出数据", "Export Data"), ExportData, compact: true));
        box.AddChild(Chip(Text("开始战斗", "Start Combat"), () => TaskHelper.RunSafely(StartCombat()), primary: true));
        _message = WrappingLabel(16, StsColors.gold);
        box.AddChild(_message);
    }

    private static string StarterPresetName() => Text("默认初始构筑", "Starter Loadout");

    private static string LastSetupName() => Text("上次构筑", "Last Setup");

    private SpireLabLoadoutPreset BuildStarterFor(string characterId)
    {
        int index = _characters.FindIndex(entry => entry.Id.ToString() == characterId);
        if (index >= 0)
        {
            return SpireLabLoadoutPreset.CreateStarter(_characters[index].Model);
        }
        return _preset;
    }

    private CharacterModel? CurrentCharacterModel()
    {
        string characterId = FullCharacterId();
        int index = _characters.FindIndex(entry => entry.Id.ToString() == characterId);
        return index >= 0 ? _characters[index].Model : null;
    }

    private void OpenLoadoutEditor()
    {
        if (_launching || (_activeOverlay != null && IsInstanceValid(_activeOverlay)))
        {
            return;
        }
        if (CurrentCharacterModel() is not { } character)
        {
            _message.Text = Text("当前角色不可用。", "Selected character is unavailable.");
            return;
        }
        _back?.Disable();
        _activeOverlay = SpireLabLoadoutEditor.Open(
            this,
            character,
            _preset,
            updated =>
            {
                _preset = updated;
                _message.Text = Text(
                    $"已更新自选构筑：牌组 {updated.Deck.Count} 张，遗物 {updated.Relics.Count} 个，药水 {updated.Potions.Count} 瓶。",
                    $"Loadout updated: {updated.Deck.Count} cards, {updated.Relics.Count} relics, {updated.Potions.Count} potions.");
                LoadControls();
            },
            () =>
            {
                _activeOverlay = null;
                UpdateBack();
            });
    }

    private void OpenDraftOverlay()
    {
        if (_launching || (_activeOverlay != null && IsInstanceValid(_activeOverlay)))
        {
            return;
        }
        if (CurrentCharacterModel() is not { } character)
        {
            _message.Text = Text("当前角色不可用。", "Selected character is unavailable.");
            return;
        }
        _back?.Disable();
        _activeOverlay = SpireLabDraftOverlay.Open(
            this,
            character,
            _preset,
            (updated, pickedCount) =>
            {
                _preset = updated;
                _message.Text = Text(
                    $"选秀完成：共选入 {pickedCount} 张牌（当前牌组 {updated.Deck.Count} 张），可直接查看、编辑或开始战斗。",
                    $"Draft complete: picked {pickedCount} cards ({updated.Deck.Count} total). Ready to view, edit, or fight.");
                LoadControls();
            },
            () =>
            {
                _activeOverlay = null;
                UpdateBack();
            });
    }

    private void OpenSnapshotBrowser()
    {
        if (_launching || (_activeOverlay != null && IsInstanceValid(_activeOverlay)))
        {
            return;
        }
        _back?.Disable();
        _activeOverlay = SpireLabSnapshotBrowser.Open(
            this,
            (loadedPreset, snapshotId) =>
            {
                _preset = loadedPreset;
                _previousPreset = loadedPreset;
                RefreshPresets(LastSetupName());
                LoadControls();
                _message.Text = Text($"已载入快照 {snapshotId}。", $"Loaded snapshot {snapshotId}.");
            },
            () =>
            {
                _activeOverlay = null;
                UpdateBack();
            });
    }

    private void RefreshPresets(string? selected = null)
    {
        string characterId = FullCharacterId();
        string starterName = StarterPresetName();
        if (selected == null && _presetPicker.Selected >= 0 && _presetPicker.Selected < _presets.Count)
        {
            selected = _presets[_presetPicker.Selected].Name;
        }
        selected ??= starterName;

        var list = new List<SpireLabPresetEntry>
        {
            new(starterName, BuildStarterFor(characterId))
        };
        try
        {
            list.AddRange(SpireLabPresetCatalog.ScanForCharacter(SpireLabPresetCatalog.DefaultDirectory, characterId));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _message.Text = Text("无法读取预设目录。", "Could not read the preset directory.") + "\n" + error.Message;
            foreach (string builtInName in SpireLabPresetCatalog.BuiltIns)
            {
                SpireLabLoadoutPreset builtIn = SpireLabLoadoutPreset.Load(builtInName);
                if (SpireLabLoadoutPreset.NormalizeCharacterId(builtIn.CharacterId) == characterId)
                {
                    list.Add(new SpireLabPresetEntry(builtInName, builtIn));
                }
            }
        }
        if (_previousPreset != null &&
            SpireLabLoadoutPreset.NormalizeCharacterId(_previousPreset.CharacterId) == characterId)
        {
            list.Add(new SpireLabPresetEntry(LastSetupName(), _previousPreset));
        }

        bool chinese = LocManager.Instance.Language is "zhs" or "zht";
        _presets = list;
        _presetPicker.Clear();
        foreach (SpireLabPresetEntry entry in _presets)
        {
            _presetPicker.AddItem(SpireLabPresetCatalog.BuiltInDisplayLabel(entry.Name, chinese));
        }
        int selectedIndex = list.FindIndex(entry => entry.Name == selected);
        _presetPicker.Select(selectedIndex >= 0 ? selectedIndex : 0);
    }

    private void LoadControls()
    {
        _loading = true;
        _characterPicker.Select(_characters.FindIndex(entry => entry.Id.ToString() == FullCharacterId()));
        _encounterSearch.Text = "";
        _seed.Text = _preset.Seed ?? "";
        _maxHp.Value = _preset.MaxHp;
        _currentHp.MaxValue = _preset.MaxHp;
        _currentHp.Value = _preset.CurrentHp;
        _loading = false;
        RefreshEncounters();
        RefreshSummary();
    }

    private string FullCharacterId() => SpireLabLoadoutPreset.ParseId(_preset.CharacterId, "CHARACTER").ToString();

    private void RefreshEncounters()
    {
        string query = _encounterSearch.Text.Trim();
        _visibleEncounters = _encounters.Where(entry => MatchesEncounter(query, entry.Title, entry.Id.ToString())).ToList();
        _encounterPicker.Clear();
        ModelId selected = SpireLabLoadoutPreset.ParseId(_preset.EncounterId, "ENCOUNTER");
        foreach (var entry in _visibleEncounters)
        {
            int index = _encounterPicker.AddItem(entry.Title == entry.Id.Entry ? entry.Title : $"{entry.Title}  ·  {entry.Id.Entry}");
            if (entry.Id == selected)
            {
                _encounterPicker.Select(index);
                _encounterPicker.EnsureCurrentIsVisible();
            }
        }
    }

    internal static bool MatchesEncounter(string query, string title, string id) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(part =>
            title.Contains(part, StringComparison.CurrentCultureIgnoreCase) || id.Contains(part, StringComparison.OrdinalIgnoreCase));

    private void StepAscension(int amount)
    {
        _preset = _preset with { Ascension = (int)Math.Clamp((long)_preset.Ascension + amount, 0, MaxAscension) };
        RefreshSummary();
    }

    private void ChangeHealth()
    {
        if (_loading)
        {
            return;
        }
        _currentHp.MaxValue = _maxHp.Value;
        _preset = _preset with { CurrentHp = (int)_currentHp.Value, MaxHp = (int)_maxHp.Value };
        RefreshSummary();
    }

    private void RefreshSummary()
    {
        _ascension.Text = $"A{_preset.Ascension}";
        string character = _characters.Find(entry => entry.Id.ToString() == FullCharacterId()).Title ?? _preset.CharacterId;
        ModelId encounterId = SpireLabLoadoutPreset.ParseId(_preset.EncounterId, "ENCOUNTER");
        string encounter = _encounters.Find(entry => entry.Id == encounterId).Title ?? _preset.EncounterId;
        string seed = string.IsNullOrWhiteSpace(_preset.Seed) ? Text("随机", "Random") : _preset.Seed;
        string relics = FormatRelics(_preset.Relics.Select(relic => relic.Id));
        string potions = FormatPotions(_preset.Potions.Select(potion => potion.Id));
        _summary.Text = Text(
            $"角色  {character}    遭遇  {encounter}\nHP  {_preset.CurrentHp}/{_preset.MaxHp}    金币  {_preset.Gold}    进阶  A{_preset.Ascension}    种子  {seed}\n牌组  {_preset.Deck.Count} 张    药水  {potions}\n遗物  {relics}",
            $"Character  {character}    Encounter  {encounter}\nHP  {_preset.CurrentHp}/{_preset.MaxHp}    Gold  {_preset.Gold}    Asc  A{_preset.Ascension}    Seed  {seed}\nDeck  {_preset.Deck.Count} cards    Potions  {potions}\nRelics  {relics}");
    }

    private static string FormatRelics(IEnumerable<ModelId?> ids)
    {
        string list = string.Join("、", ids.Where(id => id != null).Select(id =>
            ModelDb.GetByIdOrNull<RelicModel>(id!) is { } model ? ModelTitle(model.Title, model.Id) : id!.Entry));
        return list.Length > 0 ? list : Text("无", "None");
    }

    private static string FormatPotions(IEnumerable<ModelId?> ids)
    {
        string list = string.Join("、", ids.Where(id => id != null).Select(id =>
            ModelDb.GetByIdOrNull<PotionModel>(id!) is { } model ? ModelTitle(model.Title, model.Id) : id!.Entry));
        return list.Length > 0 ? list : Text("无", "None");
    }

    private void ViewDeck()
    {
        if (_launching)
        {
            return;
        }
        _back?.Disable();
        if (!SpireLabDeckViewer.TryOpen(SpireLabLoadoutPreset.ParseId(_preset.CharacterId, "CHARACTER"),
            _preset.Deck, () => Callable.From(() =>
            {
                if (IsInstanceValid(this) && IsInsideTree())
                {
                    UpdateBack();
                }
            }).CallDeferred(), out string? error))
        {
            UpdateBack();
        }
        _message.Text = error ?? "";
    }

    private void ExportData()
    {
        if (_launching)
        {
            return;
        }
        try
        {
            SpireLabExportResult result = SpireLabExporter.ExportAll();
            _message.Text = Text(
                $"已导出数据（战报 {result.CombatCount} 场，快照 {result.SnapshotCount} 份，分叉 {result.BranchCount} 份）：\n{result.MarkdownPath}",
                $"Exported ({result.CombatCount} combats, {result.SnapshotCount} snapshots, {result.BranchCount} branches):\n{result.MarkdownPath}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _message.Text = Text("导出数据失败。", "Export failed.") + "\n" + error.Message;
        }
    }

    private void SavePreset()
    {
        if (_launching)
        {
            return;
        }
        try
        {
            string trimmed = _presetName.Text.Trim();
            if (trimmed.Equals(StarterPresetName(), StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals(LastSetupName(), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Preset name is reserved by Spire Lab.");
            }
            SpireLabPresetEntry entry = SpireLabPresetCatalog.SaveForCharacter(SpireLabPresetCatalog.DefaultDirectory, trimmed, _preset);
            RefreshPresets(entry.Name);
            _presetName.Text = "";
            _message.Text = Text($"已保存 {entry.Name}。", $"Saved {entry.Name}.");
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _message.Text = Text("保存失败。请使用有效且未占用的预设名称。", "Save failed. Use a valid, unused preset name.")
                + "\n" + error.Message;
        }
    }

    private async Task StartCombat()
    {
        if (_launching)
        {
            return;
        }
        _launching = true;
        UpdateBack();
        try
        {
            _message.Text = Text("正在进入战斗…", "Preparing combat…");
            await SpireLabLauncher.LaunchPreset(_preset);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not start combat: {error}");
            if (IsInstanceValid(this) && IsInsideTree())
            {
                _message.Text = Text("无法开始战斗。", "Could not start combat.") + "\n" + error.Message;
            }
        }
        finally
        {
            _launching = false;
            if (IsInstanceValid(this) && IsInsideTree())
            {
                UpdateBack();
            }
        }
    }

    private static HBoxContainer Row(VBoxContainer box)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        box.AddChild(row);
        return row;
    }

    private static SpinBox HealthField(HBoxContainer row)
    {
        var spin = new SpinBox { MinValue = 1, MaxValue = int.MaxValue, Value = 1, Step = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        StyleField(spin.GetLineEdit());
        row.AddChild(spin);
        return spin;
    }

    private static void AddCaption(Container parent, string text) => parent.AddChild(MakeLabel(text, 18, StsColors.gold));
}

internal static class SpireLabUi
{
    internal static readonly Color RowBorderColor = new("35505C");
    internal static readonly Color MutedText = new("9AA3AE");
    private static Font? _gameFont;
    private static int _fontFailedLookups;
    private const int MaxFontLookupFailures = 3;

    internal static string Text(string chinese, string english) => LocManager.Instance?.Language is "zhs" or "zht" ? chinese : english;

    /// <summary>
    /// Returns a cached value while it is still valid; otherwise drops it and reloads. Godot may free cached
    /// resources (e.g. AssetCache.UnloadMissedCacheAssets after a run ends), so a static reference must never be
    /// trusted blindly. Failed lookups are retried a bounded number of times to avoid spawning nodes every call.
    /// </summary>
    internal static T? ResolveCached<T>(ref T? cache, ref int failedLookups, int maxFailures, Func<T, bool> isValid, Func<T?> load)
        where T : class
    {
        static bool Safe(Func<T, bool> check, T value)
        {
            try
            {
                return check(value);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        if (cache != null)
        {
            if (Safe(isValid, cache))
            {
                return cache;
            }
            cache = null;
            failedLookups = 0;
        }
        if (failedLookups >= maxFailures)
        {
            return null;
        }
        T? loaded = null;
        try
        {
            loaded = load();
        }
        catch (ObjectDisposedException)
        {
        }
        if (loaded != null && Safe(isValid, loaded))
        {
            cache = loaded;
            failedLookups = 0;
            return cache;
        }
        failedLookups++;
        return null;
    }

    internal static Font? GameFont =>
        ResolveCached(ref _gameFont, ref _fontFailedLookups, MaxFontLookupFailures, GodotObject.IsInstanceValid, LoadGameFont);

    private static Font? LoadGameFont()
    {
        NGenericPopup? popup = null;
        try
        {
            popup = NGenericPopup.Create();
            return popup?.GetNodeOrNull<MegaLabel>("VerticalPopup/YesButton/%Label")?.GetThemeFont("font");
        }
        finally
        {
            popup?.Free();
        }
    }

    internal static string ModelTitle(LocString title, ModelId id) =>
        LocManager.Instance != null && title.Exists() ? title.GetFormattedText() : id.Entry;

    internal static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        ApplyFont(label);
        return label;
    }

    internal static MegaLabel Heading(string text, int size)
    {
        var label = new MegaLabel
        {
            MinFontSize = size,
            MaxFontSize = size,
            CustomMinimumSize = new Vector2(0, size + 10),
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeColorOverride("font_color", StsColors.gold);
        ApplyFont(label);
        label.SetTextAutoSize(text);
        return label;
    }

    internal static Label WrappingLabel(int size, Color color)
    {
        Label label = MakeLabel("", size, color);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    internal static Button Chip(string text, Action pressed, bool primary = false, bool compact = false)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, compact ? 32 : 40) };
        StyleChoice(button, primary, compact ? 17 : 20);
        button.Pressed += pressed;
        return button;
    }

    internal static OptionButton Choice()
    {
        var button = new OptionButton { CustomMinimumSize = new Vector2(0, 38), FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleChoice(button, false, 19);
        return button;
    }

    internal static LineEdit Field(string placeholder)
    {
        var field = new LineEdit { PlaceholderText = placeholder };
        StyleField(field);
        return field;
    }

    internal static void StyleField(LineEdit field)
    {
        field.CustomMinimumSize = new Vector2(0, 36);
        field.AddThemeStyleboxOverride("normal", Panel(new Color("0E171D"), RowBorderColor, 8, 7));
        field.AddThemeStyleboxOverride("focus", Panel(new Color("0E171D"), StsColors.gold, 8, 7));
        field.AddThemeColorOverride("font_color", StsColors.cream);
        field.AddThemeColorOverride("font_placeholder_color", MutedText);
        field.AddThemeFontSizeOverride("font_size", 18);
        ApplyFont(field);
    }

    private static void StyleChoice(Button button, bool primary, int size)
    {
        button.AddThemeStyleboxOverride("normal", Panel(new Color(primary ? "574526" : "1E333C"), primary ? StsColors.gold : RowBorderColor, 8, 8));
        button.AddThemeStyleboxOverride("hover", Panel(new Color(primary ? "71562D" : "294552"), StsColors.gold, 8, 8));
        button.AddThemeStyleboxOverride("pressed", Panel(new Color("3A3524"), StsColors.gold, 8, 8));
        button.AddThemeColorOverride("font_color", StsColors.cream);
        button.AddThemeColorOverride("font_hover_color", StsColors.gold);
        button.AddThemeFontSizeOverride("font_size", size);
        ApplyFont(button);
    }

    internal static StyleBoxFlat Panel(Color fill, Color border, int radius, int margin)
    {
        var style = new StyleBoxFlat { BgColor = fill, BorderColor = border };
        style.SetCornerRadiusAll(radius);
        style.SetBorderWidthAll(1);
        foreach (Side side in Enum.GetValues<Side>())
        {
            style.SetContentMargin(side, margin);
        }
        return style;
    }

    internal static void SetMargins(MarginContainer node, int horizontal, int vertical) =>
        SetMargins(node, horizontal, horizontal, vertical, vertical);

    internal static void SetMargins(MarginContainer node, int left, int right, int top, int bottom)
    {
        node.AddThemeConstantOverride("margin_left", left);
        node.AddThemeConstantOverride("margin_right", right);
        node.AddThemeConstantOverride("margin_top", top);
        node.AddThemeConstantOverride("margin_bottom", bottom);
    }

    private static void ApplyFont(Control control)
    {
        if (GameFont is { } font)
        {
            control.AddThemeFontOverride("font", font);
        }
    }
}
