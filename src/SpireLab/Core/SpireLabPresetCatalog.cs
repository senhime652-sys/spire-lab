using System.Text.Json;

namespace SpireLab.Core;

public sealed record SpireLabPresetEntry(string Name, SpireLabLoadoutPreset Preset);

internal static class SpireLabPresetCatalog
{
    internal static readonly string[] BuiltIns =
    [
        "vanilla_basic",
        "ironclad_strength",
        "cthun_mechanics",
        "cthun_legion",
        "cthun_sacrifice",
        "cthun_awakening",
        "cthun_insight",
        "cthun_ancient_boss"
    ];

    internal static string BuiltInDisplayLabel(string name, bool chinese) => name.ToLowerInvariant() switch
    {
        "vanilla_basic" => chinese ? "铁甲战士 · 基础验证 (vanilla_basic)" : "Ironclad · Basic (vanilla_basic)",
        "ironclad_strength" => chinese ? "铁甲战士 · 力量输出 (ironclad_strength)" : "Ironclad · Strength (ironclad_strength)",
        "cthun_mechanics" => chinese ? "克苏恩 · 核心机制混合 (cthun_mechanics)" : "C'Thun · Core Mechanics (cthun_mechanics)",
        "cthun_legion" => chinese ? "克苏恩 · 信徒军团铺场流 (cthun_legion)" : "C'Thun · Cultist Legion (cthun_legion)",
        "cthun_sacrifice" => chinese ? "克苏恩 · 血肉献祭殉道流 (cthun_sacrifice)" : "C'Thun · Flesh Sacrifice (cthun_sacrifice)",
        "cthun_awakening" => chinese ? "克苏恩 · 极速觉醒爆发流 (cthun_awakening)" : "C'Thun · Awakening Burst (cthun_awakening)",
        "cthun_insight" => chinese ? "克苏恩 · 洞察预兆控场流 (cthun_insight)" : "C'Thun · Insight & Omen (cthun_insight)",
        "cthun_ancient_boss" => chinese ? "克苏恩 · 古神完全体终局流 (cthun_ancient_boss)" : "C'Thun · Ancient Endgame (cthun_ancient_boss)",
        _ => name
    };

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SlayTheSpire2", "spire_lab", "presets");

    internal static string DirectoryForCharacter(string baseDirectory, string characterId)
    {
        string normalized = SpireLabLoadoutPreset.NormalizeCharacterId(characterId);
        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = normalized.ToLowerInvariant().Select(ch =>
            ch is '.' or ':' or '/' or '\\' or '*' or '?' or '"' or '<' or '>' or '|' || Array.IndexOf(invalid, ch) >= 0
                ? '_'
                : ch).ToArray();
        return Path.Combine(baseDirectory, "by_character", new string(chars));
    }

    internal static IReadOnlyList<SpireLabPresetEntry> Scan(string directory)
    {
        var presets = BuiltIns.Select(name => new SpireLabPresetEntry(name, SpireLabLoadoutPreset.Load(name))).ToList();
        var seen = new HashSet<string>(BuiltIns, StringComparer.OrdinalIgnoreCase);
        ScanDirectoryInto(directory, presets, seen, requiredCharacterId: null);
        return presets;
    }

    internal static IReadOnlyList<SpireLabPresetEntry> ScanForCharacter(string baseDirectory, string characterId)
    {
        string normalized = SpireLabLoadoutPreset.NormalizeCharacterId(characterId);
        var presets = new List<SpireLabPresetEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string name in BuiltIns)
        {
            SpireLabLoadoutPreset builtIn = SpireLabLoadoutPreset.Load(name);
            if (SpireLabLoadoutPreset.NormalizeCharacterId(builtIn.CharacterId) == normalized)
            {
                presets.Add(new SpireLabPresetEntry(name, builtIn));
                seen.Add(name);
            }
        }

        foreach (SpireLabPresetEntry adapterPreset in SpireLab.Adapters.SpireLabAdapterRegistry.GetBundledPresetsForCharacter(normalized))
        {
            if (seen.Add(adapterPreset.Name))
            {
                presets.Add(adapterPreset);
            }
        }

        // Character-scoped presets take priority; legacy root presets for the same character remain readable.
        ScanDirectoryInto(DirectoryForCharacter(baseDirectory, normalized), presets, seen, requiredCharacterId: normalized);
        ScanDirectoryInto(baseDirectory, presets, seen, requiredCharacterId: normalized);
        return presets;
    }

    internal static SpireLabPresetEntry SaveForCharacter(string baseDirectory, string name, SpireLabLoadoutPreset preset) =>
        Save(DirectoryForCharacter(baseDirectory, preset.CharacterId), name, preset);

    private static void ScanDirectoryInto(
        string directory,
        List<SpireLabPresetEntry> presets,
        HashSet<string> seen,
        string? requiredCharacterId)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (seen.Contains(name))
            {
                continue;
            }
            try
            {
                SpireLabLoadoutPreset preset = SpireLabLoadoutPreset.Load(file);
                Validate(preset);
                if (requiredCharacterId != null &&
                    SpireLabLoadoutPreset.NormalizeCharacterId(preset.CharacterId) != requiredCharacterId)
                {
                    continue;
                }
                presets.Add(new SpireLabPresetEntry(name, preset));
                seen.Add(name);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                JsonException or ArgumentException or InvalidOperationException or FormatException)
            {
                // An invalid custom file must not hide the remaining presets.
            }
        }
    }

    internal static SpireLabPresetEntry Save(string directory, string name, SpireLabLoadoutPreset preset)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            BuiltIns.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Enter a valid custom preset name.", nameof(name));
        }

        Validate(preset);
        string json = preset.ToJson();
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name + ".json");
        string pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(pending, json);
            File.Move(pending, path);
        }
        finally
        {
            File.Delete(pending);
        }
        return new SpireLabPresetEntry(name, preset);
    }

    private static void Validate(SpireLabLoadoutPreset preset)
    {
        preset.ValidateValues();
        _ = SpireLabLoadoutPreset.ParseId(preset.CharacterId, "CHARACTER");
        _ = SpireLabLoadoutPreset.ParseId(preset.EncounterId, "ENCOUNTER");
    }
}
