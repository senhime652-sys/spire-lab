using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Runs;

namespace SpireLab.Core;

internal static class SpireLabCombatCheats
{
    private const int MinInfiniteEnergyDisplay = 9;

    internal static bool Invincible { get; private set; }

    internal static bool InfiniteEnergy { get; private set; }

    internal static void SetInvincible(bool enabled)
    {
        Invincible = enabled;
        SafeLogInfo($"[SpireLab] Combat invincibility {(enabled ? "ENABLED" : "DISABLED")}.");
    }

    internal static bool ToggleInvincible()
    {
        SetInvincible(!Invincible);
        return Invincible;
    }

    internal static void SetInfiniteEnergy(bool enabled, Player? activePlayer = null)
    {
        InfiniteEnergy = enabled;
        SafeLogInfo($"[SpireLab] Infinite energy {(enabled ? "ENABLED" : "DISABLED")}.");
        if (enabled && SpireLabRunRegistry.IsCurrentRunLab() && CombatManager.Instance.IsInProgress)
        {
            EnsureMinimumEnergy(activePlayer ?? LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState()));
        }
    }

    private static void SafeLogInfo(string message)
    {
        if (ModEntry.IsolationInstalled)
        {
            Log.Info(message);
        }
    }

    internal static bool ToggleInfiniteEnergy(Player? activePlayer = null)
    {
        SetInfiniteEnergy(!InfiniteEnergy, activePlayer);
        return InfiniteEnergy;
    }

    internal static void EnsureMinimumEnergy(Player? player) =>
        EnsureMinimumEnergy(player?.PlayerCombatState);

    internal static void EnsureMinimumEnergy(PlayerCombatState? combatState)
    {
        if (!InfiniteEnergy || combatState == null)
        {
            return;
        }
        int target = Math.Max(combatState.MaxEnergy, MinInfiniteEnergyDisplay);
        if (combatState.Energy < target)
        {
            combatState.Energy = target;
        }
    }

    internal static bool ShouldPreventPlayerHpLoss(Creature? creature) =>
        ShouldPreventPlayerHpLoss(creature, SpireLabRunRegistry.IsCurrentRunLab(), Invincible);

    internal static bool ShouldPreventPlayerHpLoss(Creature? creature, bool isLabRun, bool invincibleEnabled) =>
        isLabRun && invincibleEnabled && creature != null && creature.IsPlayer;

    internal static bool ShouldKeepInfiniteEnergy(PlayerCombatState? combatState) =>
        ShouldKeepInfiniteEnergy(combatState != null, SpireLabRunRegistry.IsCurrentRunLab(), InfiniteEnergy);

    internal static bool ShouldKeepInfiniteEnergy(bool hasCombatState, bool isLabRun, bool infiniteEnergyEnabled) =>
        hasCombatState && isLabRun && infiniteEnergyEnabled;

    internal static async Task DrawCardsAsync(Player player, int count)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!SpireLabRunRegistry.IsCurrentRunLab() || !CombatManager.Instance.IsInProgress)
        {
            throw new InvalidOperationException("Draw cards is only available during an active SpireLab combat.");
        }
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Draw count must be positive.");
        }

        ulong netId = LocalContext.NetId ?? player.NetId;
        var choiceContext = new HookPlayerChoiceContext(player, netId, GameActionType.Combat);
        Task drawTask = CardPileCmd.Draw(choiceContext, count, player);
        await choiceContext.AssignTaskAndWaitForPauseOrCompletion(drawTask);
    }

    internal static async Task<CardModel> AddCardInCombatAsync(
        Player player,
        CardModel canonicalCard,
        PileType targetPile,
        int upgradeLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canonicalCard);
        if (!SpireLabRunRegistry.IsCurrentRunLab() || !CombatManager.Instance.IsInProgress)
        {
            throw new InvalidOperationException("Adding combat cards is only available during an active SpireLab combat.");
        }
        if (!targetPile.IsCombatPile())
        {
            throw new ArgumentException($"Target pile '{targetPile}' is not a combat pile.", nameof(targetPile));
        }
        if (upgradeLevel < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(upgradeLevel), "Upgrade level must be nonnegative.");
        }

        if (targetPile == PileType.Hand)
        {
            CardPile hand = PileType.Hand.GetPile(player);
            if (hand.Cards.Count >= CardPile.MaxCardsInHand)
            {
                throw new InvalidOperationException($"Hand is full ({hand.Cards.Count}/{CardPile.MaxCardsInHand}).");
            }
        }

        CombatState combatState = CombatManager.Instance.DebugOnlyGetState()
            ?? throw new InvalidOperationException("Combat state is unavailable.");

        CardModel created = combatState.CreateCard(canonicalCard, player);
        int clampedUpgrades = Math.Clamp(upgradeLevel, 0, Math.Max(0, created.MaxUpgradeLevel));
        for (int i = 0; i < clampedUpgrades; i++)
        {
            CardCmd.Upgrade(created);
        }

        CardPilePosition position = targetPile == PileType.Draw ? CardPilePosition.Top : CardPilePosition.Bottom;
        await CardPileCmd.Add(created, targetPile, position);
        return created;
    }
}

