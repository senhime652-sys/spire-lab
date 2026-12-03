/*
Adapted from STS2Dojo/STS2DojoCode/DojoRunRegistry.cs (f13dd9b).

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

using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Adapters;

namespace SpireLab.Core;

// Only the launcher registers runs. Cleanup releases the RunState and its object graph.
internal static class SpireLabRunRegistry
{
    private static readonly HashSet<RunState> LabRuns = new();

    internal static void Mark(RunState state) => LabRuns.Add(state);

    internal static void Unmark(RunState state) => LabRuns.Remove(state);

    internal static bool IsLab(RunState? state) => state != null && LabRuns.Contains(state);

    internal static bool IsCurrentRunLab() => IsLab(RunManager.Instance.DebugOnlyGetState());
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class UnmarkLabOnCleanUpPatch
{
    private static void Prefix(RunManager __instance)
    {
        RunState? state = __instance.DebugOnlyGetState();
        if (state is null || !SpireLabRunRegistry.IsLab(state))
        {
            return;
        }

        CthunReflectionAdapter.ClearFormation();
        SpireLabRunRegistry.Unmark(state);
    }
}
