using System.Reflection;
using System.Runtime.Loader;
using MegaCrit.Sts2.Core.Models;
using SpireLab.Adapters;
using SpireLab.Core;
using SpireLab.UI;

namespace SpireLab.Tests;

internal static class P0ContractTests
{
    private static void Main(string[] args)
    {
        Run("Preset JSON round trip including enchantments, SavedProperties, and potion slots", PresetRoundTrip);
        Run("Preset catalog scans, saves and reloads custom loadouts", PresetCatalogRoundTrip);
        Run("Preset catalog isolates presets per character", PresetCatalogIsolatesByCharacter);
        Run("Preset catalog refuses invalid names and preserves existing files", PresetCatalogProtectsExistingFiles);
        Run("Draft schedule builds regular, elite, and boss rounds in order", DraftScheduleContract);
        Run("Snapshots and counterfactual branching preserve originals and block lineage conflicts", SnapshotAndBranchContract);
        Run("External JSON character adapter parses, maps presets, and degrades cleanly when mod absent", ExternalAdapterContract);
        Run("Exporter records combat results and exports Markdown and CSV summaries", ExportContract);
        Run("Encounter search matches title and model ID tokens", EncounterSearch);
        Run("Missing content is refused with the offending IDs", MissingContent);
        Run("Vanilla preset IDs match the installed STS2 assembly", VanillaIds);
        Run("Cthun reflection signatures and all built-in Cthun preset IDs match the installed binaries",
            () => CthunContracts(Path.GetFullPath(args[0]), Path.GetFullPath(args[1])));
        System.Console.WriteLine("Passed all 12 SpireLab contracts.");
    }

    private static void PresetCatalogRoundTrip()
    {
        WithPresetDirectory(directory =>
        {
            string expectedBuiltIns = string.Join(",", SpireLabPresetCatalog.BuiltIns);
            Equal(expectedBuiltIns, string.Join(",", SpireLabPresetCatalog.Scan(directory).Select(entry => entry.Name)));

            SpireLabLoadoutPreset configured = SpireLabLoadoutPreset.Load("vanilla_basic") with
            {
                CharacterId = "CHARACTER.SILENT",
                EncounterId = "BOWLBUGS_NORMAL",
                Ascension = 4,
                Seed = "LAB2401",
                CurrentHp = 25,
                MaxHp = 50
            };
            Equal("Zebra", SpireLabPresetCatalog.Save(directory, "Zebra", configured).Name);
            SpireLabPresetCatalog.Save(directory, "Alpha", configured);
            File.WriteAllText(Path.Combine(directory, "invalid.json"), "{");
            File.WriteAllText(Path.Combine(directory, "invalid_id.json"),
                (configured with { EncounterId = "ENCOUNTER..BOWLBUGS_WEAK" }).ToJson());
            File.WriteAllText(Path.Combine(directory, "notes.txt"), configured.ToJson());
            File.WriteAllText(Path.Combine(directory, "VANILLA_BASIC.json"), configured.ToJson());

            var entries = SpireLabPresetCatalog.Scan(directory);
            Equal(expectedBuiltIns + ",Alpha,Zebra", string.Join(",", entries.Select(entry => entry.Name)));
            Equal(configured.ToJson(), entries.Single(entry => entry.Name == "Zebra").Preset.ToJson());
            Equal(configured.ToJson(), SpireLabLoadoutPreset.Load(Path.Combine(directory, "Zebra.json")).ToJson());
        });
    }

