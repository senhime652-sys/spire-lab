using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Core;

namespace SpireLab.Adapters;

internal static class CthunReflectionAdapter
{
    private const string MissingModMessage = "CthunMod not loaded; CthunLabAdapter disabled.";
    private const string Source = "SpireLab";
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Assembly? _checkedAssembly;
    private static Bindings? _bindings;
    private static bool _reportedAbsent;

    internal static string Status { get; private set; } = MissingModMessage;
    internal static bool IsAvailable => _bindings != null;
    internal static bool IsTelemetrySafe { get; private set; } = true;
    internal static bool IsMutatingCombat { get; private set; }

    internal static void InitializeAndSelfCheck()
    {
        Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(candidate => candidate.GetName().Name == "CthunMod");
        if (assembly == null)
        {
            if (!_reportedAbsent)
            {
                Log.Info($"[SpireLab] {MissingModMessage}");
                _reportedAbsent = true;
            }
            return;
        }
        if (assembly == _checkedAssembly)
        {
            return;
        }

        _checkedAssembly = assembly;
        IsTelemetrySafe = false;
        try
        {
            MethodInfo target = ResolveTelemetry(assembly);
            ModEntry.Harmony.Patch(target, prefix: new HarmonyMethod(
                typeof(CthunReflectionAdapter), nameof(SuppressLabTelemetry)));
            IsTelemetrySafe = true;
        }
        catch (Exception ex)
        {
            Status = $"CthunMod telemetry isolation failed: {ex.Message}";
            Log.Error($"[SpireLab] {Status}");
        }

        try
        {
            _bindings = ResolveFormation(assembly);
            if (IsTelemetrySafe)
            {
                Status = "CthunMod self-check passed. Lab telemetry isolation active.";
                Log.Info($"[SpireLab] {Status}");
            }
        }
        catch (Exception ex)
        {
            string telemetry = IsTelemetrySafe ? "Lab telemetry isolation active." : Status;
            Status = $"CthunMod formation self-check failed: {ex.Message} {telemetry}";
            Log.Error($"[SpireLab] {Status}");
        }
    }

    private static bool SuppressLabTelemetry(RunState __0)
    {
        if (!SpireLabRunRegistry.IsLab(__0))
        {
            return true;
        }

        Log.Info("[SpireLab] CthunMod telemetry isolated. Suppressing StartRun for the lab.");
        return false;
    }

    internal static string GetStatusSummary(Player player)
    {
        (int awakening, int living) = GetCombatStatus(player);
        return $"CthunMod: Awakening={awakening}, living cultists={living}.";
    }

    internal static bool SupportsCombatControls(Player player) =>
        IsTelemetrySafe && _bindings?.Character.IsInstanceOfType(player.Character) == true;

    internal static (int Awakening, int Cultists) GetCombatStatus(Player player)
    {
        Bindings bindings = RequireCombat(player);
        object? formation = bindings.Get.Invoke(null, [player]);
        int living = formation == null ? 0 : (int)bindings.LivingCount.GetValue(formation)!;
        int awakening = (int)bindings.Awakening.Invoke(null, [player])!;
        return (awakening, living);
    }

