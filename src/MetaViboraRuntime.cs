using System.Reflection;
using BepInEx.Logging;

namespace EoUser.MetaVibora;

internal static class MetaViboraRuntime
{
    private const BindingFlags AnyStatic =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static ManualLogSource _log;
    private static object _viperOwner;
    private static object _metamorphRole;
    private static bool _setupWarningLogged;

    public static void Install(HarmonyLib.Harmony harmony, ManualLogSource log)
    {
        _log = log;

        Type viperType = RuntimeAccess.FindType("ViperRole");
        MethodInfo initialize = RuntimeAccess.FindRoleMethod(viperType, "Initialize", 1);
        Patch(harmony, initialize, nameof(ViperInitializePostfix), true,
            "ViperRole.Initialize");

        MethodInfo niceName = RuntimeAccess.FindRoleMethod(viperType, "get_NiceName", 0);
        if (niceName != null && niceName.ReturnType == typeof(string))
            Patch(harmony, niceName, nameof(ViperNiceNamePostfix), true,
                "ViperRole.NiceName");

        _log.LogInfo("MetaVibora runtime hooks installed. Viper role assignment is not replaced.");
    }

    private static void Patch(
        HarmonyLib.Harmony harmony,
        MethodInfo original,
        string patchName,
        bool postfix,
        string label)
    {
        if (original == null)
        {
            _log.LogWarning($"Patch target not found: {label}");
            return;
        }

        MethodInfo patch = typeof(MetaViboraRuntime).GetMethod(
            patchName, BindingFlags.Static | BindingFlags.NonPublic);

        if (patch == null)
        {
            _log.LogError($"Patch method not found: {patchName}");
            return;
        }

        harmony.Patch(
            original,
            prefix: postfix ? null : new HarmonyLib.HarmonyMethod(patch),
            postfix: postfix ? new HarmonyLib.HarmonyMethod(patch) : null);

        _log.LogInfo($"Patched {label}: {original.DeclaringType?.FullName}.{original.Name}");
    }

    private static void ViperInitializePostfix(object __instance, object[] __args)
    {
        try
        {
            if (!RuntimeAccess.IsFreePlay() || __instance == null)
                return;

            object player = __args?.FirstOrDefault(RuntimeAccess.IsLocalPlayer)
                ?? RuntimeAccess.ReadMember(__instance, "Player");

            if (!RuntimeAccess.IsLocalPlayer(player))
                return;

            EnsureMetamorphButton(__instance, player);
        }
        catch (Exception ex)
        {
            _log.LogError($"Could not attach the Metamorfar ability to the local Viper: {ex}");
        }
    }

    private static void EnsureMetamorphButton(object viperRole, object player)
    {
        if (ReferenceEquals(_viperOwner, viperRole) && _metamorphRole != null)
            return;

        DestroyMetamorphRole();

        Type roleTypes = RuntimeAccess.FindType("RoleTypes");
        if (roleTypes == null)
        {
            WarnSetup("RoleTypes was not found.");
            return;
        }

        object shapeshifterEnum;
        try
        {
            shapeshifterEnum = Enum.Parse(roleTypes, "Shapeshifter", ignoreCase: true);
        }
        catch (Exception ex)
        {
            WarnSetup($"Could not resolve RoleTypes.Shapeshifter: {ex.Message}");
            return;
        }

        object prefab = RuntimeAccess.FindRoleInstance("ShapeshifterRole", shapeshifterEnum);
        if (prefab == null)
        {
            WarnSetup("The native ShapeshifterRole template was not available.");
            return;
        }

        object clone = InstantiateUnityObject(prefab);
        if (clone == null)
        {
            WarnSetup("Unity could not clone the native ShapeshifterRole template.");
            return;
        }

        try
        {
            MethodInfo initialize = RuntimeAccess.FindRoleMethod(
                clone.GetType(), "Initialize", 1);

            if (initialize == null ||
                !initialize.GetParameters()[0].ParameterType.IsInstanceOfType(player))
            {
                DestroyUnityObject(clone);
                WarnSetup("The cloned ShapeshifterRole has no compatible Initialize(PlayerControl) method.");
                return;
            }

            initialize.Invoke(clone, new[] { player });

            _viperOwner = viperRole;
            _metamorphRole = clone;

            _log.LogInfo(
                "MetaVibora: local Viper kept its original ViperRole. " +
                "A native ShapeshifterRole helper was initialized for the same player " +
                "to create the additional Metamorfar button.");
        }
        catch (TargetInvocationException ex)
        {
            DestroyUnityObject(clone);
            _log.LogError(
                $"Native ShapeshifterRole initialization failed: {ex.InnerException ?? ex}");
        }
        catch (Exception ex)
        {
            DestroyUnityObject(clone);
            _log.LogError($"Could not initialize the Metamorfar button: {ex}");
        }
    }

    private static object InstantiateUnityObject(object original)
    {
        try
        {
            Type unityObject = RuntimeAccess.FindType("UnityEngine.Object");
            if (unityObject == null)
                return null;

            MethodInfo instantiate = unityObject.GetMethods(AnyStatic)
                .Where(m => m.Name == "Instantiate" && !m.IsGenericMethod)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 1 &&
                           p[0].ParameterType.IsAssignableFrom(original.GetType());
                });

            return instantiate?.Invoke(null, new[] { original });
        }
        catch (Exception ex)
        {
            _log.LogError($"Unity Instantiate failed: {ex}");
            return null;
        }
    }

    private static void DestroyMetamorphRole()
    {
        if (_metamorphRole != null)
            DestroyUnityObject(_metamorphRole);

        _metamorphRole = null;
        _viperOwner = null;
    }

    private static void DestroyUnityObject(object value)
    {
        if (value == null)
            return;

        try
        {
            Type unityObject = RuntimeAccess.FindType("UnityEngine.Object");
            MethodInfo destroy = unityObject?.GetMethods(AnyStatic)
                .Where(m => m.Name == "Destroy" && !m.IsGenericMethod)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 1 &&
                           p[0].ParameterType.IsAssignableFrom(value.GetType());
                });

            destroy?.Invoke(null, new[] { value });
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not destroy the temporary ShapeshifterRole helper: {ex.Message}");
        }
    }

    private static void WarnSetup(string message)
    {
        if (_setupWarningLogged)
            return;

        _setupWarningLogged = true;
        _log.LogWarning($"Metamorfar button setup was skipped: {message}");
    }

    private static void ViperNiceNamePostfix(object __instance, ref string __result)
    {
        try
        {
            if (__instance != null &&
                RuntimeAccess.IsFreePlay() &&
                RuntimeAccess.IsLocalPlayer(RuntimeAccess.ReadMember(__instance, "Player")))
            {
                __result = "MetaVíbora";
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not update the local Viper role name: {ex.Message}");
        }
    }

    public static void Unload()
    {
        DestroyMetamorphRole();
        _setupWarningLogged = false;
    }
}