    private static void PresetCatalogIsolatesByCharacter()
    {
        WithPresetDirectory(directory =>
        {
            SpireLabLoadoutPreset ironclad = SpireLabLoadoutPreset.Load("vanilla_basic") with { Gold = 111 };
            SpireLabLoadoutPreset silent = SpireLabLoadoutPreset.Load("vanilla_basic") with
            {
                CharacterId = "CHARACTER.SILENT",
                Gold = 222
            };
            SpireLabLoadoutPreset legacySilent = silent with { Gold = 333 };

            // Same custom name across two characters must not collide.
            SpireLabPresetCatalog.SaveForCharacter(directory, "SharedName", ironclad);
            SpireLabPresetCatalog.SaveForCharacter(directory, "SharedName", silent);
            SpireLabPresetCatalog.Save(directory, "LegacySilent", legacySilent);

            var ironcladPresets = SpireLabPresetCatalog.ScanForCharacter(directory, "IRONCLAD");
            Equal("vanilla_basic,ironclad_strength,SharedName", string.Join(",", ironcladPresets.Select(entry => entry.Name)));
            Equal(111, ironcladPresets.Single(entry => entry.Name == "SharedName").Preset.Gold);

            var cthunPresets = SpireLabPresetCatalog.ScanForCharacter(directory, "CHARACTER.CTHUNMOD-CTHUN_CHARACTER");
            Equal("cthun_mechanics,cthun_legion,cthun_sacrifice,cthun_awakening,cthun_insight,cthun_ancient_boss",
                string.Join(",", cthunPresets.Select(entry => entry.Name)));

            var silentPresets = SpireLabPresetCatalog.ScanForCharacter(directory, "SILENT");
            Equal("SharedName,LegacySilent", string.Join(",", silentPresets.Select(entry => entry.Name)));
            Equal(222, silentPresets.Single(entry => entry.Name == "SharedName").Preset.Gold);
            Equal(333, silentPresets.Single(entry => entry.Name == "LegacySilent").Preset.Gold);
        });
    }

    private static void PresetCatalogProtectsExistingFiles()
    {
        WithPresetDirectory(directory =>
        {
            SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Load("vanilla_basic");
            SpireLabPresetCatalog.Save(directory, "Fixture", preset);
            ExpectException<IOException>(() => SpireLabPresetCatalog.Save(directory, "Fixture", preset with { Gold = 1 }));
            ExpectException<ArgumentException>(() => SpireLabPresetCatalog.Save(directory, "../escape", preset));
            ExpectException<ArgumentException>(() => SpireLabPresetCatalog.Save(directory, "CTHUN_MECHANICS", preset));
            ExpectException<ArgumentException>(() => SpireLabPresetCatalog.Save(directory, "Invalid HP", preset with { CurrentHp = 0 }));
            Equal(1, Directory.GetFiles(directory).Length);
            Equal(preset.ToJson(), SpireLabPresetCatalog.Scan(directory).Single(entry => entry.Name == "Fixture").Preset.ToJson());
        });
    }

    private static void DraftScheduleContract()
    {
        var schedule = SpireLabDraftSession.BuildSchedule(new SpireLabDraftConfig(RegularRounds: 3, EliteRounds: 2, BossRounds: 1));
        Equal(6, schedule.Count);
        Equal(MegaCrit.Sts2.Core.Runs.CardRarityOddsType.RegularEncounter, schedule[0]);
        Equal(MegaCrit.Sts2.Core.Runs.CardRarityOddsType.RegularEncounter, schedule[2]);
        Equal(MegaCrit.Sts2.Core.Runs.CardRarityOddsType.EliteEncounter, schedule[3]);
        Equal(MegaCrit.Sts2.Core.Runs.CardRarityOddsType.EliteEncounter, schedule[4]);
        Equal(MegaCrit.Sts2.Core.Runs.CardRarityOddsType.BossEncounter, schedule[5]);
    }

