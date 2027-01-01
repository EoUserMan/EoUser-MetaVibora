using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace EoUser.MetaVibora;

internal static class MetaViboraPatches
{
    private static ManualLogSource _log;
    private static bool _missingViperRoleLogged;
    private static bool _missingRoleHookLogged;

    public static void Install(Harmony harmony, ManualLogSource log)
    {
        _log = log;

        Type playerControl = RuntimeAccess.FindType("PlayerControl");
        Type roleManager = RuntimeAccess.FindType("RoleManager");
        Type shapeshifterRole = RuntimeAccess.FindType("ShapeshifterRole");

        if (roleManager != null)
        {
            MethodInfo setRole = roleManager.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return m.Name == "SetRole" && p.Length == 2 &&
                           p[1].ParameterType.IsEnum &&
                           p[1].ParameterType.Name.Contains("RoleTypes", StringComparison.Ordinal);
                });

            Patch(harmony, setRole, nameof(RoleManagerSetRolePrefix), "RoleManager.SetRole");
        }

        if (playerControl != null)
        {
            MethodInfo rpcSetRole = playerControl.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return m.Name == "RpcSetRole" && p.Length == 2 &&
                           p[0].ParameterType.IsEnum &&
                           p[0].ParameterType.Name.Contains("RoleTypes", StringComparison.Ordinal);
                });

            Patch(harmony, rpcSetRole, nameof(PlayerRpcSetRolePrefix), "PlayerControl.RpcSetRole");
        }

        MethodInfo killSetup = RuntimeAccess.FindRoleMethod(shapeshifterRole, "KillAnimSpecialSetup", 3);
        Patch(harmony, killSetup, nameof(ShapeshifterKillSetupPrefix), "ShapeshifterRole.KillAnimSpecialSetup");

        MethodInfo niceNameGetter = RuntimeAccess.FindRoleMethod(shapeshifterRole, "get_NiceName", 0);
        if (niceNameGetter != null && niceNameGetter.ReturnType == typeof(string))
            Patch(harmony, niceNameGetter, nameof(NiceNamePostfix), "ShapeshifterRole.NiceName");

        if (setRole == null && rpcSetRole == null)
        {
            _missingRoleHookLogged = true;
            _log.LogWarning("Could not find a supported role-assignment method. Role conversion is disabled for this game build.");
        }

        if (killSetup == null)
            _log.LogWarning("Could not find the inherited kill setup method. Viper dissolve integration is not active.");

        _log.LogInfo("MetaVibora patches installed.");
    }

    private static void Patch(Harmony harmony, MethodInfo original, string patchName, string label)
    {
        if (original == null)
        {
            _log.LogWarning($"Patch target not found: {label}");
            return;
        }

        MethodInfo patch = typeof(MetaViboraPatches).GetMethod(
            patchName,
            BindingFlags.Static | BindingFlags.NonPublic);

        if (patch == null)
        {
            _log.LogError($"Patch method not found: {patchName}");
            return;
        }

        harmony.Patch(original, prefix: patchName.EndsWith("Postfix", StringComparison.Ordinal)
            ? null
            : new HarmonyMethod(patch),
            postfix: patchName.EndsWith("Postfix", StringComparison.Ordinal)
            ? new HarmonyMethod(patch)
            : null);

        _log.LogInfo($"Patched {label}.");
    }

    private static void RoleManagerSetRolePrefix(object[] __args)
    {
        if (__args == null || __args.Length < 2)
            return;

        TryConvertLocalViper(__args[0], __args, 1);
    }

    private static void PlayerRpcSetRolePrefix(object __instance, object[] __args)
    {
        if (__args == null || __args.Length < 1)
            return;

        TryConvertLocalViper(__instance, __args, 0);
    }

    private static void TryConvertLocalViper(object player, object[] args, int roleIndex)
    {
        try
        {
            if (!RuntimeAccess.IsFreePlay() || !RuntimeAccess.IsLocalPlayer(player))
                return;

            object requestedRole = args[roleIndex];
            if (requestedRole == null ||
                !string.Equals(requestedRole.ToString(), "Viper", StringComparison.OrdinalIgnoreCase))
                return;

            Type enumType = requestedRole.GetType();
            object shapeshifter = Enum.Parse(enumType, "Shapeshifter", ignoreCase: true);
            args[roleIndex] = shapeshifter;

            _log.LogInfo("FreePlay: local Viper assignment converted to Shapeshifter. Viper dissolve will be applied by the kill hook.");
        }
        catch (Exception ex)
        {
            _log.LogError($"Could not convert local Viper role: {ex}");
        }
    }

    private static void ShapeshifterKillSetupPrefix(object __instance, object[] __args)
    {
        try
        {
            if (__instance == null || __args == null || __args.Length < 3)
                return;

            if (!RuntimeAccess.IsFreePlay() ||
                !string.Equals(__instance.GetType().Name, "ShapeshifterRole", StringComparison.Ordinal))
                return;

            object rolePlayer = RuntimeAccess.ReadMember(__instance, "Player");
            if (!RuntimeAccess.IsLocalPlayer(rolePlayer) || !RuntimeAccess.IsLocalPlayer(__args[1]))
                return;

            Type viperType = RuntimeAccess.FindType("ViperRole");
            object viperRole = RuntimeAccess.FindRoleInstance("ViperRole");
            if (viperType == null || viperRole == null)
            {
                if (!_missingViperRoleLogged)
                {
                    _missingViperRoleLogged = true;
                    _log.LogWarning("ViperRole runtime object was not found. Shapeshifter remains usable, but Viper dissolve cannot be invoked yet.");
                }
                return;
            }

            MethodInfo viperKillSetup = RuntimeAccess.FindRoleMethod(viperType, "KillAnimSpecialSetup", 3);
            if (viperKillSetup == null)
            {
                _log.LogWarning("ViperRole.KillAnimSpecialSetup was not found.");
                return;
            }

            // Invoke the game's own Viper implementation so it creates/configures
            // the native ViperDeadBody effect rather than drawing a custom effect.
            viperKillSetup.Invoke(viperRole, __args);
        }
        catch (TargetInvocationException ex)
        {
            _log.LogError($"Viper dissolve invocation failed: {ex.InnerException ?? ex}");
        }
        catch (Exception ex)
        {
            _log.LogError($"Viper dissolve hook failed: {ex}");
        }
    }

    private static void NiceNamePostfix(object __instance, ref string __result)
    {
        try
        {
            if (__instance != null &&
                string.Equals(__instance.GetType().Name, "ShapeshifterRole", StringComparison.Ordinal) &&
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