    internal static Task TryAddAwakeningAsync(Player player, int count)
    {
        Bindings bindings = RequireCombat(player);
        int awakening = (int)bindings.Awakening.Invoke(null, [player])!;
        if (count <= 0 || count > int.MaxValue - awakening)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Provide a positive awakening amount within the supported range.");
        }
        return RunMutation(player, bindings.AddAwakening, [new BlockingPlayerChoiceContext(), player, count, Source]);
    }

    internal static Task TrySummonBaseCultistsAsync(Player player, int count, bool ready)
    {
        Bindings bindings = RequireCombat(player);
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Provide a positive cultist count.");
        }

        // The original summon routine allocates one factory per request before checking formation space.
        int capacity = (int)bindings.Capacity.Invoke(null, [player])!;
        return RunMutation(player, bindings.Summon, [player, Source, Math.Min(count, capacity), ready, null, null]);
    }

    internal static void ClearFormation()
    {
        try
        {
            _bindings?.Clear.Invoke(null, null);
        }
        catch (Exception ex)
        {
            Log.Error($"[SpireLab] Could not clear the CthunMod formation: {ex}");
        }
    }

    private static Bindings RequireCombat(Player player)
    {
        Bindings bindings = _bindings ?? throw new InvalidOperationException(Status);
        if (!SpireLabRunRegistry.IsCurrentRunLab() || SpireLabLauncher.IsLaunching ||
            SpireLabLauncher.IsReturningToMenu ||
            !CombatManager.Instance.IsInProgress || !player.Creature.IsAlive ||
            !bindings.Character.IsInstanceOfType(player.Character))
        {
            throw new InvalidOperationException("Use lab_cthun during a live SpireLab fight as Cthun.");
        }

        return bindings;
    }

    private static async Task RunMutation(Player player, MethodInfo method, object?[] args)
    {
        if (IsMutatingCombat || CombatManager.Instance.PlayerActionsDisabled)
        {
            throw new InvalidOperationException("Wait until the current action finishes and the player can act.");
        }

        IsMutatingCombat = true;
        try
        {
            await (Task)method.Invoke(null, args)!;
            Log.Info($"[SpireLab] {GetStatusSummary(player)}");
        }
        catch (Exception ex)
        {
            Log.Error($"[SpireLab] CthunMod command failed: {ex}");
        }
        finally
        {
            IsMutatingCombat = false;
        }
    }

    internal sealed record Bindings(
        Type Character, MethodInfo Get, MethodInfo Awakening, MethodInfo Clear,
        PropertyInfo LivingCount, MethodInfo AddAwakening, MethodInfo Summon, MethodInfo Capacity);

    internal static MethodInfo ResolveTelemetry(Assembly assembly) =>
        RequireMethod(RequireType(assembly, "CthunMod.Telemetry.CombatTelemetryLogger"),
            "StartRun", typeof(void), typeof(RunState), typeof(long));

    internal static Bindings ResolveFormation(Assembly assembly)
    {
        Type character = RequireType(assembly, "CthunMod.Character.CthunCharacter");
        Type manager = RequireType(assembly, "CthunMod.Combat.CultistFormationManager");
        Type state = RequireType(assembly, "CthunMod.Combat.CultistFormationState");
        Type pet = RequireType(assembly, "CthunMod.Entities.BaseCultistPet");

        PropertyInfo? livingCount = state.GetProperty("LivingCount", InstanceMembers);
        if (livingCount?.PropertyType != typeof(int) || livingCount.GetGetMethod(nonPublic: true) == null)
        {
            throw new MissingMemberException(state.FullName, "LivingCount");
        }

        MethodInfo? summon = manager.GetMethods(StaticMembers)
            .Where(method => method.Name == "SummonCultistsAsync" && method.IsGenericMethodDefinition &&
                method.GetGenericArguments().Length == 1)
            .Select(method => method.MakeGenericMethod(pet))
            .SingleOrDefault(method => method.ReturnType == typeof(Task) &&
                method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(
                    [typeof(Player), typeof(string), typeof(int), typeof(bool), typeof(int?), typeof(Action<>).MakeGenericType(pet)]));
        if (summon == null)
        {
            throw new MissingMethodException(manager.FullName, "SummonCultistsAsync<TPet>");
        }

        return new Bindings(character,
            RequireMethod(manager, "Get", state, typeof(Player)),
            RequireMethod(manager, "Awakening", typeof(int), typeof(Player)),
            RequireMethod(manager, "Clear", typeof(void)),
            livingCount,
            RequireMethod(manager, "AddDirectAwakeningAsync", typeof(Task),
                typeof(PlayerChoiceContext), typeof(Player), typeof(int), typeof(string)),
            summon,
            RequireMethod(manager, "CapacityFor", typeof(int), typeof(Player)));
    }

    private static Type RequireType(Assembly assembly, string name) =>
        assembly.GetType(name) ?? throw new TypeLoadException($"Missing reflected type {name}.");

    private static MethodInfo RequireMethod(Type type, string name, Type returnType, params Type[] parameters)
    {
        MethodInfo? method = type.GetMethod(name, StaticMembers, binder: null, types: parameters, modifiers: null);
        if (method?.ReturnType != returnType)
        {
            throw new MissingMethodException(type.FullName, $"{name}({string.Join(", ", parameters.Select(type => type.Name))})");
        }

        return method;
    }
}
