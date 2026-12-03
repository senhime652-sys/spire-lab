/*
Adapted from STS2Dojo/STS2DojoCode/DojoLaunch.cs (f13dd9b).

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

using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireLab.Adapters;
using SpireLab.UI;

namespace SpireLab.Core;

internal static class SpireLabLauncher
{
    private sealed record FightSnapshot(
        SpireLabLoadoutPreset Preset,
        string SeedOverride,
        SerializableRunRngSet RunRngCounters,
        SerializablePlayerRngSet PlayerRngCounters);

    private static FightSnapshot? _lastFight;

    internal static bool IsLaunching { get; private set; }

    internal static bool IsReturningToMenu { get; private set; }

    internal static Task Fight(SpireLabLoadoutPreset preset) => LaunchPreset(preset);

    internal static Task LaunchPreset(SpireLabLoadoutPreset preset) => Start(preset, restore: null);

    internal static Task LaunchSnapshot(SpireLabRunSnapshot snapshot)
    {
        FightSnapshot? restore = snapshot.RunRngCounters != null && snapshot.PlayerRngCounters != null &&
            !string.IsNullOrWhiteSpace(snapshot.Preset.Seed)
                ? new FightSnapshot(snapshot.Preset, snapshot.Preset.Seed!, snapshot.RunRngCounters, snapshot.PlayerRngCounters)
                : null;
        return Start(snapshot.Preset, restore);
    }

    internal static async Task ReturnToMenu(bool openLab)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab() || IsLaunching || IsReturningToMenu ||
            CthunReflectionAdapter.IsMutatingCombat || RunManager.Instance.IsCleaningUp)
        {
            throw new InvalidOperationException("Wait for the current SpireLab command to finish.");
        }

        NGame game = NGame.Instance ?? throw new InvalidOperationException("The game scene is unavailable.");
        IsReturningToMenu = true;
        try
        {
            MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer.Instance?.Clear();
            await game.ReturnToMainMenu();
            if (openLab)
            {
                // Let NMainMenu and PreloadManager settle before pushing SpireLab onto SubmenuStack.
                await game.ToSignal(game.GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
                await game.ToSignal(game.GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
                NSpireLabScreen.Open(game, _lastFight?.Preset);
            }
        }
        finally
        {
            IsReturningToMenu = false;
        }
    }

    internal static Task TryAgain(bool freshSeed = false)
    {
        FightSnapshot last = _lastFight ?? throw new InvalidOperationException("Start a fight with lab_fight before using lab_retry.");
        return freshSeed ? Start(last.Preset with { Seed = null }, restore: null) : Start(last.Preset, last);
    }

    private static Task Start(SpireLabLoadoutPreset preset, FightSnapshot? restore)
    {
        if (!ModEntry.IsolationInstalled)
        {
            throw new InvalidOperationException("SpireLab's isolation patches are unavailable.");
        }
        if (IsLaunching || IsReturningToMenu || CthunReflectionAdapter.IsMutatingCombat)
        {
            throw new InvalidOperationException("Wait for the current SpireLab command to finish.");
        }

        RunManager manager = RunManager.Instance;
        NGame game = NGame.Instance ?? throw new InvalidOperationException("The game scene is unavailable.");
        if (manager.IsCleaningUp || (manager.IsInProgress
            ? !SpireLabRunRegistry.IsCurrentRunLab()
            : game.MainMenu == null))
        {
            throw new InvalidOperationException("Start SpireLab from the main menu or an active SpireLab fight.");
        }

        CthunReflectionAdapter.InitializeAndSelfCheck();
        if (!CthunReflectionAdapter.IsTelemetrySafe)
        {
            throw new InvalidOperationException("CthunMod telemetry isolation failed. See lab_check and the game log.");
        }

        int maxAscension = AscensionManager.GetMaxAllowed(GameMode.Standard);
        if (preset.Ascension < 0 || preset.Ascension > maxAscension)
        {
            throw new ArgumentOutOfRangeException(nameof(preset.Ascension), $"Standard ascension must be between 0 and {maxAscension}.");
        }
        SpireLabContentEligibility.RequireEligible(preset, LiveLabContentResolver.Instance);
        ModelId characterId = SpireLabLoadoutPreset.ParseId(preset.CharacterId, "CHARACTER");
        ModelId encounterId = SpireLabLoadoutPreset.ParseId(preset.EncounterId, "ENCOUNTER");
        CharacterModel character = ModelDb.GetById<CharacterModel>(characterId);
        EncounterModel encounter = ModelDb.GetById<EncounterModel>(encounterId).ToMutable();
        if (encounter.RoomType is not (RoomType.Monster or RoomType.Elite or RoomType.Boss))
        {
            throw new ArgumentException($"Encounter {encounterId} is not a combat room.");
        }
        foreach (SerializableCard card in preset.Deck)
        {
            CardModel model = ModelDb.GetById<CardModel>(card.Id!);
            if (card.CurrentUpgradeLevel > model.MaxUpgradeLevel)
            {
                throw new ArgumentException($"{model.Id} supports at most {model.MaxUpgradeLevel} upgrades.");
            }
        }

        string seed = restore?.SeedOverride ?? (string.IsNullOrWhiteSpace(preset.Seed)
            ? SeedHelper.GetRandomSeed()
            : SeedHelper.CanonicalizeSeed(preset.Seed));
        return LaunchInternal(game, manager, preset, character, encounter, seed, restore);
    }

    private static async Task LaunchInternal(
        NGame game, RunManager manager, SpireLabLoadoutPreset preset, CharacterModel character,
        EncounterModel encounter, string seed, FightSnapshot? restore)
    {
        IsLaunching = true;
        RunState? runState = null;
        try
        {
            UnlockState unlockState = UnlockState.all;
            Player player = Player.CreateForNewRun(character, unlockState, netId: 1uL);
            runState = RunState.CreateForNewRun(
                [player],
                ActModel.GetDefaultList().Select(act => act.ToMutable()).ToList(),
                Array.Empty<ModifierModel>(),
                GameMode.Standard,
                isCustom: false,
                ascensionLevel: preset.Ascension,
                seed);

            NRun.Instance?.RunMusicController.StopMusic();
            NAudioManager.Instance?.StopMusic();
            if (manager.IsInProgress)
            {
                manager.CleanUp();
            }

            // Mark before setup and Launch so every persistence and telemetry hook sees the lab state.
            SpireLabRunRegistry.Mark(runState);
            manager.SetUpNewSingleplayer(runState, shouldSave: false);
            manager.CombatReplayWriter.IsEnabled = false;
            FixActForEncounter(runState, encounter);

            FightSnapshot snapshot;
            using (new NetLoadingHandle(manager.NetService))
            {
                await PreloadManager.LoadRunAssets(runState.Players.Select(item => item.Character));
                await PreloadManager.LoadActAssets(runState.Act);
                manager.Launch();

                // Preset relics already represent owned inventory. Their pickup effects are included in the preset.
                SpireLabLoadoutApplier.Apply(runState, player, preset);
                if (restore != null)
                {
                    runState.Rng.LoadFromSerializable(restore.RunRngCounters);
                    player.PlayerRng.LoadFromSerializable(restore.PlayerRngCounters);
                }

                snapshot = new FightSnapshot(preset, seed, runState.Rng.ToSerializable(), player.PlayerRng.ToSerializable());
                game.RootSceneContainer.SetCurrentScene(NRun.Create(runState));
            }

            await manager.EnterRoomDebug(encounter.RoomType, MapPointType.Unassigned, encounter);
            _lastFight = snapshot;
            Log.Info($"[SpireLab] Fight ready. Character={character.Id}, encounter={encounter.Id}, seed={seed}, ascension={preset.Ascension}.");
        }
        catch (Exception ex)
        {
            Log.Error($"[SpireLab] Fight launch failed: {ex}");
            if (runState != null)
            {
                if (ReferenceEquals(manager.DebugOnlyGetState(), runState))
                {
                    MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer.Instance?.Clear();
            await game.ReturnToMainMenu();
                }
                SpireLabRunRegistry.Unmark(runState);
            }
            throw;
        }
        finally
        {
            IsLaunching = false;
        }
    }

    // Locate the actual act variant so its room assets and music are used during the encounter.
    private static void FixActForEncounter(RunState runState, EncounterModel encounter)
    {
        IReadOnlyList<IReadOnlyList<ActModel>> actsByIndex = ModelDb.ActsByIndex;
        for (int i = 0; i < actsByIndex.Count; i++)
        {
            foreach (ActModel candidate in actsByIndex[i])
            {
                if (candidate.AllEncounters.Any(item => item.Id == encounter.Id))
                {
                    runState.CurrentActIndex = i;
                    if (runState.Act.Id != candidate.Id)
                    {
                        ActModel mutableAct = candidate.ToMutable();
                        mutableAct.GenerateRooms(runState);
                        runState.SetActDebug(mutableAct);
                    }
                    return;
                }
            }
        }
    }
}
