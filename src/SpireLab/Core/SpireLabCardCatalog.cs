using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.Core;

internal enum LabCardPoolFilterKind
{
    CurrentCharacter,
    All,
    Colorless,
    Ancient,
    SpecialShared,
    SpecificCharacter
}

internal sealed record LabCardPoolFilterOption(
    LabCardPoolFilterKind Kind,
    string LabelZh,
    string LabelEn,
    CharacterModel? Character = null);

internal sealed record LabCardCatalogEntry(
    CardModel Card,
    ModelId Id,
    string Title,
    string SourceLabel,
    string SearchText,
    string DisplayText);

internal static class SpireLabCardCatalog
{
    internal static IReadOnlyList<LabCardPoolFilterOption> BuildFilterOptions(CharacterModel? currentCharacter)
    {
        var options = new List<LabCardPoolFilterOption>();
        if (currentCharacter != null)
        {
            string currentTitle = ModelTitle(currentCharacter.Title, currentCharacter.Id);
            options.Add(new LabCardPoolFilterOption(
                LabCardPoolFilterKind.CurrentCharacter,
                $"当前角色 ({currentTitle})",
                $"Current ({currentTitle})",
                currentCharacter));
        }

        options.Add(new LabCardPoolFilterOption(LabCardPoolFilterKind.All, "全部卡牌", "All Cards"));
        options.Add(new LabCardPoolFilterOption(LabCardPoolFilterKind.Colorless, "无色卡", "Colorless"));
        options.Add(new LabCardPoolFilterOption(LabCardPoolFilterKind.Ancient, "远古卡", "Ancient"));
        options.Add(new LabCardPoolFilterOption(LabCardPoolFilterKind.SpecialShared, "事件/诅咒/状态/衍生", "Event / Special"));

        foreach (CharacterModel character in ModelDb.AllCharacters
            .DistinctBy(c => c.Id)
            .OrderBy(c => ModelTitle(c.Title, c.Id), StringComparer.CurrentCultureIgnoreCase))
        {
            string title = ModelTitle(character.Title, character.Id);
            options.Add(new LabCardPoolFilterOption(
                LabCardPoolFilterKind.SpecificCharacter,
                $"角色: {title}",
                $"Hero: {title}",
                character));
        }

        return options;
    }

