/*
Adapted from STS2Dojo/STS2DojoCode/DojoCombatEndPatches.cs (f13dd9b).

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

/*
History prefix adapted from STS2-KitLib/SuppressReplayRunHistoryPatch.cs (ef7b843).

MIT Licensehttps://github.com/WRXinYue/STS2-DevMode

Copyright (c) 2026 WRXinYue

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

using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireLab.UI;

namespace SpireLab.Core;

[HarmonyPatch(typeof(NCombatUi), "OnCombatWon")]
internal static class LabSkipRewardsPatch
{
    private static bool Prefix()
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return true;
        }

        Log.Info("[SpireLab] Combat won.");
        SpireLabExporter.RecordCombatEnd(won: true);
        SpireLabCompletionScreen.Show(won: true);
        return false;
    }
}

[HarmonyPatch(typeof(NRun), nameof(NRun.ShowGameOverScreen))]
internal static class LabSkipGameOverPatch
{
    private static bool Prefix()
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return true;
        }

        Log.Info("[SpireLab] Combat lost.");
        NCapstoneContainer.Instance?.Close();
        NMapScreen.Instance?.Close();
        SpireLabExporter.RecordCombatEnd(won: false);
        SpireLabCompletionScreen.Show(won: false);
        return false;
    }
}

[HarmonyPatch]
internal static class LabSuppressProgressPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveProgressFile));
        yield return AccessTools.Method(typeof(SaveManager), nameof(SaveManager.UpdateProgressAfterCombatWon));
        yield return AccessTools.Method(typeof(RunManager), "CheckUpdateEnemyDiscoveryAfterLoss");
        yield return AccessTools.Method(typeof(SaveManager), nameof(SaveManager.MarkFtueAsComplete));
    }

    private static bool Prefix() => !SpireLabRunRegistry.IsCurrentRunLab();
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SeenFtue))]
internal static class LabSkipTutorialPatch
{
    private static bool Prefix(ref bool __result)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return true;
        }

        // A first-time tutorial can otherwise interrupt combat and write formal progress.
        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(RunHistoryUtilities), nameof(RunHistoryUtilities.CreateRunHistoryEntry))]
internal static class LabSuppressHistoryPatch
{
    private static bool Prefix(SerializableRun run, bool victory, bool isAbandoned)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return true;
        }

        Log.Info($"[SpireLab] Suppressing run history. Seed={run.SerializableRng?.Seed}, victory={victory}, abandoned={isAbandoned}.");
        return false;
    }
}

// Suppress run-save writes during SpireLab fights so SaveAndQuit or third-party SL mods cannot overwrite current_run.save.
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRun))]
internal static class LabSkipRunSavePatch
{
    private static bool Prefix(ref Task __result)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return true;
        }
        __result = Task.CompletedTask;
        return false;
    }
}

// Redirect third-party pause-menu SL / QuickRestart buttons ("S & L", "重启房间", etc.) during SpireLab fights
// to SpireLab's same-seed instant retry instead of loading or overwriting the player's real climb save.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu))]
internal static class LabPauseMenuSlCompatPatch
{
    private static readonly HashSet<string> VanillaButtons = new(StringComparer.OrdinalIgnoreCase)
    {
        "Resume", "Settings", "Compendium", "GiveUp", "Disconnect", "SaveAndQuit"
    };

    private static readonly HashSet<ulong> RewiredButtons = [];

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu._Ready))]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu __instance) =>
        TryRewireSlButtons(__instance);

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu.OnSubmenuOpened))]
    private static void AfterOpened(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu __instance) =>
        TryRewireSlButtons(__instance);

    private static void TryRewireSlButtons(MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu menu)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab())
        {
            return;
        }
        try
        {
            Godot.Control? container = menu.GetNodeOrNull<Godot.Control>("%ButtonContainer");
            if (container == null)
            {
                return;
            }
            foreach (Godot.Node child in container.GetChildren())
            {
                if (child is not MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton button)
                {
                    continue;
                }
                string nodeName = button.Name.ToString();
                if (VanillaButtons.Contains(nodeName))
                {
                    continue;
                }
                string labelText = button.GetNodeOrNull<MegaCrit.Sts2.addons.mega_text.MegaLabel>("Label")?.Text ?? "";
                if (!IsSlOrRestartButton(nodeName, labelText))
                {
                    continue;
                }
                ulong instanceId = button.GetInstanceId();
                if (!RewiredButtons.Add(instanceId))
                {
                    continue;
                }

                // Disconnect third-party SL/Restart handlers so they do not touch current_run.save during a lab fight.
                var signalName = MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released;
                foreach (Godot.Collections.Dictionary conn in button.GetSignalConnectionList(signalName))
                {
                    if (conn.TryGetValue("callable", out Godot.Variant callableVar))
                    {
                        button.Disconnect(signalName, callableVar.AsCallable());
                    }
                }
                button.Connect(signalName, Godot.Callable.From<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton>(_ =>
                {
                    NCapstoneContainer.Instance?.Close();
                    MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(SpireLabLauncher.TryAgain(freshSeed: false));
                }));
                Log.Info($"[SpireLab] Redirected pause-menu button '{nodeName}' ('{labelText}') to SpireLab same-seed retry.");
            }
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Pause-menu SL compatibility check skipped: {error.Message}");
        }
    }

    internal static bool IsSlOrRestartButton(string nodeName, string labelText)
    {
        string combined = $"{nodeName} {labelText}";
        return combined.Contains("S & L", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("S&L", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("QuickSL", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Restart", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("重启", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("SL", StringComparison.OrdinalIgnoreCase);
    }
}
