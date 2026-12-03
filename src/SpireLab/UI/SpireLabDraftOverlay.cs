using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Rewards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

// Hosts the unmodified native STS2 NCardRewardSelectionScreen directly from Spire Lab
// so drafting feels identical to post-combat card rewards (no separate custom draft UI).
internal sealed class SpireLabDraftOverlay
{
    private static readonly AccessTools.FieldRef<NCardRewardSelectionScreen, IReadOnlyList<CardCreationResult>> OptionsField =
        AccessTools.FieldRefAccess<NCardRewardSelectionScreen, IReadOnlyList<CardCreationResult>>("_options");

    private static readonly AccessTools.FieldRef<NCardRewardSelectionScreen, IReadOnlyList<CardRewardAlternative>> ExtraOptionsField =
        AccessTools.FieldRefAccess<NCardRewardSelectionScreen, IReadOnlyList<CardRewardAlternative>>("_extraOptions");

    private static readonly AccessTools.FieldRef<NCardRewardSelectionScreen, NCommonBanner> BannerField =
        AccessTools.FieldRefAccess<NCardRewardSelectionScreen, NCommonBanner>("_banner");

    private readonly CharacterModel _character;
    private readonly SpireLabLoadoutPreset _basePreset;
    private readonly Action<SpireLabLoadoutPreset, int> _onComplete;
    private readonly Action _onClosed;

    private Control _root = null!;
    private NCardRewardSelectionScreen? _rewardScreen;
    private SpireLabDraftSession? _session;
    private Node? _raisedInspectionContainer;
    private int _inspectionOriginalIndex;
    private bool _closed;
    private bool _commitOnClose;

    private SpireLabDraftOverlay(
        CharacterModel character,
        SpireLabLoadoutPreset basePreset,
        Action<SpireLabLoadoutPreset, int> onComplete,
        Action onClosed)
    {
        _character = character;
        _basePreset = basePreset;
        _onComplete = onComplete;
        _onClosed = onClosed;
    }

    internal static Control Open(
        Control host,
        CharacterModel character,
        SpireLabLoadoutPreset basePreset,
        Action<SpireLabLoadoutPreset, int> onComplete,
        Action onClosed)
    {
        var overlay = new SpireLabDraftOverlay(character, basePreset, onComplete, onClosed);
        overlay.Start(host);
        return overlay._root;
    }