    internal static IReadOnlyList<CardModel> GetCardsForFilter(LabCardPoolFilterOption filter, CharacterModel? fallbackCharacter = null)
    {
        IEnumerable<CardModel> cards = filter.Kind switch
        {
            LabCardPoolFilterKind.CurrentCharacter => GetCharacterCards(filter.Character ?? fallbackCharacter),
            LabCardPoolFilterKind.SpecificCharacter => GetCharacterCards(filter.Character),
            LabCardPoolFilterKind.Colorless => ModelDb.CardPool<ColorlessCardPool>().AllCards,
            LabCardPoolFilterKind.Ancient => GetNonDeprecatedAllCards().Where(card => card.Rarity == CardRarity.Ancient),
            LabCardPoolFilterKind.SpecialShared => GetSpecialSharedCards(),
            _ => GetNonDeprecatedAllCards()
        };

        HashSet<ModelId> deprecatedIds = GetDeprecatedIds();
        return cards
            .DistinctBy(card => card.Id)
            .Where(card => !deprecatedIds.Contains(card.Id))
            .OrderBy(card => RarityRank(card.Rarity))
            .ThenBy(card => CardTitle(card), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    internal static IReadOnlyList<LabCardCatalogEntry> BuildEntries(LabCardPoolFilterOption filter, CharacterModel? fallbackCharacter = null)
    {
        Dictionary<ModelId, string> sourceLookup = BuildCardSourceLookup();
        return GetCardsForFilter(filter, fallbackCharacter)
            .Select(card =>
            {
                string title = CardTitle(card);
                string rarity = RarityLabel(card.Rarity);
                string type = CardTypeLabel(card.Type);
                string source = ResolveSourceLabel(card, sourceLookup);
                string search = $"{title} {source} {rarity} {type} {card.Rarity} {card.Type} {card.Id.Entry}";
                string display = $"[{source} · {rarity}/{type}] {title}  ·  {card.Id.Entry}";
                return new LabCardCatalogEntry(card, card.Id, title, source, search, display);
            })
            .ToList();
    }

    internal static IEnumerable<CardModel> GetNonDeprecatedAllCards()
    {
        HashSet<ModelId> deprecatedIds = GetDeprecatedIds();

        return ModelDb.AllCards
            .Concat(ModelDb.AllCharacters.SelectMany(c => c.StartingDeck))
            .DistinctBy(c => c.Id)
            .Where(c => !deprecatedIds.Contains(c.Id));
    }

    private static HashSet<ModelId> GetDeprecatedIds() =>
        ModelDb.CardPool<DeprecatedCardPool>().AllCards
            .Select(c => c.Id)
            .ToHashSet();

    private static string CardTitle(CardModel card)
    {
        if (LocManager.Instance == null)
        {
            return card.Id.Entry;
        }
        return string.IsNullOrWhiteSpace(card.Title) ? card.Id.Entry : card.Title;
    }

    private static IEnumerable<CardModel> GetCharacterCards(CharacterModel? character)
    {
        if (character == null)
        {
            return [];
        }
        return character.CardPool.AllCards.Concat(character.StartingDeck);
    }

    private static IEnumerable<CardModel> GetSpecialSharedCards() =>
        ModelDb.CardPool<EventCardPool>().AllCards
            .Concat(ModelDb.CardPool<CurseCardPool>().AllCards)
            .Concat(ModelDb.CardPool<StatusCardPool>().AllCards)
            .Concat(ModelDb.CardPool<TokenCardPool>().AllCards)
            .Concat(ModelDb.CardPool<QuestCardPool>().AllCards);

    private static Dictionary<ModelId, string> BuildCardSourceLookup()
    {
        var map = new Dictionary<ModelId, string>();
        foreach (CharacterModel character in ModelDb.AllCharacters.DistinctBy(c => c.Id))
        {
            string label = ModelTitle(character.Title, character.Id);
            foreach (CardModel card in character.CardPool.AllCards.Concat(character.StartingDeck))
            {
                map.TryAdd(card.Id, label);
            }
        }
        foreach (CardModel card in ModelDb.CardPool<ColorlessCardPool>().AllCards)
        {
            map.TryAdd(card.Id, Text("无色", "Colorless"));
        }
        foreach (CardModel card in ModelDb.CardPool<EventCardPool>().AllCards)
        {
            map.TryAdd(card.Id, card.Rarity == CardRarity.Ancient ? Text("远古", "Ancient") : Text("事件", "Event"));
        }
        foreach (CardModel card in ModelDb.CardPool<CurseCardPool>().AllCards)
        {
            map.TryAdd(card.Id, Text("诅咒", "Curse"));
        }
        foreach (CardModel card in ModelDb.CardPool<StatusCardPool>().AllCards)
        {
            map.TryAdd(card.Id, Text("状态", "Status"));
        }
        foreach (CardModel card in ModelDb.CardPool<TokenCardPool>().AllCards)
        {
            map.TryAdd(card.Id, Text("衍生", "Token"));
        }
        foreach (CardModel card in ModelDb.CardPool<QuestCardPool>().AllCards)
        {
            map.TryAdd(card.Id, Text("任务", "Quest"));
        }
        return map;
    }

    private static string ResolveSourceLabel(CardModel card, IReadOnlyDictionary<ModelId, string> sourceLookup)
    {
        if (card.Rarity == CardRarity.Ancient)
        {
            return Text("远古", "Ancient");
        }
        if (sourceLookup.TryGetValue(card.Id, out string? label))
        {
            return label;
        }
        return Text("其他", "Other");
    }

    internal static int RarityRank(CardRarity rarity) => rarity switch
    {
        CardRarity.Basic => 0,
        CardRarity.Common => 1,
        CardRarity.Uncommon => 2,
        CardRarity.Rare => 3,
        CardRarity.Ancient => 4,
        _ => 5
    };

    internal static string RarityLabel(CardRarity rarity) => rarity switch
    {
        CardRarity.Basic => Text("基础", "Basic"),
        CardRarity.Common => Text("普通", "Common"),
        CardRarity.Uncommon => Text("罕见", "Uncommon"),
        CardRarity.Rare => Text("稀有", "Rare"),
        CardRarity.Ancient => Text("远古", "Ancient"),
        CardRarity.Event => Text("事件", "Event"),
        CardRarity.Token => Text("衍生", "Token"),
        CardRarity.Curse => Text("诅咒", "Curse"),
        CardRarity.Status => Text("状态", "Status"),
        CardRarity.Quest => Text("任务", "Quest"),
        _ => rarity.ToString()
    };

    internal static string CardTypeLabel(CardType type) => type switch
    {
        CardType.Attack => Text("攻击", "Attack"),
        CardType.Skill => Text("技能", "Skill"),
        CardType.Power => Text("能力", "Power"),
        CardType.Status => Text("状态", "Status"),
        CardType.Curse => Text("诅咒", "Curse"),
        CardType.Quest => Text("任务", "Quest"),
        _ => type.ToString()
    };
}
