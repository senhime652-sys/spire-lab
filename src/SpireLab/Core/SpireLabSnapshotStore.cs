using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    public required List<SpireLabRewardOption> Options { get; init; }
    public int PickedIndex { get; init; } = -1;
    public string? PickedInstanceUid { get; init; }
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
        string targetDir = isBranch ? Path.Combine(baseDirectory, "branches") : baseDirectory;
        Directory.CreateDirectory(targetDir);
        string safeId = SanitizeFileName(snapshot.SnapshotId);
        string path = Path.Combine(targetDir, safeId + ".json");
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

    internal static IReadOnlyList<SpireLabSnapshotEntry> Scan(string baseDirectory)
    {
        var entries = new List<SpireLabSnapshotEntry>();
        ScanDir(baseDirectory, entries);
        ScanDir(Path.Combine(baseDirectory, "branches"), entries);
        return entries
            .OrderByDescending(e => e.Snapshot.CapturedAtUtc)
            .ThenByDescending(e => e.Snapshot.Floor)
            .ToList();
    }

    internal static SpireLabRunSnapshot Load(string idOrPath, string? baseDirectory = null)
    {
        if (File.Exists(idOrPath))
        {
            return SpireLabRunSnapshot.Parse(File.ReadAllText(idOrPath));
        }
        string dir = baseDirectory ?? DefaultDirectory;
        string safe = SanitizeFileName(idOrPath);
        string direct = Path.Combine(dir, safe + ".json");
        if (File.Exists(direct))
        {
            return SpireLabRunSnapshot.Parse(File.ReadAllText(direct));
        }
        string branch = Path.Combine(dir, "branches", safe + ".json");
        if (File.Exists(branch))
        {
            return SpireLabRunSnapshot.Parse(File.ReadAllText(branch));
        }
        throw new FileNotFoundException($"Snapshot '{idOrPath}' was not found.");
    }

    private static void ScanDir(string dir, List<SpireLabSnapshotEntry> output)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }
        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                output.Add(new SpireLabSnapshotEntry(file, SpireLabRunSnapshot.Parse(File.ReadAllText(file))));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                // Ignore corrupt snapshot files.
            }
        }
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = name.Trim().Select(ch =>
            ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || Array.IndexOf(invalid, ch) >= 0
                ? '_'
                : ch).ToArray();
        return chars.Length > 0 ? new string(chars) : "snapshot";
    }
}

internal sealed class SpireLabRunTracker
{
    internal string RunId { get; } = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
    internal bool IsRecording { get; set; }
    internal int CapturedCount { get; set; }
    internal List<SpireLabRewardNode> Rewards { get; } = [];
    internal List<SpireLabCardEvent> Lineage { get; } = [];
    internal int NextRewardSeq { get; set; } = 1;
}

internal static class SpireLabRunRecording
{
    private static readonly ConditionalWeakTable<RunState, SpireLabRunTracker> RunTrackers = new();
    private static readonly ConditionalWeakTable<CardModel, string> CardUids = new();

    internal static SpireLabRunTracker GetOrCreateTracker(RunState runState) =>
        RunTrackers.GetValue(runState, _ => new SpireLabRunTracker
        {
            IsRecording = !SpireLabRunRegistry.IsLab(runState) && SpireLabSettings.Current.DefaultRecordNormalRuns
        });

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
