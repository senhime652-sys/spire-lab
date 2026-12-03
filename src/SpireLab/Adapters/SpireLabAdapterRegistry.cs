using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using SpireLab.Core;

namespace SpireLab.Adapters;

public sealed record SpireLabCombatAction(
    string Id,
    string LabelZh,
    string LabelEn,
    Func<Player, Task> Execute);

public interface ISpireLabCharacterAdapter
{
    string AdapterId { get; }
    string DisplayName { get; }
    string CharacterId { get; }
    bool IsAvailable { get; }
    bool IsTelemetrySafe { get; }
    string Status { get; }
    bool SupportsCombatControls(Player player);
    string? GetCombatStatusText(Player player, bool chinese);
    IReadOnlyList<SpireLabCombatAction> GetCombatActions(Player player);
    IReadOnlyList<SpireLabPresetEntry> GetBundledPresets();
}

internal sealed record SpireLabReflectionTarget(string TypeName, string MethodName);

internal sealed record SpireLabJsonCombatActionSpec(
    string Id,
    string LabelZh,
    string LabelEn,
    string TypeName,
    string MethodName,
    int? IntArg = null);

internal sealed record SpireLabJsonPresetSpec(string Name, SpireLabLoadoutPreset Preset);

internal sealed record SpireLabExternalAdapterConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        IncludeFields = true,
        WriteIndented = true,
        Converters = { new ModelIdConverter() }
    };

    private sealed class ModelIdConverter : System.Text.Json.Serialization.JsonConverter<MegaCrit.Sts2.Core.Models.ModelId>
    {
        public override MegaCrit.Sts2.Core.Models.ModelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            MegaCrit.Sts2.Core.Models.ModelId.Deserialize(reader.GetString()?.Trim().ToUpperInvariant()
                ?? throw new JsonException("Expected a CATEGORY.ENTRY model ID."));

        public override void Write(Utf8JsonWriter writer, MegaCrit.Sts2.Core.Models.ModelId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    public required string AdapterId { get; init; }
    public required string DisplayName { get; init; }
    public required string AssemblyName { get; init; }
    public required string CharacterId { get; init; }
    public SpireLabReflectionTarget? TelemetryHook { get; init; }
    public SpireLabReflectionTarget? StatusReader { get; init; }
    public List<SpireLabJsonCombatActionSpec> CombatActions { get; init; } = [];
    public List<SpireLabJsonPresetSpec> Presets { get; init; } = [];

    internal static SpireLabExternalAdapterConfig Parse(string json) =>
        JsonSerializer.Deserialize<SpireLabExternalAdapterConfig>(json, JsonOptions)
        ?? throw new JsonException("Expected a SpireLab external adapter config object.");
}

internal sealed class SpireLabJsonCharacterAdapter : ISpireLabCharacterAdapter
{
    private static readonly Harmony TelemetryHarmony = new("SpireLab.ExternalAdapterTelemetry");
    private static readonly HashSet<MethodBase> PatchedTelemetryMethods = [];

    private readonly SpireLabExternalAdapterConfig _config;
    private readonly MethodInfo? _statusMethod;
    private readonly List<(SpireLabJsonCombatActionSpec Spec, MethodInfo Method)> _actions = [];
    private readonly List<SpireLabPresetEntry> _presets = [];

    public string AdapterId => _config.AdapterId;
    public string DisplayName => _config.DisplayName;
    public string CharacterId { get; }
    public bool IsAvailable { get; }
    public bool IsTelemetrySafe { get; } = true;
    public string Status { get; }

    internal SpireLabJsonCharacterAdapter(SpireLabExternalAdapterConfig config)
    {
        _config = config;
        CharacterId = SpireLabLoadoutPreset.NormalizeCharacterId(config.CharacterId);

        foreach (SpireLabJsonPresetSpec spec in config.Presets)
        {
            try
            {
                spec.Preset.ValidateValues();
                if (SpireLabLoadoutPreset.NormalizeCharacterId(spec.Preset.CharacterId) == CharacterId)
                {
                    _presets.Add(new SpireLabPresetEntry(spec.Name, spec.Preset));
                }
            }
            catch (Exception error) when (error is ArgumentException or FormatException)
            {
                Log.Warn($"[SpireLab] Ignoring invalid preset '{spec.Name}' in adapter '{config.AdapterId}': {error.Message}");
            }
        }

        Assembly? asm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, config.AssemblyName, StringComparison.OrdinalIgnoreCase));
        if (asm == null)
        {
            IsAvailable = false;
            Status = $"{config.DisplayName}: assembly '{config.AssemblyName}' not loaded.";
            return;
        }

        IsAvailable = true;
        var notes = new List<string>();

        if (config.TelemetryHook != null)
        {
            MethodInfo? target = ResolveStaticMethod(asm, config.TelemetryHook.TypeName, config.TelemetryHook.MethodName);
            if (target == null)
            {
                IsTelemetrySafe = false;
                notes.Add($"telemetry hook {config.TelemetryHook.TypeName}.{config.TelemetryHook.MethodName} missing");
            }
            else if (PatchedTelemetryMethods.Add(target))
            {
                MethodInfo prefix = typeof(SpireLabJsonCharacterAdapter)
                    .GetMethod(nameof(SuppressLabTelemetryPrefix), BindingFlags.NonPublic | BindingFlags.Static)!;
                TelemetryHarmony.Patch(target, prefix: new HarmonyMethod(prefix));
                notes.Add("telemetry isolated");
            }
        }

        if (config.StatusReader != null)
        {
            _statusMethod = ResolveStaticMethod(asm, config.StatusReader.TypeName, config.StatusReader.MethodName);
            if (_statusMethod == null)
            {
                notes.Add($"status reader {config.StatusReader.MethodName} missing");
            }
        }

        foreach (SpireLabJsonCombatActionSpec spec in config.CombatActions)
        {
            MethodInfo? method = ResolveStaticMethod(asm, spec.TypeName, spec.MethodName);
            if (method != null)
            {
                _actions.Add((spec, method));
            }
            else
            {
                notes.Add($"action {spec.Id} missing");
            }
        }

        Status = notes.Count == 0
            ? $"{config.DisplayName}: active ({_actions.Count} actions, {_presets.Count} presets)."
            : $"{config.DisplayName}: {string.Join("; ", notes)}.";
    }

    public bool SupportsCombatControls(Player player) =>
        IsAvailable &&
        SpireLabLoadoutPreset.NormalizeCharacterId(player.Character.Id.ToString()) == CharacterId &&
        (_statusMethod != null || _actions.Count > 0);

    public string? GetCombatStatusText(Player player, bool chinese)
    {
        if (_statusMethod == null)
        {
            return null;
        }
        ParameterInfo[] parameters = _statusMethod.GetParameters();
        object? result = parameters.Length switch
        {
            0 => _statusMethod.Invoke(null, null),
            1 => _statusMethod.Invoke(null, [player]),
            _ => null
        };
        return result?.ToString();
    }

    public IReadOnlyList<SpireLabCombatAction> GetCombatActions(Player player) =>
        _actions.Select(item => new SpireLabCombatAction(
            item.Spec.Id,
            item.Spec.LabelZh,
            item.Spec.LabelEn,
            async p =>
            {
                ParameterInfo[] parameters = item.Method.GetParameters();
                object?[] args = parameters.Length switch
                {
                    0 => [],
                    1 => [p],
                    2 when item.Spec.IntArg.HasValue => [p, item.Spec.IntArg.Value],
                    _ => throw new InvalidOperationException($"Unsupported signature for action '{item.Spec.Id}'.")
                };
                object? res = item.Method.Invoke(null, args);
                if (res is Task task)
                {
                    await task;
                }
            })).ToList();

    public IReadOnlyList<SpireLabPresetEntry> GetBundledPresets() => _presets;

    private static MethodInfo? ResolveStaticMethod(Assembly assembly, string typeName, string methodName) =>
        assembly.GetType(typeName)?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == methodName && !m.IsGenericMethodDefinition);

    private static bool SuppressLabTelemetryPrefix() => !SpireLabRunRegistry.IsCurrentRunLab();
}