    private static void SnapshotAndBranchContract()
    {
        WithPresetDirectory(directory =>
        {
            SpireLabLoadoutPreset basePreset = SpireLabLoadoutPreset.Load("vanilla_basic");
            List<string> uids = Enumerable.Range(0, basePreset.Deck.Count).Select(i => $"uid_{i}").ToList();
            // Deck[1] is a Strike; Deck[2] is another Strike (tests exact instance_uid precision).
            var snap = new SpireLabRunSnapshot
            {
                SnapshotId = "run1_a1_f3_bowlbugs",
                RunId = "run1",
                CapturedAtUtc = DateTimeOffset.UtcNow,
                ActIndex = 0,
                Floor = 3,
                Preset = basePreset,
                DeckInstanceUids = uids,
                RewardHistory =
                [
                    new SpireLabRewardNode
                    {
                        RewardNodeId = "f1_r1",
                        Floor = 1,
                        ActIndex = 0,
                        Options =
                        [
                            new SpireLabRewardOption("CARD.STRIKE_IRONCLAD", 0),
                            new SpireLabRewardOption("CARD.POMMEL_STRIKE", 0),
                            new SpireLabRewardOption("CARD.ANGER", 0)
                        ],
                        PickedIndex = 0,
                        PickedInstanceUid = "uid_2"
                    },
                    new SpireLabRewardNode
                    {
                        RewardNodeId = "f2_r2",
                        Floor = 2,
                        ActIndex = 0,
                        Options =
                        [
                            new SpireLabRewardOption("CARD.BASH", 1),
                            new SpireLabRewardOption("CARD.SHRUG_IT_OFF", 0)
                        ],
                        PickedIndex = 0,
                        PickedInstanceUid = "uid_8"
                    }
                ],
                CardLineage =
                [
                    new SpireLabCardEvent { Floor = 3, InstanceUid = "uid_8", Kind = "Upgrade", Detail = "+1" }
                ]
            };

            string origPath = SpireLabSnapshotStore.Save(directory, snap);
            string origJson = File.ReadAllText(origPath);

            // Clean counterfactual branch: replace uid_2 (index 2) with POMMEL_STRIKE.
            SpireLabBranchResult ok = SpireLabBranchEngine.CreateBranch(snap, "f1_r1", 1);
            Equal(true, ok.Success);
            Equal("CARD.POMMEL_STRIKE", ok.BranchSnapshot!.Preset.Deck[2].Id!.ToString());
            Equal("CARD.STRIKE_IRONCLAD", ok.BranchSnapshot.Preset.Deck[1].Id!.ToString());
            SpireLabSnapshotStore.Save(directory, ok.BranchSnapshot, isBranch: true);
            Equal(origJson, File.ReadAllText(origPath));
            Equal(2, SpireLabSnapshotStore.Scan(directory).Count);

            // Conflict refusal: uid_8 was upgraded at floor 3, so branching f2_r2 must be refused.
            SpireLabBranchResult conflict = SpireLabBranchEngine.CreateBranch(snap, "f2_r2", 1);
            Equal(false, conflict.Success);
            Equal(1, conflict.Conflicts.Count);
            Equal("Upgrade", conflict.Conflicts[0].Kind);
        });
    }