[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
internal static class LabInvincibleLoseHpPatch
{
    private static bool Prefix(Creature __instance, ref HpLossResult __result)
    {
        if (!SpireLabCombatCheats.ShouldPreventPlayerHpLoss(__instance))
        {
            return true;
        }

        __result = default;
        return false;
    }
}

[HarmonyPatch]
internal static class LabInvincibleKillPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(IReadOnlyCollection<Creature>), typeof(bool)]);
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(IReadOnlyCollection<Creature>), typeof(CardModel), typeof(bool)]);
    }

    private static bool Prefix(ref IReadOnlyCollection<Creature>? creatures, ref Task __result)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab() || !SpireLabCombatCheats.Invincible || creatures == null)
        {
            return true;
        }

        List<Creature> filtered = creatures.Where(c => !SpireLabCombatCheats.ShouldPreventPlayerHpLoss(c)).ToList();
        if (filtered.Count == creatures.Count)
        {
            return true;
        }
        if (filtered.Count == 0)
        {
            __result = Task.CompletedTask;
            return false;
        }
        creatures = filtered;
        return true;
    }
}

[HarmonyPatch]
internal static class LabInvincibleKillSinglePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(Creature), typeof(bool)]);
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(Creature), typeof(CardModel), typeof(bool)]);
        yield return AccessTools.Method(typeof(CreatureCmd), "KillWithoutCheckingWinCondition");
    }

    private static bool Prefix(Creature? creature, ref Task __result)
    {
        if (!SpireLabCombatCheats.ShouldPreventPlayerHpLoss(creature))
        {
            return true;
        }

        __result = Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.LoseEnergy))]
internal static class LabInfiniteEnergyLosePatch
{
    private static bool Prefix(PlayerCombatState __instance)
    {
        if (!SpireLabCombatCheats.ShouldKeepInfiniteEnergy(__instance))
        {
            return true;
        }

        SpireLabCombatCheats.EnsureMinimumEnergy(__instance);
        return false;
    }
}

[HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.HasEnoughResourcesFor))]
internal static class LabInfiniteEnergyPlayablePatch
{
    private static void Postfix(PlayerCombatState __instance, ref UnplayableReason reason, ref bool __result)
    {
        if (!SpireLabCombatCheats.ShouldKeepInfiniteEnergy(__instance))
        {
            return;
        }

        reason &= ~UnplayableReason.EnergyCostTooHigh;
        __result = reason == UnplayableReason.None;
    }
}

[HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.ResetEnergy))]
internal static class LabInfiniteEnergyResetPatch
{
    private static void Postfix(PlayerCombatState __instance)
    {
        if (!SpireLabCombatCheats.ShouldKeepInfiniteEnergy(__instance))
        {
            return;
        }

        SpireLabCombatCheats.EnsureMinimumEnergy(__instance);
    }
}

// Guards pooled NCard instances against ObjectDisposedException on ShaderMaterial fields
// (e.g. _canvasGroupMaskMaterial for Ancient cards) after AssetCache.UnloadMissedCacheAssets() runs on combat entry.
[HarmonyPatch(typeof(NCard), "Reload")]
internal static class LabNCardDisposedMaterialGuardPatch
{
    private static readonly FieldInfo?[] CachedMaterialFields =
    [
        AccessTools.Field(typeof(NCard), "_portraitBlurMaterial"),
        AccessTools.Field(typeof(NCard), "_canvasGroupMaskBlurMaterial"),
        AccessTools.Field(typeof(NCard), "_canvasGroupBlurMaterial"),
        AccessTools.Field(typeof(NCard), "_canvasGroupMaskMaterial")
    ];

    private static readonly string[] CardMaterialPaths =
    [
        "res://scenes/cards/card_portrait_blur_material.tres",
        "res://scenes/cards/card_canvas_group_mask_blur_material.tres",
        "res://scenes/cards/card_canvas_group_blur_material.tres",
        "res://scenes/cards/card_canvas_group_mask_material.tres"
    ];

    private static void Prefix(NCard __instance)
    {
        for (int i = 0; i < CachedMaterialFields.Length; i++)
        {
            FieldInfo? field = CachedMaterialFields[i];
            if (field == null)
            {
                continue;
            }
            if (field.GetValue(__instance) is GodotObject obj && !GodotObject.IsInstanceValid(obj))
            {
                field.SetValue(__instance, null);
                EnsureCacheMaterialValid(CardMaterialPaths[i]);
            }
        }

        string? framePath = __instance.Model?.Pool?.FrameMaterialPath;
        if (!string.IsNullOrEmpty(framePath))
        {
            EnsureCacheMaterialValid(framePath);
        }
    }

    private static void EnsureCacheMaterialValid(string path)
    {
        try
        {
            if (PreloadManager.Cache.ContainsKey(path))
            {
                Material cached = PreloadManager.Cache.GetMaterial(path);
                if (!GodotObject.IsInstanceValid(cached))
                {
                    Material? fresh = ResourceLoader.Load<Material>(path);
                    if (fresh != null)
                    {
                        PreloadManager.Cache.SetAsset(path, fresh);
                    }
                }
            }
        }
        catch
        {
            // Let NCard.Reload fall back to PreloadManager.Cache.GetMaterial on demand.
        }
    }
}
