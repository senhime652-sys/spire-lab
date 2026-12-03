/*
Command pattern adapted from STS2Dojo/STS2DojoCode/DojoConsoleCmd.cs (f13dd9b).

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

using System.Globalization;
using System.Text.Json;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using SpireLab.Adapters;
using SpireLab.Core;

namespace SpireLab.Console;

public abstract class SpireLabConsoleCommand : AbstractConsoleCmd
{
    public override bool IsNetworked => false;

    // STS2 tags active runs as debugged when DebugOnly commands are processed.
    public override bool DebugOnly => false;

    protected static CmdResult Start(Func<Task> action, string message)
    {
        try
        {
            Task task = action();
            if (task.IsFaulted)
            {
                return new CmdResult(false, task.Exception!.GetBaseException().Message);
            }
            return new CmdResult(task, true, message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or
            UnauthorizedAccessException or JsonException or LabContentEligibilityException)
        {
            return new CmdResult(false, ex.Message);
        }
    }
}

public sealed class LabFightCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_fight";
    public override string Args => "<preset_or_json_path> [encounterId] [seed] [ascension]";
    public override string Description => "Start a disposable SpireLab combat using a preset or JSON file.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (args.Length == 0)
        {
            return new CmdResult(false, $"Usage: {CmdName} {Args}");
        }

        return Start(() =>
        {
            string source = args[0];
            int cursor = 1;
            if (source.StartsWith('"'))
            {
                while ((source.Length == 1 || !source.EndsWith('"')) && cursor < args.Length)
                {
                    source += " " + args[cursor++];
                }
                if (source.Length < 2 || !source.EndsWith('"'))
                {
                    throw new ArgumentException("Close the quoted JSON file path with a double quote.");
                }
                source = source[1..^1];
            }

            if (args.Length - cursor > 3)
            {
                throw new ArgumentException($"Usage: {CmdName} {Args}");
            }

            SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Load(source);
            string encounter = cursor < args.Length ? args[cursor++] : preset.EncounterId;
            string? seed = cursor < args.Length ? args[cursor++] : preset.Seed;
            int ascension = preset.Ascension;
            if (cursor < args.Length && !int.TryParse(args[cursor], NumberStyles.None, CultureInfo.InvariantCulture, out ascension))
            {
                throw new ArgumentException("Ascension must be a nonnegative integer.");
            }

            return SpireLabLauncher.Fight(preset with { EncounterId = encounter, Seed = seed, Ascension = ascension });
        }, "Starting SpireLab fight. See the game log for the encounter and seed.");
    }
}

public sealed class LabRetryCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_retry";
    public override string Args => "[fresh]";
    public override string Description => "Restart the last SpireLab fight with its opening RNG state or a fresh seed.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        bool fresh = args.Length == 1 && args[0].Equals("fresh", StringComparison.OrdinalIgnoreCase);
        if (args.Length != 0 && !fresh)
        {
            return new CmdResult(false, $"Usage: {CmdName} {Args}");
        }

        return Start(() => SpireLabLauncher.TryAgain(fresh),
            fresh ? "Restarting with a fresh seed." : "Restarting with the previous seed and opening RNG state.");
    }
}

public sealed class LabCthunCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_cthun";
    public override string Args => "<status|awaken <n>|summon <n>>";
    public override string Description => "Inspect or adjust Cthun's Awakening and cultists in a live lab fight.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        CthunReflectionAdapter.InitializeAndSelfCheck();
        if (issuingPlayer == null)
        {
            return new CmdResult(false, "Use lab_cthun during a live SpireLab fight as Cthun.");
        }
        if (args is [var action] && action.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new CmdResult(true, CthunReflectionAdapter.GetStatusSummary(issuingPlayer));
            }
            catch (InvalidOperationException ex)
            {
                return new CmdResult(false, ex.Message);
            }
        }
        if (args.Length == 2 && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0)
        {
            switch (args[0].ToLowerInvariant())
            {
                case "awaken":
                    return Start(() => CthunReflectionAdapter.TryAddAwakeningAsync(issuingPlayer, count),
                        $"Adding {count} Awakening. See the game log for the resulting status.");
                case "summon":
                    return Start(() => CthunReflectionAdapter.TrySummonBaseCultistsAsync(issuingPlayer, count, ready: true),
                        $"Summoning up to {count} ready Basic Cultists. See the game log for the resulting status.");
            }
        }

        return new CmdResult(false, $"Usage: {CmdName} {Args}");
    }
}

public sealed class LabCheckCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_check";
    public override string Args => "";
    public override string Description => "Report sandbox isolation and CthunMod reflection status.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (args.Length != 0)
        {
            return new CmdResult(false, $"Usage: {CmdName}");
        }

        CthunReflectionAdapter.InitializeAndSelfCheck();
        string isolation = ModEntry.IsolationInstalled ? "installed" : "unavailable";
        string currentRun = SpireLabRunRegistry.IsCurrentRunLab() ? "lab" : "outside lab";
        string summary = $"SpireLab {ModEntry.Version}. Isolation patches {isolation}. Current run: {currentRun}. {CthunReflectionAdapter.Status}";
        Log.Info($"[SpireLab] {summary}");
        return new CmdResult(ModEntry.IsolationInstalled && CthunReflectionAdapter.IsTelemetrySafe, summary);
    }
}

public sealed class LabRecordCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_record";
    public override string Args => "[on|off|status]";
    public override string Description => "Toggle or inspect pre-combat snapshot and card-choice recording for the current normal run.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        MegaCrit.Sts2.Core.Runs.RunState? runState = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState();
        if (runState == null)
        {
            return new CmdResult(true, $"No active run. Default normal-run recording={SpireLabSettings.Current.DefaultRecordNormalRuns}.");
        }
        if (SpireLabRunRegistry.IsLab(runState))
        {
            return new CmdResult(false, "Recording only applies to normal climb runs, not SpireLab sandbox fights.");
        }

        if (args.Length == 0 || args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            SpireLabRunTracker tracker = SpireLabRunRecording.GetOrCreateTracker(runState);
            return new CmdResult(true, $"Run={tracker.RunId}, Recording={tracker.IsRecording}, Snapshots={tracker.CapturedCount}, Rewards={tracker.Rewards.Count}, LineageEvents={tracker.Lineage.Count}");
        }
        if (args[0].Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            SpireLabRunRecording.SetRecording(runState, true);
            return new CmdResult(true, "SpireLab snapshot recording enabled for this run.");
        }
        if (args[0].Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            SpireLabRunRecording.SetRecording(runState, false);
            return new CmdResult(true, "SpireLab snapshot recording paused for this run.");
        }
        return new CmdResult(false, $"Usage: {CmdName} {Args}");
    }
}

public sealed class LabLoadCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_load";
    public override string Args => "<snapshot_id_or_path>";
    public override string Description => "Launch a captured pre-combat snapshot or branch with its saved opening RNG state.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (args.Length != 1)
        {
            return new CmdResult(false, $"Usage: {CmdName} {Args}");
        }
        return Start(() =>
        {
            SpireLabRunSnapshot snapshot = SpireLabSnapshotStore.Load(args[0]);
            return SpireLabLauncher.LaunchSnapshot(snapshot);
        }, $"Launching SpireLab snapshot '{args[0]}'.");
    }
}

public sealed class LabBranchCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_branch";
    public override string Args => "<snapshot_id> <reward_node_id> <option_index|skip>";
    public override string Description => "Create a counterfactual branch snapshot by replacing or skipping a historical card choice.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (args.Length != 3)
        {
            return new CmdResult(false, $"Usage: {CmdName} {Args}");
        }
        try
        {
            SpireLabRunSnapshot source = SpireLabSnapshotStore.Load(args[0]);
            int optionIndex;
            if (args[2].Equals("skip", StringComparison.OrdinalIgnoreCase))
            {
                optionIndex = -1;
            }
            else if (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out optionIndex))
            {
                return new CmdResult(false, "Specify a zero-based option index or 'skip'.");
            }

            SpireLabBranchResult result = SpireLabBranchEngine.CreateBranch(source, args[1], optionIndex);
            if (!result.Success || result.BranchSnapshot == null)
            {
                return new CmdResult(false, result.Message);
            }
            string path = SpireLabSnapshotStore.Save(SpireLabSnapshotStore.DefaultDirectory, result.BranchSnapshot, isBranch: true);
            return new CmdResult(true, $"{result.Message} Saved to {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return new CmdResult(false, ex.Message);
        }
    }
}

public sealed class LabExportCommand : SpireLabConsoleCommand
{
    public override string CmdName => "lab_export";
    public override string Args => "";
    public override string Description => "Export sandbox combat results and snapshot pick statistics to Markdown and CSV.";

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        try
        {
            SpireLabExportResult result = SpireLabExporter.ExportAll();
            return new CmdResult(true, $"Exported {result.CombatCount} combats, {result.SnapshotCount} snapshots ({result.BranchCount} branches) -> {result.MarkdownPath} & {result.CsvPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CmdResult(false, ex.Message);
        }
    }
}
