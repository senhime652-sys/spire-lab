using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireLab.Core;

internal sealed record SpireLabSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    public bool DefaultRecordNormalRuns { get; init; } = false;

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SlayTheSpire2", "spire_lab", "settings.json");

    private static SpireLabSettings? _cached;

    internal static SpireLabSettings Current => _cached ??= Load(FilePath);

    internal static SpireLabSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<SpireLabSettings>(File.ReadAllText(path), JsonOptions)
                    ?? new SpireLabSettings();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fall back to safe opt-in defaults if settings cannot be read.
        }
        return new SpireLabSettings();
    }

    internal static void Save(SpireLabSettings settings, string? path = null)
    {
        _cached = settings;
        string target = path ?? FilePath;
        string? dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(target, JsonSerializer.Serialize(settings, JsonOptions));
    }
}

internal sealed record SpireLabRewardOption(string CardId, int UpgradeLevel);

internal sealed record SpireLabRewardNode
{
    public required string RewardNodeId { get; init; }
    public int Floor { get; init; }
    public int ActIndex { get; init; }
    public int? DecisionSequence { get; init; }
    public required List<SpireLabRewardOption> Options { get; init; }
    public int PickedIndex { get; init; } = -1;
    public string? PickedInstanceUid { get; init; }
}

internal sealed record SpireLabEventOptionRecord(
    string TextKey, string Title, string Description, bool IsLocked, string? RelicId);

internal sealed record SpireLabEventDecisionNode
{
    public required string EventNodeId { get; init; }
    public int Floor { get; init; }
    public int ActIndex { get; init; }
    public int? DecisionSequence { get; init; }
    public required string EventId { get; init; }
    public required string EventTitle { get; init; }
    public List<SpireLabEventOptionRecord> Options { get; init; } = [];
    public int ChosenIndex { get; init; }
    public string? OutcomeSummary { get; init; }
}

internal sealed record SpireLabCardEvent
{
    public int Floor { get; init; }
    public required string InstanceUid { get; init; }
    public required string Kind { get; init; }
    public string? Detail { get; init; }
}