internal sealed class CthunBuiltinCharacterAdapter : ISpireLabCharacterAdapter
{
    public string AdapterId => "cthun_builtin";
    public string DisplayName => "CthunMod";
    public string CharacterId => "CHARACTER.CTHUNMOD-CTHUN_CHARACTER";
    public bool IsAvailable => CthunReflectionAdapter.IsAvailable;
    public bool IsTelemetrySafe => CthunReflectionAdapter.IsTelemetrySafe;
    public string Status => CthunReflectionAdapter.Status;

    public bool SupportsCombatControls(Player player) => CthunReflectionAdapter.SupportsCombatControls(player);

    public string? GetCombatStatusText(Player player, bool chinese)
    {
        (int awakening, int cultists) = CthunReflectionAdapter.GetCombatStatus(player);
        return chinese
            ? $"觉醒 {awakening}  |  仆从 {cultists}"
            : $"Awakening {awakening}  |  Cultists {cultists}";
    }

    public IReadOnlyList<SpireLabCombatAction> GetCombatActions(Player player) =>
    [
        new("summon_1", "+1 仆从", "+1 Cultist", p => CthunReflectionAdapter.TrySummonBaseCultistsAsync(p, 1, ready: true)),
        new("awaken_4", "+4 觉醒", "+4 Awakening", p => CthunReflectionAdapter.TryAddAwakeningAsync(p, 4))
    ];

    public IReadOnlyList<SpireLabPresetEntry> GetBundledPresets() => [];
}

