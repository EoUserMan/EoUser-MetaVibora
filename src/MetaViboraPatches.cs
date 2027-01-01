using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace EoUser.MetaVibora;

internal static class MetaViboraPatches
{
    private static ManualLogSource _log;
    private static bool _missingViperRoleLogged;
    private static bool _missingKillHookLogged;

    public static void Install(Harmony harmony, ManualLogSource log)
    {
        _log = log;

        Type playerControl = RuntimeAccess.FindType("PlayerControl");
        Type roleManager = RuntimeAccess.FindType("RoleManager");
        Type shapeshifterRole = RuntimeAccess.FindType("ShapeshifterRole");

        // RoleManager.SetRole has differed between game builds. Find the RoleTypes
        // argument by its type instead of assuming it is argument 1.
        MethodInfo setRole = roleManager?.GetMethods(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m =>
            {
                ParameterInfo[] p = m.GetParameters();
                return m.Name == "SetRole" &&
                       p.Length == 2 &&
                       p.Any(x => IsRoleTypes(x.ParameterType));
            });

        Patch(harmony, setRole, nameof(RoleManagerSetRolePrefix), "RoleManager.SetRole");

        // RpcSetRole is the second assignment path used by PlayerControl.
        MethodInfo rpcSetRole = playerControl?.GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m =>
            {
                ParameterInfo[] p = m.GetParameters();
                return m.Name == "RpcSetRole" &&
                       p.Length == 2 &&
                       p.Any(x => IsRoleTypes(x.ParameterType));
            });

        Patch(harmony, rpcSetRole, nameof(PlayerRpcSetRolePrefix), "PlayerControl.RpcSetRole");

        // The Shapeshifter keeps its original native transform ability.
        // Viper's original special ability is its kill/body-dissolve behavior:
        // it is invoked from KillAnimSpecialSetup, not a separate ability button.
        MethodInfo killSetup = RuntimeAccess.FindRoleMethod(
            shapeshifterRole, "KillAnimSpecialSetup", 3);
        Patch(harmony, killSetup, nameof(ShapeshifterKillSetupPrefix),
            "ShapeshifterRole.KillAnimSpecialSetup");

        MethodInfo niceNameGetter = RuntimeAccess.FindRoleMethod(
            shapeshifterRole, "get_NiceName", 0);
        if (niceNameGetter != null && niceNameGetter.ReturnType == typeof(string))
            Patch(harmony, niceNameGetter, nameof(NiceNamePostfix),
                "ShapeshifterRole.NiceName");

        if (setRole == null)
            _log.LogWarning("RoleManager.SetRole(RoleTypes, ...) was not found; the RPC assignment hook will be used if available.");

        if (rpcSetRole == null)
            _log.LogWarning("PlayerControl.RpcSetRole(...RoleTypes...) was not found.");

        if (killSetup == null)
            _log.LogWarning("Could not find the Shapeshifter kill setup hook. The Viper dissolve behavior cannot be combined on this build.");