    private static void ExternalAdapterContract()
    {
        WithPresetDirectory(directory =>
        {
            const string json = """
                {
                  "adapter_id": "sample_hero",
                  "display_name": "Sample Hero Mod",
                  "assembly_name": "NonExistentSampleHeroMod",
                  "character_id": "SAMPLE_HERO",
                  "telemetry_hook": { "type_name": "Sample.Logger", "method_name": "StartRun" },
                  "status_reader": { "type_name": "Sample.Manager", "method_name": "GetStatus" },
                  "combat_actions": [
                    {
                      "id": "add_charge",
                      "label_zh": "+3 充能",
                      "label_en": "+3 Charge",
                      "type_name": "Sample.Manager",
                      "method_name": "AddChargeAsync",
                      "int_arg": 3
                    }
                  ],
                  "presets": [
                    {
                      "name": "sample_aggro",
                      "preset": {
                        "character_id": "SAMPLE_HERO",
                        "encounter_id": "BOWLBUGS_WEAK",
                        "current_hp": 70,
                        "max_hp": 70,
                        "gold": 99,
                        "max_potion_slots": 3,
                        "deck": [{ "id": "CARD.STRIKE_IRONCLAD" }],
                        "relics": [],
                        "potions": []
                      }
                    }
                  ]
                }
                """;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "sample_hero.json"), json);
            var adapters = SpireLabAdapterRegistry.ScanJsonAdapters(directory);
            Equal(1, adapters.Count);
            Equal("sample_hero", adapters[0].AdapterId);
            Equal("CHARACTER.SAMPLE_HERO", adapters[0].CharacterId);
            Equal(false, adapters[0].IsAvailable);
            Equal(true, adapters[0].IsTelemetrySafe);
            Equal(1, adapters[0].GetBundledPresets().Count);
            Equal("sample_aggro", adapters[0].GetBundledPresets()[0].Name);
        });
    }

    private static void ExportContract()
    {
        WithPresetDirectory(directory =>
        {
            string exportDir = Path.Combine(directory, "exports");
            string snapDir = Path.Combine(directory, "snapshots");
            SpireLabExporter.AppendResult(exportDir, new SpireLabCombatResultRecord
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                CharacterId = "CHARACTER.CTHUNMOD-CTHUN_CHARACTER",
                EncounterId = "ENCOUNTER.BOWLBUGS_NORMAL",
                Seed = "LAB2401",
                Ascension = 10,
                Won = true,
                RoundNumber = 5,
                EndingHp = 61,
                MaxHp = 75,
                DeckSize = 22,
                Relics = ["CTHUNMOD-ALTAR_OF_A_THOUSAND_EYES"],
                AdapterStatus = "觉醒 8 | 仆从 2"
            });

            SpireLabExportResult exported = SpireLabExporter.ExportAll(exportDir, snapDir);
            Equal(1, exported.CombatCount);
            Equal(true, File.Exists(exported.MarkdownPath));
            Equal(true, File.Exists(exported.CsvPath));
            Equal(true, File.ReadAllText(exported.CsvPath).Contains("BOWLBUGS_NORMAL", StringComparison.Ordinal));
            Equal(true, File.ReadAllText(exported.MarkdownPath).Contains("100.0%", StringComparison.Ordinal));
        });
    }

    private static void EncounterSearch()
    {
        const string title = "碗虫";
        const string id = "ENCOUNTER.BOWLBUGS_WEAK";
        Equal(true, NSpireLabScreen.MatchesEncounter("", title, id));
        Equal(true, NSpireLabScreen.MatchesEncounter("  碗虫  weak  ", title, id));
        Equal(true, NSpireLabScreen.MatchesEncounter("bowlbugs", title, id));
        Equal(false, NSpireLabScreen.MatchesEncounter("碗虫 normal", title, id));
    }

    private static void WithPresetDirectory(Action<string> test)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "SpireLab-" + Guid.NewGuid().ToString("N"));
        try
        {
            test(directory);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void ExpectException<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void PresetRoundTrip()
    {
        const string json = """
            {
              "character_id": "IRONCLAD",
              "encounter_id": "BOWLBUGS_WEAK",
              "seed": "LAB2401",
              "ascension": 3,
              "current_hp": 60,
              "max_hp": 80,
              "gold": 99,
              "max_potion_slots": 3,
              "deck": [{
                "id": "CARD.STRIKE_IRONCLAD",
                "current_upgrade_level": 1,
                "enchantment": { "id": "ENCHANTMENT.SHARP", "amount": 2 }
              }],
              "relics": [{
                "id": "RELIC.PEN_NIB",
                "props": {
                  "ints": [{ "name": "Counter", "value": 5 }],
                  "model_ids": [{ "name": "Example", "value": "CARD.BASH" }]
                }
              }],
              "potions": [{ "id": "POTION.FIRE_POTION", "slot_index": 2 }]
            }
            """;

        SpireLabLoadoutPreset first = SpireLabLoadoutPreset.Parse(json);
        SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Parse(first.ToJson());
        Equal(first.ToJson(), preset.ToJson());
        preset.ValidateValues();
        Equal("LAB2401", preset.Seed);
        Equal(3, preset.Ascension);
        Equal(60, preset.CurrentHp);
        Equal(80, preset.MaxHp);
        Equal(99, preset.Gold);
        Equal(3, preset.MaxPotionSlots);
        Equal(1, preset.Deck.Single().CurrentUpgradeLevel);
        Equal(new ModelId("ENCHANTMENT", "SHARP"), preset.Deck.Single().Enchantment?.Id);
        Equal(2, preset.Deck.Single().Enchantment?.Amount);
        Equal(5, preset.Relics.Single().Props?.ints?.Single().value);
        Equal(new ModelId("CARD", "BASH"), preset.Relics.Single().Props?.modelIds?.Single().value);
        Equal(2, preset.Potions.Single().SlotIndex);

        foreach (string builtIn in new[] { "vanilla_basic", "cthun_mechanics" })
        {
            SpireLabLoadoutPreset stock = SpireLabLoadoutPreset.Load(builtIn);
            Equal(12, stock.Deck.Count);
            SpireLabLoadoutPreset.Parse(stock.ToJson()).ValidateValues();
        }
    }

    private static void MissingContent()
    {
        SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Load("vanilla_basic");
        var missingCard = new ModelId("CARD", "MISSING_TEST_CARD");
        var missingEnchantment = new ModelId("ENCHANTMENT", "MISSING_TEST_ENCHANTMENT");
        preset.Deck[0].Id = missingCard;
        preset.Deck[0].Enchantment!.Id = missingEnchantment;

        try
        {
            SpireLabContentEligibility.RequireEligible(preset, new FixtureResolver(missingCard, missingEnchantment));
        }
        catch (LabContentEligibilityException ex)
        {
            Equal(2, ex.MissingContent.Count);
            Equal(new MissingLabContent(missingCard, LabContentKind.Card), ex.MissingContent[0]);
            Equal(new MissingLabContent(missingEnchantment, LabContentKind.Enchantment), ex.MissingContent[1]);
            return;
        }

        throw new InvalidOperationException("Missing content was accepted.");
    }

    private static void VanillaIds()
    {
        Assembly game = typeof(ModelDb).Assembly;
        string[] typeNames = [
            "Characters.Ironclad", "Encounters.BowlbugsWeak", "Encounters.BowlbugsNormal",
            "Cards.StrikeIronclad", "Cards.DefendIronclad", "Cards.Bash", "Cards.ShrugItOff",
            "Cards.PommelStrike", "Cards.Anger", "Cards.Inflame", "Cards.TwinStrike",
            "Enchantments.Sharp", "Relics.BurningBlood", "Relics.Anchor", "Relics.Vajra",
            "Potions.FirePotion", "Potions.StrengthPotion"
        ];
        ModelId[] ids = typeNames.Select(name =>
            ModelDb.GetId(game.GetType("MegaCrit.Sts2.Core.Models." + name, throwOnError: true)!)).ToArray();
        var resolver = new FixtureResolver(ids, allowOnlyListed: true);
        SpireLabContentEligibility.RequireEligible(SpireLabLoadoutPreset.Load("vanilla_basic"), resolver);
        SpireLabContentEligibility.RequireEligible(SpireLabLoadoutPreset.Load("ironclad_strength"), resolver);
        Equal("ENCOUNTER.BOWLBUGS_NORMAL", ModelDb.GetId(
            game.GetType("MegaCrit.Sts2.Core.Models.Encounters.BowlbugsNormal", throwOnError: true)!).ToString());
    }

    private static void CthunContracts(string cthunPath, string baseLibPath)
    {
        Assembly baseLib = AssemblyLoadContext.Default.LoadFromAssemblyPath(baseLibPath);
        Assembly cthun = AssemblyLoadContext.Default.LoadFromAssemblyPath(cthunPath);
        CthunReflectionAdapter.Bindings bindings = CthunReflectionAdapter.ResolveFormation(cthun);
        MethodInfo telemetry = CthunReflectionAdapter.ResolveTelemetry(cthun);
        Equal("BaseCultistPet", bindings.Summon.GetGenericArguments().Single().Name);
        Equal(typeof(void), telemetry.ReturnType);

        // Exercise the installed BaseLib postfix on every card, relic, and character type in CthunMod.
        MethodInfo idPostfix = baseLib.GetType("BaseLib.Patches.Content.PrefixIdPatch", throwOnError: true)!
            .GetMethod("AdjustID", BindingFlags.NonPublic | BindingFlags.Static)!;
        List<ModelId> ids = [new ModelId("ENCOUNTER", "BOWLBUGS_NORMAL"), new ModelId("ENCOUNTER", "BOWLBUGS_WEAK")];
        foreach (Type type in cthun.GetTypes().Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(AbstractModel))))
        {
            ModelId nativeId = ModelDb.GetId(type);
            object?[] postfixArgs = [nativeId.Entry, type];
            idPostfix.Invoke(null, postfixArgs);
            ids.Add(new ModelId(nativeId.Category, (string)postfixArgs[0]!));
        }

        var resolver = new FixtureResolver(ids, allowOnlyListed: true);
        foreach (string presetName in new[]
        {
            "cthun_mechanics", "cthun_legion", "cthun_sacrifice",
            "cthun_awakening", "cthun_insight", "cthun_ancient_boss"
        })
        {
            SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Load(presetName);
            preset.ValidateValues();
            SpireLabContentEligibility.RequireEligible(preset, resolver);
        }
    }

    private static void Run(string name, Action action)
    {
        action();
        System.Console.WriteLine($"PASS {name}");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    private sealed class FixtureResolver : ILabContentResolver
    {
        private readonly HashSet<ModelId> _ids;
        private readonly bool _allowOnlyListed;

        public FixtureResolver(params ModelId[] missing) : this(missing, allowOnlyListed: false) { }

        public FixtureResolver(IEnumerable<ModelId> ids, bool allowOnlyListed)
        {
            _ids = ids.ToHashSet();
            _allowOnlyListed = allowOnlyListed;
        }

        public bool CanResolve(ModelId id, LabContentKind kind) => _ids.Contains(id) == _allowOnlyListed;
    }
}
