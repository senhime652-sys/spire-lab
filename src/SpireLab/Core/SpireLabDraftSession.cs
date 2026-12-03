using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace SpireLab.Core;

internal sealed record SpireLabDraftConfig(
    int ActIndex = 0,
    int RegularRounds = 6,
    int EliteRounds = 2,
    int BossRounds = 1,
    int CardsPerRound = 3,
    bool StartFromStarterDeck = true,
    string? Seed = null);

internal sealed record SpireLabDraftRound(
    int RoundIndex,
    int TotalRounds,
    CardRarityOddsType OddsType,
    IReadOnlyList<CardCreationResult> Options);

internal sealed class SpireLabDraftSession : IDisposable
{
    private readonly CharacterModel _character;
    private readonly SpireLabDraftConfig _config;
    private readonly RunState _runState;
    private readonly Player _player;
    private readonly List<CardRarityOddsType> _schedule;
    private readonly List<SerializableCard> _picked = [];
    private int _roundIndex;
    private bool _disposed;

    internal string Seed { get; }
    internal int TotalRounds => _schedule.Count;
    internal int CompletedRounds => _roundIndex;
    internal bool IsFinished => _roundIndex >= _schedule.Count;
    internal IReadOnlyList<SerializableCard> PickedCards => _picked;

    internal SpireLabDraftSession(
        CharacterModel character,
        SpireLabLoadoutPreset basePreset,
        SpireLabDraftConfig config)
    {
        _character = character;
        _config = config;
        Seed = string.IsNullOrWhiteSpace(config.Seed)
            ? SeedHelper.GetRandomSeed()
            : SeedHelper.CanonicalizeSeed(config.Seed);

        _schedule = BuildSchedule(config);
        _player = Player.CreateForNewRun(character, UnlockState.all, netId: 1uL);
        List<ActModel> acts = ActModel.GetDefaultList().Select(act => act.ToMutable()).ToList();
        _runState = RunState.CreateForNewRun(
            [_player],
            acts,
            Array.Empty<ModifierModel>(),
            GameMode.Standard,
            isCustom: false,
            ascensionLevel: basePreset.Ascension,
            Seed);

        SpireLabRunRegistry.Mark(_runState);
        _runState.CurrentActIndex = Math.Clamp(config.ActIndex, 0, Math.Max(0, acts.Count - 1));

        // Mirror owned relics onto the isolated draft player so reward-modifying relics apply authentically.
        foreach (RelicModel relic in _player.Relics.ToList())
        {
            _player.RemoveRelicInternal(relic, silent: true);
        }
        foreach (SerializableRelic relic in basePreset.Relics)
        {
            if (relic.Id != null && ModelDb.GetByIdOrNull<RelicModel>(relic.Id) != null)
            {
                _player.AddRelicInternal(RelicModel.FromSerializable(relic), index: -1, silent: true);
            }
        }
    }

    internal static List<CardRarityOddsType> BuildSchedule(SpireLabDraftConfig config)
    {
        var list = new List<CardRarityOddsType>();
        for (int i = 0; i < Math.Max(0, config.RegularRounds); i++)
        {
            list.Add(CardRarityOddsType.RegularEncounter);
        }
        for (int i = 0; i < Math.Max(0, config.EliteRounds); i++)
        {
            list.Add(CardRarityOddsType.EliteEncounter);
        }
        for (int i = 0; i < Math.Max(0, config.BossRounds); i++)
        {
            list.Add(CardRarityOddsType.BossEncounter);
        }
        return list;
    }

    internal SpireLabDraftRound? RollNextRound()
    {
        if (IsFinished)
        {
            return null;
        }
        CardRarityOddsType odds = _schedule[_roundIndex];
        int count = Math.Clamp(_config.CardsPerRound, 1, 5);
        CardCreationOptions options = new CardCreationOptions(
                [_player.Character.CardPool],
                CardCreationSource.Encounter,
                odds)
            .WithFlags(CardCreationFlags.IsCardReward);

        List<CardCreationResult> cards = CardFactory.CreateForReward(_player, count, options).ToList();
        return new SpireLabDraftRound(_roundIndex, _schedule.Count, odds, cards);
    }

    internal void Pick(CardModel card)
    {
        if (IsFinished)
        {
            return;
        }
        _picked.Add(new SerializableCard
        {
            Id = card.Id,
            CurrentUpgradeLevel = card.CurrentUpgradeLevel
        });
        _roundIndex++;
    }

    internal void Skip()
    {
        if (!IsFinished)
        {
            _roundIndex++;
        }
    }

    internal SpireLabLoadoutPreset BuildUpdatedPreset(SpireLabLoadoutPreset basePreset)
    {
        List<SerializableCard> baseDeck = _config.StartFromStarterDeck
            ? SpireLabLoadoutPreset.CreateStarter(_character).Deck
            : basePreset.Deck.Select(card => new SerializableCard
            {
                Id = card.Id,
                CurrentUpgradeLevel = card.CurrentUpgradeLevel,
                Enchantment = card.Enchantment,
                Props = card.Props,
                FloorAddedToDeck = card.FloorAddedToDeck
            }).ToList();

        baseDeck.AddRange(_picked);
        return basePreset with
        {
            CharacterId = _character.Id.ToString(),
            Deck = baseDeck
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        SpireLabRunRegistry.Unmark(_runState);
    }
}