public static class SpireLabAdapterRegistry
{
    private static readonly List<ISpireLabCharacterAdapter> Adapters = [];
    private static bool _initialized;

    public static string AdaptersDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SlayTheSpire2", "spire_lab", "adapters");

    public static IReadOnlyList<ISpireLabCharacterAdapter> All
    {
        get
        {
            EnsureInitialized();
            return Adapters;
        }
    }

    public static bool AllTelemetrySafe => All.All(a => a.IsTelemetrySafe);

    public static void Register(ISpireLabCharacterAdapter adapter)
    {
        EnsureInitialized();
        Adapters.RemoveAll(existing => existing.AdapterId.Equals(adapter.AdapterId, StringComparison.OrdinalIgnoreCase));
        Adapters.Add(adapter);
    }

    public static void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;
        CthunReflectionAdapter.InitializeAndSelfCheck();
        Adapters.Add(new CthunBuiltinCharacterAdapter());
        ScanJsonAdapters(AdaptersDirectory);
        ScanModsFolderAdapters();
    }

    internal static IReadOnlyList<SpireLabJsonCharacterAdapter> ScanJsonAdapters(string directory)
    {
        var loaded = new List<SpireLabJsonCharacterAdapter>();
        if (!Directory.Exists(directory))
        {
            return loaded;
        }
        foreach (string file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            TryLoadJsonAdapter(file, loaded);
        }
        return loaded;
    }

    private static void ScanModsFolderAdapters()
    {
        try
        {
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (string.IsNullOrEmpty(exeDir))
            {
                return;
            }
            string modsDir = Path.Combine(exeDir, "mods");
            if (!Directory.Exists(modsDir))
            {
                return;
            }
            foreach (string subDir in Directory.EnumerateDirectories(modsDir))
            {
                string manifest = Path.Combine(subDir, "spire_lab_adapter.json");
                if (File.Exists(manifest))
                {
                    TryLoadJsonAdapter(manifest, null);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Ignore inaccessible mod directories.
        }
    }

    private static void TryLoadJsonAdapter(string filePath, List<SpireLabJsonCharacterAdapter>? output)
    {
        try
        {
            SpireLabExternalAdapterConfig config = SpireLabExternalAdapterConfig.Parse(File.ReadAllText(filePath));
            var adapter = new SpireLabJsonCharacterAdapter(config);
            Adapters.RemoveAll(existing => existing.AdapterId.Equals(adapter.AdapterId, StringComparison.OrdinalIgnoreCase));
            Adapters.Add(adapter);
            output?.Add(adapter);
            SafeLogInfo($"[SpireLab] Loaded external character adapter '{adapter.AdapterId}' from {filePath}: {adapter.Status}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            SafeLogWarn($"[SpireLab] Could not load adapter '{filePath}': {error.Message}");
        }
    }

    private static void SafeLogInfo(string message)
    {
        if (ModEntry.IsolationInstalled)
        {
            Log.Info(message);
        }
    }

    private static void SafeLogWarn(string message)
    {
        if (ModEntry.IsolationInstalled)
        {
            Log.Warn(message);
        }
    }

    public static ISpireLabCharacterAdapter? FindForPlayer(Player player)
    {
        EnsureInitialized();
        string characterId = SpireLabLoadoutPreset.NormalizeCharacterId(player.Character.Id.ToString());
        return Adapters.FirstOrDefault(a => a.CharacterId == characterId && a.SupportsCombatControls(player));
    }

    internal static IReadOnlyList<SpireLabPresetEntry> GetBundledPresetsForCharacter(string characterId)
    {
        string normalized = SpireLabLoadoutPreset.NormalizeCharacterId(characterId);
        return Adapters
            .Where(a => a.CharacterId == normalized)
            .SelectMany(a => a.GetBundledPresets())
            .ToList();
    }

    public static string BuildStatusSummary(bool chinese)
    {
        EnsureInitialized();
        List<ISpireLabCharacterAdapter> active = Adapters.Where(a => a.IsAvailable).ToList();
        if (active.Count == 0)
        {
            return chinese
                ? "扩展角色映射：当前仅通用模式（支持原版及所有已加载角色；可通过 spire_lab_adapter.json 映射任意角色 MOD）"
                : "Character adapters: universal mode (supports all loaded characters; drop spire_lab_adapter.json to map custom mods)";
        }
        string names = string.Join(", ", active.Select(a => a.DisplayName));
        string telemetry = AllTelemetrySafe
            ? (chinese ? "遥测隔离正常" : "telemetry isolated")
            : (chinese ? "遥测自检异常" : "telemetry check failed");
        return chinese
            ? $"扩展角色映射已激活 ({active.Count})：{names}  ·  {telemetry}"
            : $"Active character adapters ({active.Count}): {names}  ·  {telemetry}";
    }
}