internal sealed record SpireLabRunSnapshot
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        IncludeFields = true,
        WriteIndented = true,
        Converters = { new ModelIdJsonConverter() }
    };

    public required string SnapshotId { get; init; }
    public string? ParentSnapshotId { get; init; }
    public string? BranchLabel { get; init; }
    internal bool IsBranch => !string.IsNullOrEmpty(ParentSnapshotId) || !string.IsNullOrEmpty(BranchLabel);
    public required string RunId { get; init; }
    public DateTimeOffset CapturedAtUtc { get; init; }
    public int ActIndex { get; init; }
    public int Floor { get; init; }
    public string RoomType { get; init; } = "Monster";
    public required SpireLabLoadoutPreset Preset { get; init; }
    public List<string> DeckInstanceUids { get; init; } = [];
    public SerializableRunRngSet? RunRngCounters { get; init; }
    public SerializablePlayerRngSet? PlayerRngCounters { get; init; }
    public List<SpireLabRewardNode> RewardHistory { get; init; } = [];
    public List<SpireLabEventDecisionNode> EventHistory { get; init; } = [];
    public List<SpireLabCardEvent> CardLineage { get; init; } = [];

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    internal static SpireLabRunSnapshot Parse(string json) =>
        JsonSerializer.Deserialize<SpireLabRunSnapshot>(json, JsonOptions)
        ?? throw new JsonException("Expected a SpireLab run snapshot object.");

    private sealed class ModelIdJsonConverter : JsonConverter<ModelId>
    {
        public override ModelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ModelId.Deserialize(reader.GetString()?.Trim().ToUpperInvariant()
                ?? throw new JsonException("Expected a CATEGORY.ENTRY model ID."));

        public override void Write(Utf8JsonWriter writer, ModelId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

internal sealed record SpireLabSnapshotEntry(string FilePath, SpireLabRunSnapshot Snapshot);

internal sealed record SpireLabSnapshotDeletion(int FileCount, IReadOnlyList<string> SnapshotIds);

internal sealed record SpireLabBranchResult(
    bool Success,
    SpireLabRunSnapshot? BranchSnapshot,
    string Message,
    IReadOnlyList<SpireLabCardEvent> Conflicts);

internal static class SpireLabBranchEngine
{
    internal static SpireLabBranchResult CreateBranch(
        SpireLabRunSnapshot source,
        string rewardNodeId,
        int targetOptionIndex)
    {
        SpireLabRewardNode? node = source.RewardHistory.FirstOrDefault(r =>
            r.RewardNodeId.Equals(rewardNodeId, StringComparison.OrdinalIgnoreCase));
        if (node == null)
        {
            return new SpireLabBranchResult(false, null, $"Reward node '{rewardNodeId}' was not found in snapshot.", []);
        }
        if (targetOptionIndex < -1 || targetOptionIndex >= node.Options.Count)
        {
            return new SpireLabBranchResult(false, null, $"Option index {targetOptionIndex} is out of range (-1 for skip, or 0..{node.Options.Count - 1}).", []);
        }
        if (targetOptionIndex == node.PickedIndex)
        {
            return new SpireLabBranchResult(false, null, "Target choice matches the original decision; no branch needed.", []);
        }

        // Strict P1-3 conflict check: refuse silent modification if the originally picked card had downstream mutations.
        if (!string.IsNullOrEmpty(node.PickedInstanceUid))
        {
            List<SpireLabCardEvent> conflicts = source.CardLineage
                .Where(evt => evt.InstanceUid == node.PickedInstanceUid)
                .ToList();
            if (conflicts.Count > 0)
            {
                string summary = string.Join("; ", conflicts.Select(c => $"F{c.Floor} {c.Kind}" + (string.IsNullOrEmpty(c.Detail) ? "" : $"({c.Detail})")));
                return new SpireLabBranchResult(
                    false,
                    null,
                    $"Blocked counterfactual branch: originally picked card has downstream lineage events ({summary}). Refusing silent mutation.",
                    conflicts);
            }
        }

        List<SerializableCard> newDeck = source.Preset.Deck.Select(card => new SerializableCard
        {
            Id = card.Id,
            CurrentUpgradeLevel = card.CurrentUpgradeLevel,
            Enchantment = card.Enchantment == null ? null : new SerializableEnchantment
            {
                Id = card.Enchantment.Id,
                Amount = card.Enchantment.Amount
            },
            Props = card.Props,
            FloorAddedToDeck = card.FloorAddedToDeck
        }).ToList();

        List<string> newUids = [.. source.DeckInstanceUids];
        while (newUids.Count < newDeck.Count)
        {
            newUids.Add(Guid.NewGuid().ToString("N")[..12]);
        }

        string actionLabel;
        string? replacementUid = null;
        if (node.PickedIndex >= 0)
        {
            int deckIndex = !string.IsNullOrEmpty(node.PickedInstanceUid)
                ? newUids.FindIndex(uid => uid == node.PickedInstanceUid)
                : -1;
            if (deckIndex < 0)
            {
                return new SpireLabBranchResult(
                    false,
                    null,
                    "Originally picked card is no longer present in the deck (likely removed or transformed outside tracked hooks).",
                    []);
            }

            if (targetOptionIndex == -1)
            {
                if (newDeck.Count <= 1)
                {
                    return new SpireLabBranchResult(false, null, "Cannot skip this pick because it would leave an empty deck.", []);
                }
                newDeck.RemoveAt(deckIndex);
                newUids.RemoveAt(deckIndex);
                actionLabel = $"F{node.Floor}_skip";
            }
            else
            {
                SpireLabRewardOption replacement = node.Options[targetOptionIndex];
                replacementUid = Guid.NewGuid().ToString("N")[..12];
                newDeck[deckIndex] = new SerializableCard
                {
                    Id = SpireLabLoadoutPreset.ParseId(replacement.CardId, "CARD"),
                    CurrentUpgradeLevel = replacement.UpgradeLevel,
                    FloorAddedToDeck = node.Floor
                };
                newUids[deckIndex] = replacementUid;
                actionLabel = $"F{node.Floor}_{SpireLabLoadoutPreset.ParseId(replacement.CardId, "CARD").Entry}";
            }
        }
        else
        {
            // Original was skipped; now pick targetOptionIndex.
            SpireLabRewardOption chosen = node.Options[targetOptionIndex];
            replacementUid = Guid.NewGuid().ToString("N")[..12];
            newDeck.Add(new SerializableCard
            {
                Id = SpireLabLoadoutPreset.ParseId(chosen.CardId, "CARD"),
                CurrentUpgradeLevel = chosen.UpgradeLevel,
                FloorAddedToDeck = node.Floor
            });
            newUids.Add(replacementUid);
            actionLabel = $"F{node.Floor}_pick_{SpireLabLoadoutPreset.ParseId(chosen.CardId, "CARD").Entry}";
        }

        List<SpireLabRewardNode> updatedRewards = source.RewardHistory.Select(r =>
            r.RewardNodeId == node.RewardNodeId
                ? r with { PickedIndex = targetOptionIndex, PickedInstanceUid = replacementUid }
                : r).ToList();

        string branchId = $"{source.SnapshotId}_br_{Guid.NewGuid().ToString("N")[..6]}";
        SpireLabRunSnapshot branch = source with
        {
            SnapshotId = branchId,
            ParentSnapshotId = source.SnapshotId,
            BranchLabel = actionLabel,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Preset = source.Preset with { Deck = newDeck },
            DeckInstanceUids = newUids,
            RewardHistory = updatedRewards
        };
        return new SpireLabBranchResult(true, branch, $"Created branch {branchId} ({actionLabel}).", []);
    }
}

internal static class SpireLabSnapshotStore
{
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SlayTheSpire2", "spire_lab", "snapshots");

    internal static string Save(string baseDirectory, SpireLabRunSnapshot snapshot, bool isBranch = false)
    {
        string root = Path.GetFullPath(baseDirectory);
        string runDir = Path.Combine(root, "runs", SanitizeFileName(snapshot.RunId));
        string targetDir = isBranch || snapshot.IsBranch ? Path.Combine(runDir, "branches") : runDir;
        string path = Path.Combine(targetDir, SanitizeFileName(snapshot.SnapshotId) + ".json");
        EnsureSafePath(root, path);
        Directory.CreateDirectory(targetDir);
        string pending = Path.Combine(targetDir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(pending, snapshot.ToJson());
            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(pending))
            {
                File.Delete(pending);
            }
        }
        return path;
    }

    internal static IReadOnlyList<SpireLabSnapshotEntry> Scan(string baseDirectory) =>
        ScanFiles(Path.GetFullPath(baseDirectory))
            .OrderByDescending(e => e.Snapshot.CapturedAtUtc)
            .ThenByDescending(e => e.Snapshot.Floor)
            .DistinctBy(e => e.Snapshot.SnapshotId, StringComparer.Ordinal)
            .ToList();

    internal static SpireLabRunSnapshot Load(string idOrPath, string? baseDirectory = null)
    {
        if (File.Exists(idOrPath))
        {
            return SpireLabRunSnapshot.Parse(File.ReadAllText(idOrPath));
        }
        return Scan(baseDirectory ?? DefaultDirectory)
            .FirstOrDefault(e => e.Snapshot.SnapshotId == idOrPath)?.Snapshot
            ?? throw new FileNotFoundException($"Snapshot '{idOrPath}' was not found.");
    }

    internal static SpireLabSnapshotDeletion DeleteSnapshot(
        string baseDirectory, string snapshotId, bool deleteChildBranches = true)
    {
        string root = Path.GetFullPath(baseDirectory);
        List<SpireLabSnapshotEntry> files = ScanFiles(root);
        if (!files.Any(e => e.Snapshot.SnapshotId == snapshotId))
        {
            return new SpireLabSnapshotDeletion(0, []);
        }

        HashSet<string> ids = deleteChildBranches
            ? DescendantIds(files, snapshotId)
            : new HashSet<string>(StringComparer.Ordinal);
        ids.Add(snapshotId);
        return DeleteFiles(root, files.Where(e => ids.Contains(e.Snapshot.SnapshotId)));
    }

    internal static HashSet<string> DescendantIds(IEnumerable<SpireLabSnapshotEntry> files, string snapshotId)
    {
        var byParent = files.Where(e => !string.IsNullOrEmpty(e.Snapshot.ParentSnapshotId))
            .ToLookup(e => e.Snapshot.ParentSnapshotId!, e => e.Snapshot.SnapshotId, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal) { snapshotId };
        var pending = new Queue<string>();
        pending.Enqueue(snapshotId);
        while (pending.TryDequeue(out string? parent))
        {
            foreach (string child in byParent[parent])
            {
                if (visited.Add(child))
                {
                    pending.Enqueue(child);
                }
            }
        }
        visited.Remove(snapshotId);
        return visited;
    }

    internal static SpireLabSnapshotDeletion DeleteRun(string baseDirectory, string runId)
    {
        string root = Path.GetFullPath(baseDirectory);
        SpireLabSnapshotDeletion result = DeleteFiles(root, ScanFiles(root).Where(e => e.Snapshot.RunId == runId));
        CleanEmptyParents(root, Path.Combine(root, "runs", SanitizeFileName(runId), "branches"));
        return result;
    }

    private static SpireLabSnapshotDeletion DeleteFiles(string root, IEnumerable<SpireLabSnapshotEntry> files)
    {
        var deletedIds = new HashSet<string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (SpireLabSnapshotEntry entry in files)
        {
            EnsureSafePath(root, entry.FilePath);
            if (File.Exists(entry.FilePath))
            {
                File.Delete(entry.FilePath);
                count++;
                deletedIds.Add(entry.Snapshot.SnapshotId);
                directories.Add(Path.GetDirectoryName(entry.FilePath)!);
            }
        }

        foreach (string directory in directories)
        {
            CleanEmptyParents(root, directory);
        }
        return new SpireLabSnapshotDeletion(count, deletedIds.ToList());
    }

    private static void CleanEmptyParents(string root, string directory)
    {
        for (string? path = directory; path != null && IsSafePath(root, path); path = Path.GetDirectoryName(path))
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
    }

    private static List<SpireLabSnapshotEntry> ScanFiles(string root)
    {
        var entries = new List<SpireLabSnapshotEntry>();
        string runs = Path.Combine(root, "runs");
        if (Directory.Exists(runs) && IsSafePath(root, runs))
        {
            foreach (string run in Directory.EnumerateDirectories(runs).Order(StringComparer.Ordinal))
            {
                ScanDir(run);
                ScanDir(Path.Combine(run, "branches"));
            }
        }
        ScanDir(root);
        ScanDir(Path.Combine(root, "branches"));
        return entries;

        void ScanDir(string dir)
        {
            if (!Directory.Exists(dir) || (dir != root && !IsSafePath(root, dir)))
            {
                return;
            }
            foreach (string file in Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.Ordinal))
            {
                try
                {
                    if (IsSafePath(root, file))
                    {
                        entries.Add(new SpireLabSnapshotEntry(file, SpireLabRunSnapshot.Parse(File.ReadAllText(file))));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    // Ignore unreadable or corrupt snapshot files.
                }
            }
        }
    }

    private static void EnsureSafePath(string root, string path)
    {
        if (!IsSafePath(root, path))
        {
            throw new IOException($"Snapshot path is outside the storage directory or uses a link: '{path}'.");
        }
    }

    private static bool IsSafePath(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        if (relative is "." or ".." || Path.IsPathRooted(relative)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return false;
        }

        string current = root;
        if (IsLink(current))
        {
            return false;
        }
        foreach (string component in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            if (IsLink(current))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsLink(string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    internal static string RunGroupKey(SpireLabRunSnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.Preset.Seed))
        {
            string seed = snapshot.Preset.Seed.Trim().ToUpperInvariant();
            string character = SpireLabLoadoutPreset.ParseId(snapshot.Preset.CharacterId, "CHARACTER").ToString();
            return $"seed:{seed}|{character}|A{snapshot.Preset.Ascension}";
        }
        return $"run:{snapshot.RunId}";
    }

    internal static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = name.Trim().Select(ch =>
            ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || Array.IndexOf(invalid, ch) >= 0
                ? '_'
                : ch).ToArray();
        string safe = new string(chars).TrimEnd('.', ' ');
        return safe.Length > 0 ? safe : "snapshot";
    }
}

internal sealed class SpireLabRunTracker
{
    internal string RunId { get; init; } = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
    internal bool IsRecording { get; set; }
    internal int CapturedCount { get; set; }
    internal List<SpireLabRewardNode> Rewards { get; } = [];
    internal List<SpireLabEventDecisionNode> Events { get; } = [];
    internal List<SpireLabCardEvent> Lineage { get; } = [];
    internal int NextRewardSeq { get; set; } = 1;
    internal int NextEventSeq { get; set; } = 1;
    internal int NextDecisionSequence { get; set; } = 1;
}

internal static class SpireLabRunRecording
{
    private static readonly ConditionalWeakTable<RunState, SpireLabRunTracker> RunTrackers = new();
    private static readonly ConditionalWeakTable<CardModel, string> CardUids = new();
    private static readonly FieldInfo? RunStartTimeField =
        typeof(RunManager).GetField("_startTime", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static string ComputeRunId(string? seed, long startTimeUnixSeconds, string? characterEntry, int ascension)
    {
        string? normalizedSeed = string.IsNullOrWhiteSpace(seed) ? null : seed.Trim().ToUpperInvariant();
        if (startTimeUnixSeconds > 0 && normalizedSeed != null)
        {
            string stamp = DateTimeOffset.FromUnixTimeSeconds(startTimeUnixSeconds).ToString("yyyyMMdd_HHmmss");
            return SpireLabSnapshotStore.SanitizeFileName($"{stamp}_{normalizedSeed}");
        }
        if (normalizedSeed != null)
        {
            string character = string.IsNullOrWhiteSpace(characterEntry) ? "RUN" : characterEntry.Trim().ToUpperInvariant();
            return SpireLabSnapshotStore.SanitizeFileName($"seed_{normalizedSeed}_{character}_a{ascension}");
        }
        return DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
    }

    internal static SpireLabRunTracker GetOrCreateTracker(RunState runState) =>
        RunTrackers.GetValue(runState, CreateTracker);

    private static SpireLabRunTracker CreateTracker(RunState runState)
    {
        bool isLab = SpireLabRunRegistry.IsLab(runState);
        long startTime = 0;
        try
        {
            if (RunStartTimeField != null && RunManager.Instance != null && RunStartTimeField.GetValue(RunManager.Instance) is long value)
            {
                startTime = value;
            }
        }
        catch (Exception)
        {
            startTime = 0;
        }

        Player? player = LocalContext.GetMe(runState) ?? runState.Players.FirstOrDefault();
        string runId = ComputeRunId(
            runState.Rng?.StringSeed,
            startTime,
            player?.Character.Id.Entry,
            runState.AscensionLevel);

        var tracker = new SpireLabRunTracker
        {
            RunId = runId,
            IsRecording = !isLab && SpireLabSettings.Current.DefaultRecordNormalRuns
        };

        if (!isLab && runState.TotalFloor > 0 && player != null)
        {
            TryHydrateTrackerFromDisk(tracker, runState, player);
        }
        return tracker;
    }

    private static void TryHydrateTrackerFromDisk(SpireLabRunTracker tracker, RunState runState, Player player)
    {
        try
        {
            string? seed = runState.Rng?.StringSeed?.Trim();
            string charId = player.Character.Id.ToString();
            int floor = runState.TotalFloor;
            SpireLabRunSnapshot? prior = SpireLabSnapshotStore.Scan(SpireLabSnapshotStore.DefaultDirectory)
                .Select(entry => entry.Snapshot)
                .Where(snap => !snap.IsBranch && snap.Floor <= floor && (
                    snap.RunId.Equals(tracker.RunId, StringComparison.Ordinal) ||
                    (!string.IsNullOrWhiteSpace(seed)
                        && string.Equals(snap.Preset.Seed?.Trim(), seed, StringComparison.OrdinalIgnoreCase)
                        && SpireLabLoadoutPreset.ParseId(snap.Preset.CharacterId, "CHARACTER").ToString() == charId
                        && snap.Preset.Ascension == runState.AscensionLevel)))
                .OrderByDescending(snap => snap.Floor)
                .ThenByDescending(snap => snap.RewardHistory.Count + snap.EventHistory.Count)
                .ThenByDescending(snap => snap.CapturedAtUtc)
                .FirstOrDefault();

            if (prior == null)
            {
                return;
            }

            tracker.Rewards.AddRange(prior.RewardHistory);
            tracker.Events.AddRange(prior.EventHistory);
            tracker.Lineage.AddRange(prior.CardLineage);
            tracker.NextRewardSeq = Math.Max(1, prior.RewardHistory.Count + 1);
            tracker.NextEventSeq = Math.Max(1, prior.EventHistory.Count + 1);
            int maxSeq = prior.RewardHistory.Select(r => r.DecisionSequence ?? 0)
                .Concat(prior.EventHistory.Select(e => e.DecisionSequence ?? 0))
                .DefaultIfEmpty(0)
                .Max();
            tracker.NextDecisionSequence = Math.Max(maxSeq + 1, prior.RewardHistory.Count + prior.EventHistory.Count + 1);
            tracker.CapturedCount = SpireLabSnapshotStore.Scan(SpireLabSnapshotStore.DefaultDirectory)
                .Count(entry => !entry.Snapshot.IsBranch && entry.Snapshot.RunId == tracker.RunId);
        }
        catch (Exception)
        {
            // Never block normal run loading if prior snapshots cannot be read.
        }
    }

    internal static bool IsRecordingActive(RunState? runState) =>
        runState != null && !SpireLabRunRegistry.IsLab(runState) && GetOrCreateTracker(runState).IsRecording;

    internal static bool SetRecording(RunState runState, bool enabled)
    {
        if (SpireLabRunRegistry.IsLab(runState))
        {
            return false;
        }
        SpireLabRunTracker tracker = GetOrCreateTracker(runState);
        tracker.IsRecording = enabled;
        return tracker.IsRecording;
    }

    internal static string GetOrAssignCardUid(CardModel card) =>
        CardUids.GetValue(card, _ => Guid.NewGuid().ToString("N")[..12]);
}