    private void Start(Control host)
    {
        _root = new Control
        {
            Name = "SpireLabNativeDraftHost",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        host.AddChild(_root);

        var dim = new ColorRect
        {
            Color = new Color(0.02f, 0.03f, 0.04f, 0.78f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(dim);

        var config = new SpireLabDraftConfig(
            ActIndex: 0,
            RegularRounds: 6,
            EliteRounds: 2,
            BossRounds: 1,
            CardsPerRound: 3,
            StartFromStarterDeck: true,
            Seed: _basePreset.Seed);

        try
        {
            _session = new SpireLabDraftSession(_character, _basePreset, config);
            SpireLabDraftRound? firstRound = _session.RollNextRound();
            if (firstRound == null)
            {
                Finish(commit: false);
                return;
            }

            IReadOnlyList<CardRewardAlternative> extraOptions =
            [
                new CardRewardAlternative("SKIP", PostAlternateCardRewardAction.EndSelectionAndCompleteReward)
            ];

            string scenePath = SceneHelper.GetScenePath("screens/card_selection/card_reward_selection_screen");
            _rewardScreen = PreloadManager.Cache
                .GetScene(scenePath)
                .Instantiate<NCardRewardSelectionScreen>(PackedScene.GenEditState.Disabled);
            OptionsField(_rewardScreen) = firstRound.Options;
            ExtraOptionsField(_rewardScreen) = extraOptions;
            _root.AddChild(_rewardScreen);

            AttachTopControls();
            RaiseInspectionContainer();
            _rewardScreen.AfterOverlayOpened();
            UpdateBanner(firstRound);

            TaskHelper.RunSafely(RunLoopAsync(firstRound, extraOptions));
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not open native card reward draft screen: {error}");
            Finish(commit: false);
        }
    }

    private void AttachTopControls()
    {
        var bar = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        bar.OffsetLeft = 24;
        bar.OffsetRight = -32;
        bar.OffsetTop = 28;
        bar.OffsetBottom = 72;
        bar.AddThemeConstantOverride("separation", 10);

        bar.AddChild(Chip(Text("提前完成并应用", "Finish & Apply"), () => Finish(commit: true), primary: true, compact: true));
        bar.AddChild(Chip(Text("取消选秀", "Cancel"), () => Finish(commit: false), compact: true));
        _root.AddChild(bar);
    }

    private async Task RunLoopAsync(SpireLabDraftRound currentRound, IReadOnlyList<CardRewardAlternative> extraOptions)
    {
        try
        {
            SpireLabDraftRound? round = currentRound;
            while (!_closed && round != null && _session != null && _rewardScreen != null && GodotObject.IsInstanceValid(_rewardScreen))
            {
                int? selected = await _rewardScreen.OptionSelected();
                if (_closed || _session == null)
                {
                    return;
                }

                if (selected.HasValue && selected.Value >= 0 && selected.Value < round.Options.Count)
                {
                    _session.Pick(round.Options[selected.Value].Card);
                }
                else
                {
                    _session.Skip();
                }

                if (_session.IsFinished)
                {
                    Finish(commit: true);
                    return;
                }

                round = _session.RollNextRound();
                if (round == null || _rewardScreen == null || !GodotObject.IsInstanceValid(_rewardScreen))
                {
                    Finish(commit: true);
                    return;
                }

                _rewardScreen.RefreshOptions(round.Options, extraOptions);
                UpdateBanner(round);
            }
        }
        catch (TaskCanceledException)
        {
            // Screen exited cleanly via Finish() / Cancel().
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Native draft loop failed: {error}");
            Finish(commit: _commitOnClose);
        }
    }

    private void UpdateBanner(SpireLabDraftRound round)
    {
        if (_rewardScreen == null || !GodotObject.IsInstanceValid(_rewardScreen) || _session == null)
        {
            return;
        }
        string oddsLabel = round.OddsType switch
        {
            CardRarityOddsType.EliteEncounter => Text("精英", "Elite"),
            CardRarityOddsType.BossEncounter => Text("Boss", "Boss"),
            _ => Text("普通", "Regular")
        };
        string text = Text(
            $"选择一张牌  ({round.RoundIndex + 1}/{round.TotalRounds} · {oddsLabel} · 已选 {_session.PickedCards.Count})",
            $"Choose a Card  ({round.RoundIndex + 1}/{round.TotalRounds} · {oddsLabel} · Picked {_session.PickedCards.Count})");
        BannerField(_rewardScreen)?.label?.SetTextAutoSize(text);
    }

    private void Finish(bool commit)
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _commitOnClose = commit;

        SpireLabLoadoutPreset? result = null;
        int pickedCount = 0;
        if (commit && _session != null)
        {
            result = _session.BuildUpdatedPreset(_basePreset);
            pickedCount = _session.PickedCards.Count;
        }

        _session?.Dispose();
        _session = null;
        NGame.Instance?.InspectCardScreen?.Close();
        RestoreInspectionContainer();

        if (GodotObject.IsInstanceValid(_root))
        {
            _root.QueueFreeSafely();
        }

        if (result != null)
        {
            _onComplete(result, pickedCount);
        }
        _onClosed();
    }

    private void RaiseInspectionContainer()
    {
        try
        {
            Node? container = NGame.Instance?.GetInspectCardScreen().GetParent();
            Node? ngame = container?.GetParent();
            if (container == null || ngame == null)
            {
                return;
            }
            _raisedInspectionContainer = container;
            _inspectionOriginalIndex = container.GetIndex();
            ngame.MoveChild(container, -1);
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not raise InspectionContainer for native draft: {error.Message}");
        }
    }

    private void RestoreInspectionContainer()
    {
        try
        {
            if (_raisedInspectionContainer != null && GodotObject.IsInstanceValid(_raisedInspectionContainer))
            {
                _raisedInspectionContainer.GetParent()?.MoveChild(_raisedInspectionContainer, _inspectionOriginalIndex);
            }
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not restore InspectionContainer: {error.Message}");
        }
        finally
        {
            _raisedInspectionContainer = null;
        }
    }
}
