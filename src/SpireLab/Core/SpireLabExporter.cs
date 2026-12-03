using System.Globalization;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Adapters;

namespace SpireLab.Core;

internal sealed record SpireLabCombatResultRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public DateTimeOffset TimestampUtc { get; init; }
    public required string CharacterId { get; init; }
    public required string EncounterId { get; init; }
    public string? Seed { get; init; }
    public int Ascension { get; init; }
    public bool Won { get; init; }
    public int RoundNumber { get; init; }
    public int EndingHp { get; init; }
    public int MaxHp { get; init; }
    public int DeckSize { get; init; }
    public List<string> Relics { get; init; } = [];
    public string? AdapterStatus { get; init; }

    internal string ToJsonLine() => JsonSerializer.Serialize(this, JsonOptions);

    internal static SpireLabCombatResultRecord? TryParseLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<SpireLabCombatResultRecord>(line, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record SpireLabExportResult(
    string MarkdownPath,
    string CsvPath,
    int CombatCount,
    int SnapshotCount,
    int BranchCount);

internal static class SpireLabExporter
{
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SlayTheSpire2", "spire_lab", "exports");

    internal static string ResultsFilePath(string exportDir) => Path.Combine(exportDir, "combat_results.jsonl");

    internal static void RecordCombatEnd(bool won)
    {
        try
        {
            RunState? run = RunManager.Instance.DebugOnlyGetState();
            if (run == null || !SpireLabRunRegistry.IsLab(run))
            {
                return;
            }
            Player? player = LocalContext.GetMe(run);
            if (player == null)
            {
                return;
            }

            string encounterId = CombatManager.Instance.DebugOnlyGetState()?.Encounter?.Id.ToString() ?? "UNKNOWN";
            int round = CombatManager.Instance.DebugOnlyGetState()?.RoundNumber ?? 0;

            string? adapterStatus = null;
            try
            {
                if (SpireLabAdapterRegistry.FindForPlayer(player) is { } adapter)
                {
                    adapterStatus = adapter.GetCombatStatusText(player, chinese: true);
                }
            }
            catch
            {
                // Ignore adapter read errors at combat end.
            }

            var record = new SpireLabCombatResultRecord
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                CharacterId = player.Character.Id.ToString(),
                EncounterId = encounterId,
                Seed = run.Rng.StringSeed,
                Ascension = run.AscensionLevel,
                Won = won,
                RoundNumber = round,
                EndingHp = player.Creature.CurrentHp,
                MaxHp = player.Creature.MaxHp,
                DeckSize = player.Deck.Cards.Count,
                Relics = player.Relics.Select(r => r.Id.Entry).ToList(),
                AdapterStatus = adapterStatus
            };

            AppendResult(DefaultDirectory, record);
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not record sandbox combat result: {error.Message}");
        }
    }

    internal static void AppendResult(string exportDir, SpireLabCombatResultRecord record)
    {
        Directory.CreateDirectory(exportDir);
        File.AppendAllText(ResultsFilePath(exportDir), record.ToJsonLine() + Environment.NewLine, Encoding.UTF8);
    }

    internal static IReadOnlyList<SpireLabCombatResultRecord> LoadResults(string exportDir)
    {
        string path = ResultsFilePath(exportDir);
        if (!File.Exists(path))
        {
            return [];
        }
        var results = new List<SpireLabCombatResultRecord>();
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            if (SpireLabCombatResultRecord.TryParseLine(line) is { } parsed)
            {
                results.Add(parsed);
            }
        }
        return results;
    }

    internal static SpireLabExportResult ExportAll(
        string? exportDir = null,
        string? snapshotsDir = null)
    {
        string targetDir = exportDir ?? DefaultDirectory;
        string snapDir = snapshotsDir ?? SpireLabSnapshotStore.DefaultDirectory;
        Directory.CreateDirectory(targetDir);

        IReadOnlyList<SpireLabCombatResultRecord> results = LoadResults(targetDir);
        IReadOnlyList<SpireLabSnapshotEntry> snapshots = SpireLabSnapshotStore.Scan(snapDir);
        int branchCount = snapshots.Count(e => !string.IsNullOrEmpty(e.Snapshot.ParentSnapshotId));
        int origSnapCount = snapshots.Count - branchCount;

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string csvPath = Path.Combine(targetDir, $"spire_lab_combat_results_{stamp}.csv");
        string mdPath = Path.Combine(targetDir, $"spire_lab_report_{stamp}.md");

        WriteCsv(csvPath, results);
        WriteMarkdown(mdPath, results, snapshots, origSnapCount, branchCount);

        return new SpireLabExportResult(mdPath, csvPath, results.Count, origSnapCount, branchCount);
    }

    private static void WriteCsv(string path, IReadOnlyList<SpireLabCombatResultRecord> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("timestamp_utc,character_id,encounter_id,seed,ascension,won,round_number,ending_hp,max_hp,deck_size,relics,adapter_status");
        foreach (SpireLabCombatResultRecord r in results)
        {
            sb.Append(Csv(r.TimestampUtc.ToString("O", CultureInfo.InvariantCulture))).Append(',')
              .Append(Csv(r.CharacterId)).Append(',')
              .Append(Csv(r.EncounterId)).Append(',')
              .Append(Csv(r.Seed ?? "")).Append(',')
              .Append(r.Ascension).Append(',')
              .Append(r.Won ? "1" : "0").Append(',')
              .Append(r.RoundNumber).Append(',')
              .Append(r.EndingHp).Append(',')
              .Append(r.MaxHp).Append(',')
              .Append(r.DeckSize).Append(',')
              .Append(Csv(string.Join(";", r.Relics))).Append(',')
              .AppendLine(Csv(r.AdapterStatus ?? ""));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static void WriteMarkdown(
        string path,
        IReadOnlyList<SpireLabCombatResultRecord> results,
        IReadOnlyList<SpireLabSnapshotEntry> snapshots,
        int origSnapCount,
        int branchCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Spire Lab 测试数据导出报告");
        sb.AppendLine();
        sb.AppendLine($"- 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- 沙盒战斗记录：{results.Count} 场");
        sb.AppendLine($"- 正常爬塔战前快照：{origSnapCount} 份（含反事实分叉 {branchCount} 份）");
        sb.AppendLine();

        sb.AppendLine("## 1. 沙盒战斗汇总（按角色 × 遭遇）");
        sb.AppendLine();
        if (results.Count == 0)
        {
            sb.AppendLine("暂无沙盒战斗记录。打完任意一场 Spire Lab 战斗后会自动写入 `combat_results.jsonl`。");
        }
        else
        {
            sb.AppendLine("| 角色 | 遭遇 | 场次 | 胜率 | 平均回合 | 平均剩余 HP |");
            sb.AppendLine("| --- | --- | ---: | ---: | ---: | ---: |");
            foreach (var group in results
                .GroupBy(r => (r.CharacterId, r.EncounterId))
                .OrderBy(g => g.Key.CharacterId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Key.EncounterId, StringComparer.OrdinalIgnoreCase))
            {
                int count = group.Count();
                double winRate = group.Count(r => r.Won) * 100.0 / count;
                double avgRounds = group.Average(r => r.RoundNumber);
                double avgHp = group.Average(r => r.EndingHp);
                sb.AppendLine($"| `{group.Key.CharacterId}` | `{group.Key.EncounterId}` | {count} | {winRate:F1}% | {avgRounds:F1} | {avgHp:F1} |");
            }
        }
        sb.AppendLine();

        sb.AppendLine("## 2. 历史选牌决策统计（来自已录制快照）");
        sb.AppendLine();
        var offeredCounts = new Dictionary<string, (int Offered, int Picked)>(StringComparer.OrdinalIgnoreCase);
        foreach (SpireLabSnapshotEntry entry in snapshots.Where(e => string.IsNullOrEmpty(e.Snapshot.ParentSnapshotId)))
        {
            foreach (SpireLabRewardNode reward in entry.Snapshot.RewardHistory)
            {
                for (int i = 0; i < reward.Options.Count; i++)
                {
                    string cardId = reward.Options[i].CardId;
                    offeredCounts.TryGetValue(cardId, out var stat);
                    stat.Offered++;
                    if (i == reward.PickedIndex)
                    {
                        stat.Picked++;
                    }
                    offeredCounts[cardId] = stat;
                }
            }
        }

        if (offeredCounts.Count == 0)
        {
            sb.AppendLine("暂无已录制的选牌决策数据。");
        }
        else
        {
            sb.AppendLine("| 卡牌 ID | 出现次数 | 抓取次数 | 抓取率 |");
            sb.AppendLine("| --- | ---: | ---: | ---: |");
            foreach (var kv in offeredCounts.OrderByDescending(k => k.Value.Picked).ThenByDescending(k => k.Value.Offered))
            {
                double pickRate = kv.Value.Offered > 0 ? kv.Value.Picked * 100.0 / kv.Value.Offered : 0;
                sb.AppendLine($"| `{kv.Key}` | {kv.Value.Offered} | {kv.Value.Picked} | {pickRate:F1}% |");
            }
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Csv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }
}
