using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using SpireLab.Adapters;
using SpireLab.Console;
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
        Run("Snapshot store scans and loads per-run and legacy layouts", SnapshotLayouts);
        Run("Snapshot deletion supports cascading and preserving branches", SnapshotDeletion);
        Run("Run deletion removes current and legacy snapshots and cleans empty directories", SnapshotRunDeletion);
        Run("Event history round-trips and defaults to empty for legacy snapshots", SnapshotEventHistory);
        Run("Save-load sessions merge into one run identity and run group key", SnapshotSaveLoadMerge);
        Run("External JSON character adapter parses, maps presets, and degrades cleanly when mod absent", ExternalAdapterContract);
        Run("Exporter records combat results and exports Markdown and CSV summaries", ExportContract);
        Run("Encounter search matches title and model ID tokens", EncounterSearch);
        Run("Missing content is refused with the offending IDs", MissingContent);
        Run("Vanilla preset IDs match the installed STS2 assembly", VanillaIds);
        Run("Cthun reflection signatures and all built-in Cthun preset IDs match the installed binaries",
            () => CthunContracts(Path.GetFullPath(args[0]), Path.GetFullPath(args[1])));
        Run("Card catalog exposes character, colorless, ancient, and shared pools while excluding deprecated cards",
            CardCatalogContracts);
        Run("Combat cheats enforce strict non-Lab isolation, state toggles, Harmony targets, and console commands",
            CombatCheatsAndConsoleContracts);
        Run("Cached Godot font is revalidated, reloaded after disposal, and failed lookups are bounded", CachedFontSurvivesDisposal);
        System.Console.WriteLine("Passed all 20 SpireLab contracts.");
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

    private static void SnapshotLayouts()
    {
        WithPresetDirectory(directory =>
        {
            SpireLabRunSnapshot original = SnapshotFixture("new/original", "run:one", 5);
            SpireLabRunSnapshot branch = SnapshotFixture("new_branch", original.RunId, 6) with
            {
                ParentSnapshotId = original.SnapshotId
            };
            SpireLabRunSnapshot legacy = SnapshotFixture("legacy_original", "legacy_run", 2);
            SpireLabRunSnapshot legacyBranch = SnapshotFixture("legacy_branch", legacy.RunId, 3) with
            {
                ParentSnapshotId = legacy.SnapshotId
            };

            string path = SpireLabSnapshotStore.Save(directory, original);
            string branchPath = SpireLabSnapshotStore.Save(directory, branch);
            Equal(Path.Combine(directory, "runs", "run_one", "new_original.json"), path);
            Equal(Path.Combine(directory, "runs", "run_one", "branches", "new_branch.json"), branchPath);
            string legacyDir = Directory.CreateDirectory(Path.Combine(directory, "branches")).FullName;
            File.WriteAllText(Path.Combine(directory, "different_name.json"), legacy.ToJson());
            File.WriteAllText(Path.Combine(legacyDir, "legacy_branch.json"), legacyBranch.ToJson());
            File.WriteAllText(Path.Combine(directory, "duplicate.json"), (original with
            {
                CapturedAtUtc = original.CapturedAtUtc.AddMinutes(-1)
            }).ToJson());

            IReadOnlyList<SpireLabSnapshotEntry> entries = SpireLabSnapshotStore.Scan(directory);
            Equal("new_branch,new/original,legacy_branch,legacy_original",
                string.Join(",", entries.Select(e => e.Snapshot.SnapshotId)));
            Equal(path, entries[1].FilePath);
            foreach (SpireLabRunSnapshot expected in new[] { original, branch, legacy, legacyBranch })
            {
                Equal(expected.ToJson(), SpireLabSnapshotStore.Load(expected.SnapshotId, directory).ToJson());
            }
            Equal(branch.ToJson(), SpireLabSnapshotStore.Load(branchPath).ToJson());
        });
    }

    private static void SnapshotDeletion()
    {
        WithPresetDirectory(directory =>
        {
            SpireLabRunSnapshot root = SnapshotFixture("root", "run", 1);
            SpireLabRunSnapshot child = SnapshotFixture("child", "run", 2) with { ParentSnapshotId = "root" };
            SpireLabRunSnapshot grandchild = SnapshotFixture("grandchild", "run", 3) with { ParentSnapshotId = "child" };
            SpireLabRunSnapshot separate = SnapshotFixture("separate", "other", 1);
            string rootPath = SpireLabSnapshotStore.Save(directory, root);
            string childPath = SpireLabSnapshotStore.Save(directory, child);
            string grandchildPath = SpireLabSnapshotStore.Save(directory, grandchild);
            string separatePath = SpireLabSnapshotStore.Save(directory, separate);

            Equal(0, SpireLabSnapshotStore.DeleteSnapshot(directory, separatePath).FileCount);
            Equal(1, SpireLabSnapshotStore.DeleteSnapshot(directory, "root", deleteChildBranches: false).FileCount);
            Equal(false, File.Exists(rootPath));
            Equal(true, File.Exists(childPath));
            Equal(true, File.Exists(grandchildPath));
            Equal("root", SpireLabSnapshotStore.Load("child", directory).ParentSnapshotId!);

            SpireLabSnapshotStore.Save(directory, root);
            string legacyDir = Directory.CreateDirectory(Path.Combine(directory, "branches")).FullName;
            string duplicate = Path.Combine(legacyDir, "old-grandchild.json");
            File.WriteAllText(duplicate, grandchild.ToJson());
            SpireLabSnapshotDeletion deleted = SpireLabSnapshotStore.DeleteSnapshot(directory, "root", deleteChildBranches: true);
            Equal(4, deleted.FileCount);
            Equal("child,grandchild,root", string.Join(",", deleted.SnapshotIds.Order(StringComparer.Ordinal)));
            Equal(false, File.Exists(duplicate));
            Equal(true, File.Exists(separatePath));
            Equal("separate", SpireLabSnapshotStore.Scan(directory).Single().Snapshot.SnapshotId);
        });
    }

    private static void SnapshotRunDeletion()
    {
        WithPresetDirectory(directory =>
        {
            const string runId = "run_to_delete";
            SpireLabSnapshotStore.Save(directory, SnapshotFixture("original", runId, 1));
            SpireLabSnapshotStore.Save(directory, SnapshotFixture("branch", runId, 2) with { ParentSnapshotId = "original" });
            File.WriteAllText(Path.Combine(directory, "legacy.json"), SnapshotFixture("legacy", runId, 3).ToJson());
            string legacyDir = Directory.CreateDirectory(Path.Combine(directory, "branches")).FullName;
            File.WriteAllText(Path.Combine(legacyDir, "legacy_branch.json"), (SnapshotFixture("legacy_branch", runId, 4) with
            {
                ParentSnapshotId = "legacy"
            }).ToJson());
            string separate = SpireLabSnapshotStore.Save(directory, SnapshotFixture("separate", "other", 1));

            Equal(4, SpireLabSnapshotStore.DeleteRun(directory, runId).FileCount);
            Equal(false, Directory.Exists(Path.Combine(directory, "runs", runId)));
            Equal(false, Directory.Exists(legacyDir));
            Equal(false, File.Exists(Path.Combine(directory, "legacy.json")));
            Equal(true, File.Exists(separate));
            Equal("other", SpireLabSnapshotStore.Scan(directory).Single().Snapshot.RunId);
        });
    }

    private static void SnapshotEventHistory()
    {
        SpireLabRunSnapshot snapshot = SnapshotFixture("after_event", "run", 9) with
        {
            EventHistory =
            [
                new SpireLabEventDecisionNode
                {
                    EventNodeId = "f8_e1",
                    EventId = "EVENT.MIRROR",
                    EventTitle = "镜子",
                    Floor = 8,
                    ActIndex = 1,
                    DecisionSequence = 2,
                    Options =
                    [
                        new SpireLabEventOptionRecord("mirror.copy", "复制", "失去 7 HP", false, null),
                        new SpireLabEventOptionRecord("mirror.relic", "拿走遗物", "获得遗物", true, "RELIC.BURNING_BLOOD")
                    ],
                    ChosenIndex = 0,
                    OutcomeSummary = "HP -7"
                }
            ]
        };

        string json = snapshot.ToJson();
        Equal(json, SpireLabRunSnapshot.Parse(json).ToJson());
        JsonObject legacy = JsonNode.Parse(json)!.AsObject();
        Equal(true, legacy.Remove("event_history"));
        Equal(0, SpireLabRunSnapshot.Parse(legacy.ToJsonString()).EventHistory.Count);
    }

    private static void SnapshotSaveLoadMerge()
    {
        // Same seed + start time across S/L produces the exact same RunId.
        string idA = SpireLabRunRecording.ComputeRunId("1jmmjt44y68l", 1764760000L, "IRONCLAD", 10);
        string idB = SpireLabRunRecording.ComputeRunId("1JMMJT44Y68L", 1764760000L, "IRONCLAD", 10);
        string idDifferentRun = SpireLabRunRecording.ComputeRunId("1JMMJT44Y68L", 1764769999L, "IRONCLAD", 10);
        Equal(idA, idB);
        Equal(false, idA == idDifferentRun);

        // Legacy snapshots from different S/L RunIds sharing seed + character + ascension group together.
        SpireLabLoadoutPreset seeded = SpireLabLoadoutPreset.Load("vanilla_basic") with { Seed = "1JMMJT44Y68L", Ascension = 5 };
        SpireLabRunSnapshot sl1 = SnapshotFixture("s1", "20261203_130315_aaa111", 10) with { Preset = seeded };
        SpireLabRunSnapshot sl2 = SnapshotFixture("s2", "20261203_131520_bbb222", 14) with { Preset = seeded with { Seed = "1jmmjt44y68l" } };
        SpireLabRunSnapshot otherSeed = SnapshotFixture("s3", "20261203_132000_ccc333", 14) with { Preset = seeded with { Seed = "OTHERSEED999" } };
        SpireLabRunSnapshot noSeedA = SnapshotFixture("s4", "run_noseed_a", 5) with { Preset = seeded with { Seed = null } };
        SpireLabRunSnapshot noSeedB = SnapshotFixture("s5", "run_noseed_b", 5) with { Preset = seeded with { Seed = null } };

        Equal(SpireLabSnapshotStore.RunGroupKey(sl1), SpireLabSnapshotStore.RunGroupKey(sl2));
        Equal(false, SpireLabSnapshotStore.RunGroupKey(sl1) == SpireLabSnapshotStore.RunGroupKey(otherSeed));
        Equal(false, SpireLabSnapshotStore.RunGroupKey(noSeedA) == SpireLabSnapshotStore.RunGroupKey(noSeedB));
    }

    private static SpireLabRunSnapshot SnapshotFixture(string id, string runId, int floor) => new()
    {
        SnapshotId = id,
        RunId = runId,
        Floor = floor,
        CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(floor),
        Preset = SpireLabLoadoutPreset.Load("vanilla_basic")
    };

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

    private static bool _modelDbInitialized;

    private static void EnsureModelDbInitialized()
    {
        if (_modelDbInitialized)
        {
            return;
        }
        Type modManagerType = typeof(MegaCrit.Sts2.Core.Modding.ModManager);
        PropertyInfo stateProp = modManagerType.GetProperty("State", BindingFlags.Public | BindingFlags.Static)!;
        if (stateProp.GetValue(null)?.ToString() == "None")
        {
            Type reflHelper = typeof(ModelDb).Assembly.GetType("MegaCrit.Sts2.Core.Helpers.ReflectionHelper", throwOnError: true)!;
            reflHelper.GetField("_modTypes", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, Array.Empty<Type>());
            stateProp.GetSetMethod(nonPublic: true)!.Invoke(null, [Enum.Parse(stateProp.PropertyType, "Initialized")]);
        }
        ModelDb.Init();
        _modelDbInitialized = true;
    }

    private static void CardCatalogContracts()
    {
        EnsureModelDbInitialized();

        CharacterModel ironclad = ModelDb.Character<Ironclad>();
        CharacterModel silent = ModelDb.Character<Silent>();

        IReadOnlyList<LabCardPoolFilterOption> options = SpireLabCardCatalog.BuildFilterOptions(ironclad);
        Equal(LabCardPoolFilterKind.CurrentCharacter, options[0].Kind);
        Equal(ironclad.Id, options[0].Character!.Id);
        Equal(true, options.Any(o => o.Kind == LabCardPoolFilterKind.All));
        Equal(true, options.Any(o => o.Kind == LabCardPoolFilterKind.Colorless));
        Equal(true, options.Any(o => o.Kind == LabCardPoolFilterKind.Ancient));
        Equal(true, options.Any(o => o.Kind == LabCardPoolFilterKind.SpecialShared));
        Equal(ModelDb.AllCharacters.DistinctBy(c => c.Id).Count(),
            options.Count(o => o.Kind == LabCardPoolFilterKind.SpecificCharacter));

        IReadOnlyList<LabCardPoolFilterOption> noCharOptions = SpireLabCardCatalog.BuildFilterOptions(null);
        Equal(false, noCharOptions.Any(o => o.Kind == LabCardPoolFilterKind.CurrentCharacter));
        Equal(true, noCharOptions.Any(o => o.Kind == LabCardPoolFilterKind.All));

        HashSet<ModelId> deprecatedIds = ModelDb.CardPool<DeprecatedCardPool>().AllCards.Select(c => c.Id).ToHashSet();
        IReadOnlyList<CardModel> allCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.All), ironclad);
        Equal(true, allCards.Count > 100);
        Equal(false, allCards.Any(c => deprecatedIds.Contains(c.Id)));

        IReadOnlyList<CardModel> ironcladCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.CurrentCharacter), ironclad);
        Equal(true, ironcladCards.Any(c => c.Id == new ModelId("CARD", "STRIKE_IRONCLAD")));
        Equal(true, ironcladCards.Any(c => c.Id == new ModelId("CARD", "BASH")));
        Equal(false, ironcladCards.Any(c => c.Id == new ModelId("CARD", "NEUTRALIZE")));

        IReadOnlyList<CardModel> silentCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.SpecificCharacter && o.Character?.Id == silent.Id));
        Equal(true, silentCards.Any(c => c.Id == new ModelId("CARD", "NEUTRALIZE")));
        Equal(false, silentCards.Any(c => c.Id == new ModelId("CARD", "STRIKE_IRONCLAD")));

        IReadOnlyList<CardModel> colorlessCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.Colorless));
        HashSet<ModelId> expectedColorless = ModelDb.CardPool<ColorlessCardPool>().AllCards
            .Select(c => c.Id)
            .Where(id => !deprecatedIds.Contains(id))
            .ToHashSet();
        Equal(true, expectedColorless.Count > 0);
        Equal(true, colorlessCards.Select(c => c.Id).ToHashSet().SetEquals(expectedColorless));
        Equal(false, colorlessCards.Any(c => c.Id == new ModelId("CARD", "STRIKE_IRONCLAD")));

        IReadOnlyList<CardModel> ancientCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.Ancient));
        Equal(true, ancientCards.Count > 0);
        Equal(true, ancientCards.All(c => c.Rarity == CardRarity.Ancient && !deprecatedIds.Contains(c.Id)));

        IReadOnlyList<CardModel> specialCards = SpireLabCardCatalog.GetCardsForFilter(
            options.Single(o => o.Kind == LabCardPoolFilterKind.SpecialShared));
        Equal(true, specialCards.Count > 0);
        Equal(false, specialCards.Any(c => deprecatedIds.Contains(c.Id)));

        IReadOnlyList<LabCardCatalogEntry> entries = SpireLabCardCatalog.BuildEntries(
            options.Single(o => o.Kind == LabCardPoolFilterKind.All), ironclad);
        Equal(allCards.Count, entries.Count);
        Equal(true, entries.All(e => !string.IsNullOrWhiteSpace(e.Title) && !string.IsNullOrWhiteSpace(e.DisplayText)));
    }

    private static void CombatCheatsAndConsoleContracts()
    {
        EnsureModelDbInitialized();

        bool prevInvincible = SpireLabCombatCheats.Invincible;
        bool prevInfiniteEnergy = SpireLabCombatCheats.InfiniteEnergy;
        try
        {
            SpireLabCombatCheats.SetInvincible(false);
            SpireLabCombatCheats.SetInfiniteEnergy(false);
            Equal(false, SpireLabCombatCheats.Invincible);
            Equal(false, SpireLabCombatCheats.InfiniteEnergy);

            Equal(true, SpireLabCombatCheats.ToggleInvincible());
            Equal(true, SpireLabCombatCheats.Invincible);
            Equal(false, SpireLabCombatCheats.ToggleInvincible());
            Equal(false, SpireLabCombatCheats.Invincible);

            Equal(true, SpireLabCombatCheats.ToggleInfiniteEnergy());
            Equal(true, SpireLabCombatCheats.InfiniteEnergy);
            Equal(false, SpireLabCombatCheats.ToggleInfiniteEnergy());
            Equal(false, SpireLabCombatCheats.InfiniteEnergy);

            // Strict sandbox isolation gates: non-Lab runs must never be affected even when cheats are ON.
            SpireLabCombatCheats.SetInvincible(true);
            SpireLabCombatCheats.SetInfiniteEnergy(true);
            Equal(false, SpireLabRunRegistry.IsCurrentRunLab());
            Equal(false, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(null));
            Equal(false, SpireLabCombatCheats.ShouldKeepInfiniteEnergy(null));
            Equal(false, SpireLabCombatCheats.ShouldKeepInfiniteEnergy(hasCombatState: true, isLabRun: false, infiniteEnergyEnabled: true));
            Equal(false, SpireLabCombatCheats.ShouldKeepInfiniteEnergy(hasCombatState: false, isLabRun: true, infiniteEnergyEnabled: true));
            Equal(false, SpireLabCombatCheats.ShouldKeepInfiniteEnergy(hasCombatState: true, isLabRun: true, infiniteEnergyEnabled: false));
            Equal(true, SpireLabCombatCheats.ShouldKeepInfiniteEnergy(hasCombatState: true, isLabRun: true, infiniteEnergyEnabled: true));

            Creature enemyCreature = (Creature)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            Creature playerCreature = (Creature)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Creature));
            Player stubPlayer = (Player)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Player));
            PropertyInfo playerProp = typeof(Creature).GetProperty(nameof(Creature.Player), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
            if (playerProp.SetMethod != null)
            {
                playerProp.SetValue(playerCreature, stubPlayer);
            }
            else
            {
                typeof(Creature).GetField("<Player>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(playerCreature, stubPlayer);
            }

            Equal(false, enemyCreature.IsPlayer);
            Equal(true, playerCreature.IsPlayer);
            Equal(false, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(enemyCreature, isLabRun: true, invincibleEnabled: true));
            Equal(false, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(playerCreature));
            Equal(false, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(playerCreature, isLabRun: false, invincibleEnabled: true));
            Equal(false, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(playerCreature, isLabRun: true, invincibleEnabled: false));
            Equal(true, SpireLabCombatCheats.ShouldPreventPlayerHpLoss(playerCreature, isLabRun: true, invincibleEnabled: true));

            // Harmony patch target contracts against installed sts2.dll.
            MethodInfo loseHp = typeof(Creature).GetMethod(nameof(Creature.LoseHpInternal),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
            Equal(typeof(HpLossResult), loseHp.ReturnType);
            Equal(true, typeof(HpLossResult).IsValueType);

            MethodInfo killTargetMethods1 = typeof(LabInvincibleKillPatch)
                .GetMethod("TargetMethods", BindingFlags.NonPublic | BindingFlags.Static)!;
            var killCollectionTargets = ((IEnumerable<MethodBase>)killTargetMethods1.Invoke(null, null)!).ToList();
            Equal(2, killCollectionTargets.Count);
            Equal(true, killCollectionTargets.All(m => m is MethodInfo mi && mi.ReturnType == typeof(Task)));

            MethodInfo killTargetMethods2 = typeof(LabInvincibleKillSinglePatch)
                .GetMethod("TargetMethods", BindingFlags.NonPublic | BindingFlags.Static)!;
            var killSingleTargets = ((IEnumerable<MethodBase>)killTargetMethods2.Invoke(null, null)!).ToList();
            Equal(3, killSingleTargets.Count);
            Equal(true, killSingleTargets.All(m => m is MethodInfo mi && mi.ReturnType == typeof(Task)));

            MethodInfo loseEnergy = typeof(PlayerCombatState).GetMethod(nameof(PlayerCombatState.LoseEnergy))!;
            Equal(typeof(void), loseEnergy.ReturnType);
            MethodInfo hasResources = typeof(PlayerCombatState).GetMethod(nameof(PlayerCombatState.HasEnoughResourcesFor))!;
            Equal(typeof(bool), hasResources.ReturnType);
            Equal(true, hasResources.GetParameters()[1].IsOut);
            MethodInfo resetEnergy = typeof(PlayerCombatState).GetMethod(nameof(PlayerCombatState.ResetEnergy))!;
            Equal(typeof(void), resetEnergy.ReturnType);
            MethodInfo nCardReload = typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).GetMethod("Reload", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Equal(true, nCardReload != null);
            foreach (string fieldName in new[] { "_portraitBlurMaterial", "_canvasGroupMaskBlurMaterial", "_canvasGroupBlurMaterial", "_canvasGroupMaskMaterial" })
            {
                Equal(true, typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic) != null);
            }

            // Console command contracts.
            var godCmd = new LabGodCommand();
            Equal("lab_god", godCmd.CmdName);
            Equal(true, godCmd.Process(null, ["off"]).success);
            Equal(false, SpireLabCombatCheats.Invincible);
            Equal(true, godCmd.Process(null, ["on"]).success);
            Equal(true, SpireLabCombatCheats.Invincible);
            Equal(true, godCmd.Process(null, ["status"]).success);
            Equal(false, godCmd.Process(null, ["bogus"]).success);

            var energyCmd = new LabEnergyCommand();
            Equal("lab_energy", energyCmd.CmdName);
            Equal(true, energyCmd.Process(null, ["off"]).success);
            Equal(false, SpireLabCombatCheats.InfiniteEnergy);
            Equal(true, energyCmd.Process(null, ["on"]).success);
            Equal(true, SpireLabCombatCheats.InfiniteEnergy);
            Equal(true, energyCmd.Process(null, []).success);
            Equal(false, energyCmd.Process(null, ["bogus"]).success);

            var drawCmd = new LabDrawCommand();
            Equal("lab_draw", drawCmd.CmdName);
            Equal(false, drawCmd.Process(null, ["0"]).success);
            Equal(false, drawCmd.Process(null, ["2"]).success);

            var cardCmd = new LabCardCommand();
            Equal("lab_card", cardCmd.CmdName);
            Equal(false, cardCmd.Process(null, []).success);
            Equal(false, cardCmd.Process(null, ["NONEXISTENT_CARD_XYZ"]).success);
            Equal(false, cardCmd.Process(null, ["BASH", "invalidpile"]).success);
            Equal(false, cardCmd.Process(null, ["BASH", "hand", "1"]).success);
        }
        finally
        {
            SpireLabCombatCheats.SetInvincible(prevInvincible);
            SpireLabCombatCheats.SetInfiniteEnergy(prevInfiniteEnergy);
        }
    }

    private sealed class FakeFont
    {
        public bool Disposed { get; set; }
    }

    private static void CachedFontSurvivesDisposal()
    {
        FakeFont? cache = null;
        int failures = 0;
        int loads = 0;
        FakeFont? next = new();
        Func<FakeFont?> load = () => { loads++; return next; };
        Func<FakeFont, bool> valid = font => !font.Disposed;

        FakeFont? first = SpireLabUi.ResolveCached(ref cache, ref failures, 3, valid, load);
        Equal(true, first != null);
        Equal(1, loads);
        Equal(true, ReferenceEquals(first, SpireLabUi.ResolveCached(ref cache, ref failures, 3, valid, load)));
        Equal(1, loads);

        // Simulate AssetCache.UnloadMissedCacheAssets freeing the cached font: it must be reloaded, not returned.
        first!.Disposed = true;
        FakeFont replacement = new();
        next = replacement;
        FakeFont? second = SpireLabUi.ResolveCached(ref cache, ref failures, 3, valid, load);
        Equal(true, ReferenceEquals(replacement, second));
        Equal(2, loads);

        // A disposed-object exception from validation is treated as invalid.
        FakeFont? throwing = new();
        int throwingFailures = 0;
        next = new FakeFont();
        FakeFont? recovered = SpireLabUi.ResolveCached(ref throwing, ref throwingFailures, 3,
            _ => throw new ObjectDisposedException("Godot.FontVariation"), () => next);
        Equal(true, recovered == null);

        // Failed lookups stop after the bound so no nodes are created every call.
        FakeFont? empty = null;
        int emptyFailures = 0;
        int emptyLoads = 0;
        for (int i = 0; i < 10; i++)
        {
            Equal(true, SpireLabUi.ResolveCached<FakeFont>(ref empty, ref emptyFailures, 3, valid,
                () => { emptyLoads++; return null; }) == null);
        }
        Equal(3, emptyLoads);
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
