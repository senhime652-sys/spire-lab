using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireLab.Core;

public sealed record SpireLabLoadoutPreset
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        IncludeFields = true,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new FullModelIdConverter() }
    };

    public required string CharacterId { get; init; }
    public required string EncounterId { get; init; }
    public string? Seed { get; init; }
    public int Ascension { get; init; }
    public required int CurrentHp { get; init; }
    public required int MaxHp { get; init; }
    public int Gold { get; init; }
    public int MaxPotionSlots { get; init; } = 3;
    public required List<SerializableCard> Deck { get; init; }
    public List<SerializableRelic> Relics { get; init; } = [];
    public List<SerializablePotion> Potions { get; init; } = [];

    internal static SpireLabLoadoutPreset Load(string presetOrPath) => presetOrPath.ToLowerInvariant() switch
    {
        "vanilla_basic" => VanillaBasic(),
        "ironclad_strength" => IroncladStrength(),
        "cthun_mechanics" => CthunMechanics(),
        "cthun_legion" => CthunLegion(),
        "cthun_sacrifice" => CthunSacrifice(),
        "cthun_awakening" => CthunAwakening(),
        "cthun_insight" => CthunInsight(),
        "cthun_ancient_boss" => CthunAncientBoss(),
        _ => Parse(File.ReadAllText(presetOrPath))
    };

    internal static SpireLabLoadoutPreset Parse(string json) =>
        JsonSerializer.Deserialize<SpireLabLoadoutPreset>(json, JsonOptions)
        ?? throw new JsonException("Expected a SpireLab loadout object.");

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    internal void ValidateValues()
    {
        if (string.IsNullOrWhiteSpace(CharacterId) || string.IsNullOrWhiteSpace(EncounterId))
        {
            throw new ArgumentException("Character and encounter IDs are required.");
        }
        if (CurrentHp < 1 || CurrentHp > MaxHp || Gold < 0 || MaxPotionSlots < 0)
        {
            throw new ArgumentException("Require 1 <= current_hp <= max_hp, nonnegative gold and nonnegative max_potion_slots.");
        }
        if (Deck == null || Deck.Count == 0 || Relics == null || Potions == null || Potions.Count > MaxPotionSlots)
        {
            throw new ArgumentException("Provide a nonempty deck, valid inventory lists and enough potion slots.");
        }
        if (Deck.Any(card => card?.Id == null || card.CurrentUpgradeLevel < 0 ||
                card.Enchantment is { } enchantment && (enchantment.Id == null || enchantment.Amount <= 0)) ||
            Relics.Any(relic => relic?.Id == null) || Potions.Any(potion => potion?.Id == null))
        {
            throw new ArgumentException("Each item needs an ID. Card upgrades must be nonnegative and enchantment amounts positive.");
        }

        int[] slots = Potions.Select(potion => potion.SlotIndex).ToArray();
        if (slots.Any(slot => slot < 0 || slot >= MaxPotionSlots) || slots.Distinct().Count() != slots.Length)
        {
            throw new ArgumentException("Potion slot_index values must be unique and within the configured zero-based slots.");
        }
    }

    internal static ModelId ParseId(string value, string category)
    {
        string normalized = value.Trim().ToUpperInvariant();
        return normalized.Contains('.') ? ModelId.Deserialize(normalized) : new ModelId(category, normalized);
    }

    internal static string NormalizeCharacterId(string characterId) =>
        ParseId(characterId, "CHARACTER").ToString();

    internal static SpireLabLoadoutPreset CreateStarter(
        CharacterModel character,
        string encounterId = "BOWLBUGS_WEAK",
        int ascension = 0,
        string? seed = null)
    {
        int hp = Math.Max(1, character.StartingHp);
        return new SpireLabLoadoutPreset
        {
            CharacterId = character.Id.ToString(),
            EncounterId = encounterId,
            Seed = seed,
            Ascension = ascension,
            CurrentHp = hp,
            MaxHp = hp,
            Gold = Math.Max(0, character.StartingGold),
            MaxPotionSlots = 3,
            Deck = character.StartingDeck
                .Select(card => new SerializableCard
                {
                    Id = card.Id,
                    CurrentUpgradeLevel = card.CurrentUpgradeLevel
                })
                .ToList(),
            Relics = character.StartingRelics
                .Select(relic => new SerializableRelic { Id = relic.Id })
                .ToList(),
            Potions = []
        };
    }

    private static SpireLabLoadoutPreset VanillaBasic() => new()
    {
        CharacterId = "IRONCLAD",
        EncounterId = "BOWLBUGS_WEAK",
        CurrentHp = 60,
        MaxHp = 80,
        Gold = 99,
        Deck =
        [
            Card("STRIKE_IRONCLAD", upgrade: 1, enchantment: new SerializableEnchantment
            {
                Id = new ModelId("ENCHANTMENT", "SHARP"),
                Amount = 2
            }),
            Card("STRIKE_IRONCLAD"), Card("STRIKE_IRONCLAD"), Card("STRIKE_IRONCLAD"),
            Card("DEFEND_IRONCLAD"), Card("DEFEND_IRONCLAD"), Card("DEFEND_IRONCLAD"), Card("DEFEND_IRONCLAD"),
            Card("BASH", upgrade: 1), Card("SHRUG_IT_OFF"), Card("POMMEL_STRIKE"), Card("ANGER")
        ],
        Relics = [Relic("BURNING_BLOOD"), Relic("ANCHOR")],
        Potions = [new SerializablePotion { Id = new ModelId("POTION", "FIRE_POTION"), SlotIndex = 0 }]
    };

    private static SpireLabLoadoutPreset IroncladStrength() => new()
    {
        CharacterId = "IRONCLAD",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 70,
        MaxHp = 80,
        Gold = 99,
        Deck =
        [
            Card("INFLAME", upgrade: 1), Card("BASH", upgrade: 1),
            Card("TWIN_STRIKE", upgrade: 1), Card("TWIN_STRIKE"),
            Card("POMMEL_STRIKE", upgrade: 1), Card("ANGER"),
            Card("SHRUG_IT_OFF"), Card("SHRUG_IT_OFF"),
            Card("STRIKE_IRONCLAD"), Card("STRIKE_IRONCLAD"),
            Card("DEFEND_IRONCLAD"), Card("DEFEND_IRONCLAD")
        ],
        Relics = [Relic("BURNING_BLOOD"), Relic("VAJRA")],
        Potions = [new SerializablePotion { Id = new ModelId("POTION", "STRENGTH_POTION"), SlotIndex = 0 }]
    };

    private static SpireLabLoadoutPreset CthunMechanics() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 75,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD"), Card("CTHUNMOD-OLD_GOD_GAZE_CARD"),
            Card("CTHUNMOD-FLESH_SACRIFICE_CARD"), Card("CTHUNMOD-WILL_TO_DIE_CARD"),
            Card("CTHUNMOD-SILENT_WATCH_CARD"), Card("CTHUNMOD-FINAL_CRUSADE_CARD"),
            Card("CTHUNMOD-EYE_BEAM_CARD"), Card("CTHUNMOD-CTHUN_STRIKE_CARD")
        ],
        Relics = [Relic("CTHUNMOD-ALTAR_OF_A_THOUSAND_EYES")]
    };

    // Realistic Act 2 cultist-legion run (22 cards): keeps remaining basics + mostly Common/Uncommon + 1 Rare.
    private static SpireLabLoadoutPreset CthunLegion() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 68,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"), Card("CTHUNMOD-CTHUN_STRIKE_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD", upgrade: 1), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-OLD_GOD_GAZE_CARD"),
            Card("CTHUNMOD-TWILIGHT_SERMON_CARD"), Card("CTHUNMOD-TWILIGHT_SERMON_CARD"),
            Card("CTHUNMOD-SWARM_EGG_CARD"), Card("CTHUNMOD-ZEALOUS_INFUSION_CARD"),
            Card("CTHUNMOD-DEVOUT_BULWARK_CARD"), Card("CTHUNMOD-ABYSSAL_CARAPACE_CARD"),
            Card("CTHUNMOD-EYE_BEAM_CARD"), Card("CTHUNMOD-TENTACLE_SWEEP_CARD"),
            Card("CTHUNMOD-SECRET_GATHERING_CARD"), Card("CTHUNMOD-UNITED_WE_STAND_CARD"),
            Card("CTHUNMOD-FLESH_REVIVAL_CARD"), Card("CTHUNMOD-OLD_GODS_PRESSURE_CARD"),
            Card("CTHUNMOD-DARK_EMPIRE_CARD", upgrade: 1)
        ],
        Relics =
        [
            Relic("CTHUNMOD-ALTAR_OF_A_THOUSAND_EYES"),
            Relic("CTHUNMOD-DEVOUT_INSIGNIA_RELIC")
        ]
    };

    // Realistic Act 2 sacrifice/martyrdom run (22 cards): keeps basics + Common core + moderate Uncommon + 1 Rare.
    private static SpireLabLoadoutPreset CthunSacrifice() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 64,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"), Card("CTHUNMOD-CTHUN_STRIKE_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD", upgrade: 1), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-OLD_GOD_GAZE_CARD"),
            Card("CTHUNMOD-FLESH_SACRIFICE_CARD", upgrade: 1), Card("CTHUNMOD-FLESH_SACRIFICE_CARD"),
            Card("CTHUNMOD-WILL_TO_DIE_CARD"), Card("CTHUNMOD-WILL_TO_DIE_CARD"),
            Card("CTHUNMOD-TWILIGHT_SERMON_CARD"), Card("CTHUNMOD-DEVOUT_BULWARK_CARD"),
            Card("CTHUNMOD-CORRUPTING_ASSAULT_CARD"), Card("CTHUNMOD-SILENT_WATCH_CARD"),
            Card("CTHUNMOD-FLESH_PROLIFERATION_CARD"), Card("CTHUNMOD-BLOOD_SACRIFICE_BLADE_CARD"),
            Card("CTHUNMOD-BLOOD_PACT_CARD"), Card("CTHUNMOD-ZEALOTS_LAST_SONG_CARD"),
            Card("CTHUNMOD-UNDYING_FAITH_CARD"), Card("CTHUNMOD-FINAL_CRUSADE_CARD")
        ],
        Relics =
        [
            Relic("CTHUNMOD-ALTAR_OF_A_THOUSAND_EYES"),
            Relic("CTHUNMOD-BLOOD_CHALICE_RELIC")
        ]
    };

    // Realistic Act 2-3 awakening run (23 cards): keeps basics + Common awakening/block + Uncommon engine + 2 Rares.
    private static SpireLabLoadoutPreset CthunAwakening() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 66,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"), Card("CTHUNMOD-CTHUN_STRIKE_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD"), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-OLD_GOD_GAZE_CARD", upgrade: 1),
            Card("CTHUNMOD-EYE_BEAM_CARD", upgrade: 1), Card("CTHUNMOD-EYE_BEAM_CARD"),
            Card("CTHUNMOD-SILENT_WATCH_CARD"), Card("CTHUNMOD-AWAKEN_GUARD_CARD"),
            Card("CTHUNMOD-LURKING_TENTACLES_CARD"), Card("CTHUNMOD-DREAD_GAZE_CARD"),
            Card("CTHUNMOD-ABYSSAL_CARAPACE_CARD"), Card("CTHUNMOD-RIFT_SPREAD_CARD"),
            Card("CTHUNMOD-OMEN_OF_AWAKENING_CARD"), Card("CTHUNMOD-OLD_GOD_PRAYER_CARD"),
            Card("CTHUNMOD-MIND_COLLAPSE_CARD"), Card("CTHUNMOD-DIVINE_SHELTER_CARD"),
            Card("CTHUNMOD-BREAK_THE_SEAL_CARD"), Card("CTHUNMOD-DEVOUR_REALITY_CARD")
        ],
        Relics =
        [
            Relic("CTHUNMOD-AWAKENED_ALTAR_RELIC"),
            Relic("CTHUNMOD-EYE_OF_CTHUN_RELIC")
        ]
    };

    // Realistic Act 2 insight/omen run (22 cards): keeps basics + Common insight/defense + Uncommon payoffs + 1 Rare.
    private static SpireLabLoadoutPreset CthunInsight() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 70,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"), Card("CTHUNMOD-CTHUN_STRIKE_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD"), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-OLD_GOD_GAZE_CARD"),
            Card("CTHUNMOD-INSIGHT_CARD", upgrade: 1), Card("CTHUNMOD-INSIGHT_CARD"),
            Card("CTHUNMOD-OPPORTUNE_AMBUSH_CARD"), Card("CTHUNMOD-OPPORTUNE_AMBUSH_CARD"),
            Card("CTHUNMOD-ABYSSAL_CARAPACE_CARD"), Card("CTHUNMOD-SILENT_WATCH_CARD"),
            Card("CTHUNMOD-EYE_BEAM_CARD"),
            Card("CTHUNMOD-DEEP_SEARCH_CARD"), Card("CTHUNMOD-FORESEE_FUTURE_CARD"),
            Card("CTHUNMOD-READ_BACKWARDS_CARD"), Card("CTHUNMOD-COVERT_DEPLOYMENT_CARD"),
            Card("CTHUNMOD-WILL_STEAL_CARD"), Card("CTHUNMOD-PRESCIENT_PUNISHMENT_CARD", upgrade: 1)
        ],
        Relics =
        [
            Relic("CTHUNMOD-ALTAR_OF_A_THOUSAND_EYES"),
            Relic("CTHUNMOD-TWILIGHT_MASK_RELIC")
        ]
    };

    // Realistic Act 3 late-game run (26 cards): still carries remaining basics + Common filler + Uncommon core + 3 Rares/Ancient.
    private static SpireLabLoadoutPreset CthunAncientBoss() => new()
    {
        CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
        EncounterId = "BOWLBUGS_NORMAL",
        CurrentHp = 65,
        MaxHp = 75,
        Gold = 99,
        Deck =
        [
            Card("CTHUNMOD-CTHUN_STRIKE_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"), Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-CTHUN_DEFEND_CARD"),
            Card("CTHUNMOD-SUMMON_CULTIST_CARD", upgrade: 1), Card("CTHUNMOD-SUMMON_CULTIST_CARD"),
            Card("CTHUNMOD-OLD_GOD_GAZE_CARD", upgrade: 1),
            Card("CTHUNMOD-EYE_BEAM_CARD"), Card("CTHUNMOD-SILENT_WATCH_CARD"),
            Card("CTHUNMOD-TWILIGHT_SERMON_CARD"), Card("CTHUNMOD-DEVOUT_BULWARK_CARD"),
            Card("CTHUNMOD-ABYSSAL_CARAPACE_CARD"), Card("CTHUNMOD-FLESH_SACRIFICE_CARD"),
            Card("CTHUNMOD-INSIGHT_CARD"), Card("CTHUNMOD-AWAKEN_GUARD_CARD"),
            Card("CTHUNMOD-TENTACLE_SWEEP_CARD"),
            Card("CTHUNMOD-THOUSAND_EYE_BULWARK_CARD", upgrade: 1), Card("CTHUNMOD-INHERIT_RESOLVE_CARD"),
            Card("CTHUNMOD-OMEN_OF_AWAKENING_CARD"), Card("CTHUNMOD-UNITED_WE_STAND_CARD"),
            Card("CTHUNMOD-MIND_COLLAPSE_CARD"), Card("CTHUNMOD-DEEP_SEARCH_CARD"),
            Card("CTHUNMOD-BODY_OF_THE_OLD_GOD_CARD"), Card("CTHUNMOD-PROPHET_SKERAM_CARD"),
            Card("CTHUNMOD-JUDGMENT_OF_A_THOUSAND_EYES_CARD", upgrade: 1), Card("CTHUNMOD-TRUE_FORM_CARD")
        ],
        Relics =
        [
            Relic("CTHUNMOD-AWAKENED_ALTAR_RELIC"),
            Relic("CTHUNMOD-EYE_OF_CTHUN_RELIC"),
            Relic("CTHUNMOD-DARK_EMPIRE_BANNER_RELIC")
        ]
    };

    private static SerializableCard Card(string id, int upgrade = 0, SerializableEnchantment? enchantment = null) =>
        new() { Id = new ModelId("CARD", id), CurrentUpgradeLevel = upgrade, Enchantment = enchantment };

    private static SerializableRelic Relic(string id) => new() { Id = new ModelId("RELIC", id) };

    private sealed class FullModelIdConverter : JsonConverter<ModelId>
    {
        public override ModelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ModelId.Deserialize(reader.GetString()?.Trim().ToUpperInvariant()
                ?? throw new JsonException("Expected a CATEGORY.ENTRY model ID."));

        public override void Write(Utf8JsonWriter writer, ModelId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