        _log.LogInfo("MetaVibora patches installed.");
    }

    private static bool IsRoleTypes(Type type)
        => type != null && type.IsEnum &&
           type.Name.Contains("RoleTypes", StringComparison.Ordinal);

    private static void Patch(
        Harmony harmony, MethodInfo original, string patchName, string label)
    {
        if (original == null)
        {
            _log.LogWarning($"Patch target not found: {label}");
            return;
        }

        MethodInfo patch = typeof(MetaViboraPatches).GetMethod(
            patchName, BindingFlags.Static | BindingFlags.NonPublic);

        if (patch == null)
        {
            _log.LogError($"Patch method not found: {patchName}");
            return;
        }

        bool isPostfix = patchName.EndsWith("Postfix", StringComparison.Ordinal);
        harmony.Patch(
            original,
            prefix: isPostfix ? null : new HarmonyMethod(patch),
            postfix: isPostfix ? new HarmonyMethod(patch) : null);

        _log.LogInfo($"Patched {label}: {original.DeclaringType?.FullName}.{original.Name}");
    }

    private static void RoleManagerSetRolePrefix(object __instance, object[] __args)
        => TryConvertLocalViper(__instance, __args, "RoleManager.SetRole");

    private static void PlayerRpcSetRolePrefix(object __instance, object[] __args)
        => TryConvertLocalViper(__instance, __args, "PlayerControl.RpcSetRole");

    private static void TryConvertLocalViper(
        object __instance, object[] args, string source)
    {
        try
        {
            if (!RuntimeAccess.IsFreePlay() || args == null)
                return;

            int roleIndex = Array.FindIndex(args, value =>
                value != null && IsRoleTypes(value.GetType()));

            if (roleIndex < 0)
                return;

            // The player can be the method instance (RpcSetRole) or another argument
            // (RoleManager.SetRole). Check both shapes instead of assuming an order.
            bool isLocalAssignment = RuntimeAccess.IsLocalPlayer(__instance);
            for (int i = 0; i < args.Length && !isLocalAssignment; i++)
            {
                if (i != roleIndex)
                    isLocalAssignment = RuntimeAccess.IsLocalPlayer(args[i]);
            }

            if (!isLocalAssignment)
                return;

            object requestedRole = args[roleIndex];
            if (!string.Equals(requestedRole.ToString(), "Viper",
                    StringComparison.OrdinalIgnoreCase))
                return;

            object shapeshifter = Enum.Parse(
                requestedRole.GetType(), "Shapeshifter", ignoreCase: true);
            args[roleIndex] = shapeshifter;

            _log.LogInfo(
                $"FreePlay: local Viper assignment intercepted through {source}; " +
                "using Shapeshifter's native transform and adding Viper's native kill dissolve.");
        }
        catch (Exception ex)
        {
            _log.LogError($"Could not combine local Viper assignment through {source}: {ex}");
        }
    }

    private static void ShapeshifterKillSetupPrefix(
        object __instance, object[] __args)
    {
        try
        {
            if (__instance == null || __args == null || __args.Length != 3)
                return;

            if (!RuntimeAccess.IsFreePlay() ||
                !string.Equals(__instance.GetType().Name, "ShapeshifterRole",
                    StringComparison.Ordinal))
                return;

            // The local player must be one of the PlayerControl arguments (the killer).
            bool localPlayerIsInvolved = __args.Any(RuntimeAccess.IsLocalPlayer);
            if (!localPlayerIsInvolved)
                return;

            Type viperType = RuntimeAccess.FindType("ViperRole");
            object viperRole = RuntimeAccess.FindRoleInstance("ViperRole");
            if (viperType == null || viperRole == null)
            {
                if (!_missingViperRoleLogged)
                {
                    _missingViperRoleLogged = true;
                    _log.LogWarning(
                        "The game's ViperRole object was not available. " +
                        "The transform ability stays native, but dissolve cannot run.");
                }
                return;
            }

            MethodInfo viperKillSetup = RuntimeAccess.FindRoleMethod(
                viperType, "KillAnimSpecialSetup", 3);
            if (viperKillSetup == null)
            {
                if (!_missingKillHookLogged)
                {
                    _missingKillHookLogged = true;
                    _log.LogWarning("ViperRole.KillAnimSpecialSetup was not found.");
                }
                return;
            }

            // Reuse the original Viper setup and its original arguments. The method
            // configures the game's ViperDeadBody; no custom dissolve animation is made.
            viperKillSetup.Invoke(viperRole, __args);
            _log.LogDebug("Applied the original Viper dissolve setup to the local Shapeshifter kill.");
        }
        catch (TargetInvocationException ex)
        {
            _log.LogError($"Original Viper dissolve setup failed: {ex.InnerException ?? ex}");
        }
        catch (Exception ex)
        {
            _log.LogError($"Viper dissolve integration failed: {ex}");
        }
    }

    private static void NiceNamePostfix(object __instance, ref string __result)
    {
        try
        {
            if (__instance != null &&
                string.Equals(__instance.GetType().Name, "ShapeshifterRole",
                    StringComparison.Ordinal) &&
                RuntimeAccess.IsFreePlay() &&
                RuntimeAccess.IsLocalPlayer(RuntimeAccess.ReadMember(__instance, "Player")))
            {
                __result = "MetaVíbora";
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not update local role display name: {ex.Message}");
        }
    }
}
