using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;

namespace EoUser.MetaVibora;

internal static class MetaViboraRuntime
{
    private const BindingFlags AnyInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyStatic =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private enum SecondaryMode
    {
        None,
        ViperGetsShapeshifter,
        ShapeshifterGetsViper
    }

    private static ManualLogSource _log;
    private static object _activeRole;
    private static object _shapeshifterPrefab;
    private static object _viperPrefab;
    private static object _metamorphSettings;
    private static object _viperSettings;
    private static object _viperDeadBodyPrefab;
    private static object _pendingViperKillTargetId;
    private static float _pendingViperKillExpiresAt;
    private static float _shapeCooldownRemaining;
    private static float _shapeDurationRemaining;
    private static float _viperCopyCooldownRemaining;
    private static bool _shapeVisualActive;
    private static bool _allowMetaShiftCheck;
    private static bool _setupWarningLogged;
    private static SecondaryMode _mode;

    public static void Install(HarmonyLib.Harmony harmony, ManualLogSource log)
    {
        _log = log;

        Type viperType = RuntimeAccess.FindType("ViperRole");
        Type shapeshifterType = RuntimeAccess.FindType("ShapeshifterRole");
        Type roleBehaviourType = RuntimeAccess.FindType("RoleBehaviour");
        Type playerControlType = RuntimeAccess.FindType("PlayerControl");
        Type gameManagerType = RuntimeAccess.FindType("GameManager");

        Patch(harmony, RuntimeAccess.FindRoleMethod(viperType, "Initialize", 1),
            null, nameof(ViperInitializePostfix), "ViperRole.Initialize");
        Patch(harmony, RuntimeAccess.FindRoleMethod(shapeshifterType, "Initialize", 1),
            null, nameof(ShapeshifterInitializePostfix), "ShapeshifterRole.Initialize");

        Patch(harmony, RuntimeAccess.FindRoleMethod(roleBehaviourType, "UseSecondaryAbility", 0),
            nameof(SecondaryAbilityPrefix), null, "RoleBehaviour.UseSecondaryAbility");
        Patch(harmony, RuntimeAccess.FindRoleMethod(playerControlType, "CmdCheckShapeshift", 2),
            nameof(CmdCheckShapeshiftPrefix), nameof(CmdCheckShapeshiftPostfix),
            "PlayerControl.CmdCheckShapeshift");
        Patch(harmony, RuntimeAccess.FindRoleMethod(playerControlType, "CheckShapeshift", 2),
            nameof(CheckShapeshiftPrefix), nameof(CheckShapeshiftPostfix),
            "PlayerControl.CheckShapeshift");
        PatchTranspiler(harmony,
            RuntimeAccess.FindRoleMethod(playerControlType, "Shapeshift", 2),
            nameof(ShapeshiftTranspiler), "PlayerControl.Shapeshift");
        Patch(harmony, RuntimeAccess.FindRoleMethod(roleBehaviourType, "KillAnimSpecialSetup", 3),
            null, nameof(KillAnimSpecialSetupPostfix), "RoleBehaviour.KillAnimSpecialSetup");
        Patch(harmony, RuntimeAccess.FindRoleMethod(gameManagerType, "GetDeadBody", 1),
            nameof(GetDeadBodyPrefix), null, "GameManager.GetDeadBody");

        MethodInfo update = RuntimeAccess.FindRoleMethod(playerControlType, "FixedUpdate", 0);
        if (update == null)
            update = RuntimeAccess.FindRoleMethod(RuntimeAccess.FindType("HudManager"), "Update", 0);
        Patch(harmony, update, null, nameof(UpdatePostfix), "PlayerControl.FixedUpdate / HudManager.Update");

        MethodInfo viperNiceName = RuntimeAccess.FindRoleMethod(viperType, "get_NiceName", 0);
        if (viperNiceName != null && viperNiceName.ReturnType == typeof(string))
            Patch(harmony, viperNiceName, null, nameof(ViperNiceNamePostfix), "ViperRole.NiceName");

        _log.LogInfo("MetaVibora hooks installed. No role component is cloned or initialized.");
    }

    private static void Patch(
        HarmonyLib.Harmony harmony,
        MethodInfo original,
        string prefixName,
        string postfixName,
        string label)
    {
        if (original == null)
        {
            _log.LogWarning($"Patch target not found: {label}");
            return;
        }

        HarmonyLib.HarmonyMethod prefix = CreatePatchMethod(prefixName);
        HarmonyLib.HarmonyMethod postfix = CreatePatchMethod(postfixName);
        try
        {
            harmony.Patch(original, prefix: prefix, postfix: postfix);
            _log.LogInfo($"Patched {label}: {original.DeclaringType?.FullName}.{original.Name}");
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not apply hook {label}: {ex.GetBaseException().Message}");
        }
    }

    private static void PatchTranspiler(
        HarmonyLib.Harmony harmony,
        MethodInfo original,
        string transpilerName,
        string label)
    {
        if (original == null)
        {
            _log.LogWarning($"Transpiler target not found: {label}");
            return;
        }

        MethodInfo transpiler = typeof(MetaViboraRuntime).GetMethod(
            transpilerName, BindingFlags.Static | BindingFlags.NonPublic);

        if (transpiler == null)
        {
            _log.LogError($"Transpiler method not found: {transpilerName}");
            return;
        }

        try
        {
            harmony.Patch(original, transpiler: new HarmonyLib.HarmonyMethod(transpiler));
            _log.LogInfo($"Transpiler installed: {label}");
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not install transpiler {label}: {ex.GetBaseException().Message}");
        }
    }

    private static IEnumerable<HarmonyLib.CodeInstruction> ShapeshiftTranspiler(
        IEnumerable<HarmonyLib.CodeInstruction> instructions)
    {
        Type shapeshifterType = RuntimeAccess.FindType("ShapeshifterRole");
        MethodInfo originalSetEvidence = RuntimeAccess.FindRoleMethod(
            shapeshifterType, "SetEvidence", 0);
        MethodInfo safeSetEvidence = typeof(MetaViboraRuntime).GetMethod(
            nameof(SafeSetEvidence), AnyStatic);

        foreach (HarmonyLib.CodeInstruction instruction in instructions)
        {
            if (originalSetEvidence != null &&
                instruction.operand is MethodInfo called &&
                called.Name == originalSetEvidence.Name &&
                called.DeclaringType == originalSetEvidence.DeclaringType)
            {
                yield return new HarmonyLib.CodeInstruction(OpCodes.Call, safeSetEvidence);
                continue;
            }

            yield return instruction;
        }
    }

    private static void SafeSetEvidence(object role)
    {
        if (role == null || !string.Equals(
            role.GetType().Name, "ShapeshifterRole", StringComparison.Ordinal))
            return;

        InvokeBest(role, "SetEvidence");
    }

    private static HarmonyLib.HarmonyMethod CreatePatchMethod(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        MethodInfo method = typeof(MetaViboraRuntime).GetMethod(
            name, BindingFlags.Static | BindingFlags.NonPublic);

        if (method == null)
            _log.LogError($"Patch method not found: {name}");

        return method == null ? null : new HarmonyLib.HarmonyMethod(method);
    }

    private static void ViperInitializePostfix(object __instance, object[] __args)
    {
        object player = __args?.FirstOrDefault(RuntimeAccess.IsLocalPlayer)
            ?? RuntimeAccess.ReadMember(__instance, "Player");

        if (!RuntimeAccess.IsFreePlay() || !RuntimeAccess.IsLocalPlayer(player))
            return;

        ConfigureSecondary(__instance, player, SecondaryMode.ViperGetsShapeshifter);
    }

    private static void ShapeshifterInitializePostfix(object __instance, object[] __args)
    {
        object player = __args?.FirstOrDefault(RuntimeAccess.IsLocalPlayer)
            ?? RuntimeAccess.ReadMember(__instance, "Player");

        if (!RuntimeAccess.IsFreePlay() || !RuntimeAccess.IsLocalPlayer(player) ||
            !IsRole(__instance, "Shapeshifter"))
            return;

        ConfigureSecondary(__instance, player, SecondaryMode.ShapeshifterGetsViper);
    }

    private static void ConfigureSecondary(object role, object player, SecondaryMode mode)
    {
        try
        {
            if (role == null || player == null)
                return;

            if (!SameObject(_activeRole, role))
                ResetRoleState();

            _activeRole = role;
            _mode = mode;

            if (!EnsureRoleAssets())
                return;

            object settings = mode == SecondaryMode.ViperGetsShapeshifter
                ? _metamorphSettings
                : _viperSettings;

            if (settings == null || !WriteMember(role, "SecondaryAbility", settings))
            {
                WarnSetup("Could not assign the native SecondaryAbility settings.");
                return;
            }

            MethodInfo initializeSecondary = RuntimeAccess.FindRoleMethod(
                role.GetType(), "InitializeSecondaryAbilityButton", 0);

            if (initializeSecondary == null)
            {
                WarnSetup("RoleBehaviour.InitializeSecondaryAbilityButton was not found.");
                return;
            }

            initializeSecondary.Invoke(role, null);
            SetButtonFromSettings(role, settings);

            _log.LogInfo(mode == SecondaryMode.ViperGetsShapeshifter
                ? "MetaVibora: Viper keeps its native kill/dissolve behavior and receives the copied Shapeshifter ability in the secondary button."
                : "MetaVibora: Shapeshifter keeps its native transformation and receives the copied Viper kill/dissolve ability in the secondary button.");
        }
        catch (Exception ex)
        {
            _log.LogError($"Could not configure the secondary ability: {ex}");
        }
    }

    private static bool EnsureRoleAssets()
    {
        Type roleTypes = RuntimeAccess.FindType("RoleTypes");
        if (roleTypes == null)
        {
            WarnSetup("RoleTypes was not found.");
            return false;
        }

        object shapeshifterEnum;
        object viperEnum;

        try
        {
            shapeshifterEnum = Enum.Parse(roleTypes, "Shapeshifter", true);
            viperEnum = Enum.Parse(roleTypes, "Viper", true);
        }
        catch (Exception ex)
        {
            WarnSetup($"Could not resolve the native role IDs: {ex.Message}");
            return false;
        }

        _shapeshifterPrefab ??= RuntimeAccess.FindRoleInstance("ShapeshifterRole", shapeshifterEnum);
        _viperPrefab ??= RuntimeAccess.FindRoleInstance("ViperRole", viperEnum);

        if (_shapeshifterPrefab == null || _viperPrefab == null)
        {
            WarnSetup("The original ShapeshifterRole or ViperRole asset was not found.");
            return false;
        }

        object shapeshifterAbility = RuntimeAccess.ReadMember(_shapeshifterPrefab, "Ability");
        if (shapeshifterAbility == null)
        {
            WarnSetup("The original Shapeshifter ability settings are missing.");
            return false;
        }

        if (_metamorphSettings == null)
            _metamorphSettings = InstantiateUnityObject(shapeshifterAbility);

        if (_viperSettings == null)
        {
            _viperSettings = InstantiateUnityObject(shapeshifterAbility);
            object viperSprite = RuntimeAccess.ReadMember(_viperPrefab, "killSprite");
            Type stringNames = RuntimeAccess.FindType("StringNames");
            object viperText = null;

            try
            {
                if (stringNames != null)
                    viperText = Enum.Parse(stringNames, "ViperAbility", true);
            }
            catch
            {
                // The game build may use a different localization enum name.
            }

            if (_viperSettings == null || viperSprite == null || viperText == null ||
                !WriteMember(_viperSettings, "Image", viperSprite) ||
                !WriteMember(_viperSettings, "SecondImage", viperSprite) ||
                !WriteMember(_viperSettings, "Text", viperText))
            {
                WarnSetup("Could not construct the copied Viper button settings from the game's original icon and label.");
                return false;
            }
        }

        EnsureViperDeadBodyPrefab();
        return _metamorphSettings != null && _viperSettings != null;
    }

    private static void EnsureViperDeadBodyPrefab()
    {
        if (_viperDeadBodyPrefab != null || _viperPrefab == null)
            return;

        object gameManager = RuntimeAccess.ReadStaticMember(
            RuntimeAccess.FindType("GameManager"), "Instance");

        object body = InvokeBest(gameManager, "GetDeadBody", _viperPrefab);
        Type viperBodyType = RuntimeAccess.FindType("ViperDeadBody");

        if (body != null && viperBodyType != null && viperBodyType.IsInstanceOfType(body))
            _viperDeadBodyPrefab = body;
        else
            _log.LogWarning("The Viper body prefab could not be resolved as ViperDeadBody; copied Viper kills may not dissolve.");
    }

    private static bool SecondaryAbilityPrefix(object __instance)
    {
        if (!RuntimeAccess.IsFreePlay() || __instance == null ||
            !SameObject(__instance, _activeRole))
            return true;

        if (_mode == SecondaryMode.ViperGetsShapeshifter)
        {
            _log.LogInfo("MetaVibora: native secondary button click intercepted for Viper -> Shapeshifter.");
            UseCopiedShapeshifterAbility(__instance);
            return false;
        }

        if (_mode == SecondaryMode.ShapeshifterGetsViper)
        {
            UseCopiedViperAbility();
            return false;
        }

        return true;
    }

    private static void UseCopiedShapeshifterAbility(object viperRole)
    {
        object player = RuntimeAccess.GetLocalPlayer();
        if (!CanUseAbility(player))
        {
            _log.LogWarning("Metamorfar button pressed, but the local player is not currently able to use an ability.");
            return;
        }

        if (IsShapeshifted(player))
        {
            InvokeBest(RuntimeAccess.ReadMember(player, "NetTransform"), "Halt");
            InvokeBest(player, "CmdCheckRevertShapeshift", true);
            _shapeDurationRemaining = 0f;
            _shapeCooldownRemaining = GetRoleFloat("ShapeshifterCooldown", 30f);
            _shapeVisualActive = false;
            UpdateMetamorphButton(viperRole, false);
            return;
        }

        if (_shapeCooldownRemaining > 0f)
        {
            _log.LogInfo($"Metamorfar is cooling down: {_shapeCooldownRemaining:0.0}s.");
            return;
        }

        object netTransform = RuntimeAccess.ReadMember(player, "NetTransform");
        InvokeBest(netTransform, "Halt");

        if (!OpenShapeshifterMenu())
        {
            _log.LogWarning("Metamorfar button was pressed, but the native Shapeshifter menu could not be opened.");
            return;
        }

        _shapeDurationRemaining = GetRoleFloat("ShapeshifterDuration", 15f);
        _log.LogInfo("MetaVibora: original Shapeshifter target-selection menu opened from Viper's secondary button.");
    }

    private static bool OpenShapeshifterMenu()
    {
        try
        {
            if (_shapeshifterPrefab == null)
                return false;

            Type minigameType = RuntimeAccess.FindType("Minigame");
            if (RuntimeAccess.ReadStaticMember(minigameType, "Instance") != null)
                return false;

            object menuPrefab = RuntimeAccess.ReadMember(_shapeshifterPrefab, "ShapeshifterMenu");
            object menu = InstantiateUnityObject(menuPrefab);
            if (menu == null)
                return false;

            Type cameraType = RuntimeAccess.FindType("Camera");
            object camera = RuntimeAccess.ReadStaticMember(cameraType, "main");
            object cameraTransform = RuntimeAccess.ReadMember(camera, "transform");
            object menuTransform = RuntimeAccess.ReadMember(menu, "transform");

            if (cameraTransform != null && menuTransform != null)
            {
                InvokeBest(menuTransform, "SetParent", cameraTransform, false);
                Type vector3Type = RuntimeAccess.FindType("Vector3");
                object position = vector3Type == null
                    ? null
                    : Activator.CreateInstance(vector3Type, new object[] { 0f, 0f, -50f });

                if (position != null)
                    WriteMember(menuTransform, "localPosition", position);
            }

            MethodInfo begin = RuntimeAccess.FindRoleMethod(menu.GetType(), "Begin", 1);
            if (begin == null)
            {
                DestroyUnityObject(menu);
                WarnSetup("ShapeshifterMinigame.Begin(PlayerTask) was not found.");
                return false;
            }

            begin.Invoke(menu, new object[] { null });
            return true;
        }
        catch (Exception ex)
        {
            _log.LogError($"Could not open the native Shapeshifter menu: {ex}");
            return false;
        }
    }

    private static void UseCopiedViperAbility()
    {
        object player = RuntimeAccess.GetLocalPlayer();
        if (!CanUseAbility(player))
            return;

        object hud = RuntimeAccess.ReadStaticMember(RuntimeAccess.FindType("HudManager"), "Instance");
        object killButton = RuntimeAccess.ReadMember(hud, "KillButton");
        object target = RuntimeAccess.ReadMember(killButton, "Target");

        object canInteract = InvokeBest(killButton, "CanInteract");
        if (target == null || ReadBool(killButton, "IsOnCooldown") ||
            Equals(canInteract, InvokeFailure.Value) || !Convert.ToBoolean(canInteract))
            return;

        EnsureViperDeadBodyPrefab();
        if (_viperDeadBodyPrefab == null)
            return;

        _pendingViperKillTargetId = RuntimeAccess.ReadMember(target, "PlayerId");
        _pendingViperKillExpiresAt = RealtimeSeconds() + 5f;

        object result = InvokeBest(player, "CmdCheckMurder", target);
        if (Equals(result, InvokeFailure.Value))
        {
            _pendingViperKillTargetId = null;
            return;
        }

        _viperCopyCooldownRemaining = GetGameFloat("KillCooldown", 30f);
        _log.LogInfo("MetaVibora: copied Viper kill requested with the native kill check.");
    }

    private static bool CanUseAbility(object player)
    {
        if (player == null || !RuntimeAccess.IsLocalPlayer(player))
            return false;

        object data = RuntimeAccess.ReadMember(player, "Data");
        if (ReadBool(data, "IsDead") || !ReadBool(player, "moveable"))
            return false;

        Type minigameType = RuntimeAccess.FindType("Minigame");
        if (RuntimeAccess.ReadStaticMember(minigameType, "Instance") != null)
            return false;

        return true;
    }

    private static void CmdCheckShapeshiftPrefix(object __instance)
    {
        object data = RuntimeAccess.ReadMember(__instance, "Data");
        object role = RuntimeAccess.ReadMember(data, "Role");
        _allowMetaShiftCheck =
            RuntimeAccess.IsFreePlay() &&
            RuntimeAccess.IsLocalPlayer(__instance) &&
            _mode == SecondaryMode.ViperGetsShapeshifter &&
            SameObject(role, _activeRole);
    }

    private static void CmdCheckShapeshiftPostfix()
    {
        _allowMetaShiftCheck = false;
    }

    private static void CheckShapeshiftPrefix(object __instance, out object __state)
    {
        __state = null;
        if (!_allowMetaShiftCheck || !RuntimeAccess.IsLocalPlayer(__instance))
            return;

        object data = RuntimeAccess.ReadMember(__instance, "Data");
        object role = RuntimeAccess.ReadMember(data, "Role");
        if (role == null || !SameObject(role, _activeRole))
            return;

        Type roleTypes = RuntimeAccess.FindType("RoleTypes");
        if (roleTypes == null)
            return;

        try
        {
            __state = RuntimeAccess.ReadMember(role, "Role");
            object shapeshifterEnum = Enum.Parse(roleTypes, "Shapeshifter", true);
            WriteMember(role, "Role", shapeshifterEnum);
        }
        catch (Exception ex)
        {
            __state = null;
            _log.LogWarning($"Could not temporarily validate the Viper's native shapeshift request: {ex.Message}");
        }
    }

    private static void CheckShapeshiftPostfix(object __instance, object __state)
    {
        if (__state == null || !RuntimeAccess.IsLocalPlayer(__instance))
            return;

        object data = RuntimeAccess.ReadMember(__instance, "Data");
        object role = RuntimeAccess.ReadMember(data, "Role");
        if (ReferenceEquals(role, _activeRole))
            WriteMember(role, "Role", __state);
    }

    private static bool GetDeadBodyPrefix(object __instance, object[] __args, ref object __result)
    {
        if (_pendingViperKillTargetId == null ||
            RealtimeSeconds() > _pendingViperKillExpiresAt ||
            _mode != SecondaryMode.ShapeshifterGetsViper ||
            _viperDeadBodyPrefab == null ||
            __args == null || __args.Length == 0 ||
            !SameObject(__args[0], _activeRole))
            return true;

        __result = _viperDeadBodyPrefab;
        return false;
    }

    private static void KillAnimSpecialSetupPostfix(object __instance, object[] __args)
    {
        try
        {
            if (_mode != SecondaryMode.ShapeshifterGetsViper ||
                !ReferenceEquals(__instance, _activeRole) ||
                _pendingViperKillTargetId == null ||
                __args == null || __args.Length < 3)
                return;

            object deadBody = __args[0];
            object killer = __args[1];
            object victim = __args[2];
            object victimId = RuntimeAccess.ReadMember(victim, "PlayerId");

            if (!Equals(victimId, _pendingViperKillTargetId) ||
                !RuntimeAccess.IsLocalPlayer(killer))
                return;

            Type viperBodyType = RuntimeAccess.FindType("ViperDeadBody");
            if (viperBodyType == null || !viperBodyType.IsInstanceOfType(deadBody))
            {
                _log.LogWarning("The copied Viper kill used a body that is not ViperDeadBody; dissolve effect was skipped.");
                _pendingViperKillTargetId = null;
                return;
            }

            MethodInfo setup = RuntimeAccess.FindRoleMethod(viperBodyType, "SetupViperInfo", 3);
            if (setup == null)
            {
                _log.LogWarning("ViperDeadBody.SetupViperInfo was not found.");
                _pendingViperKillTargetId = null;
                return;
            }

            float dissolveTime = GetRoleFloat("ViperDissolveTime", 5f);
            setup.Invoke(deadBody, new object[] { dissolveTime, killer, victim });
            _pendingViperKillTargetId = null;
            _log.LogInfo("MetaVibora: native Viper dissolve effect applied to the copied kill.");
        }
        catch (Exception ex)
        {
            _pendingViperKillTargetId = null;
            _log.LogError($"Could not apply the copied Viper dissolve effect: {ex}");
        }
    }

    private static void UpdatePostfix(object __instance)
    {
        if (__instance != null && RuntimeAccess.FindType("PlayerControl")?.IsInstanceOfType(__instance) == true)
        {
            if (!RuntimeAccess.IsLocalPlayer(__instance))
                return;
        }
        else if (__instance != null && RuntimeAccess.FindType("HudManager")?.IsInstanceOfType(__instance) != true)
        {
            return;
        }

        if (!RuntimeAccess.IsFreePlay())
            return;

        float delta = GetDeltaTime();
        if (_shapeCooldownRemaining > 0f)
            _shapeCooldownRemaining = Math.Max(0f, _shapeCooldownRemaining - delta);

        if (_mode == SecondaryMode.ViperGetsShapeshifter && _activeRole != null)
        {
            object player = RuntimeAccess.GetLocalPlayer();
            bool shaped = IsShapeshifted(player);

            if (shaped)
            {
                if (_shapeDurationRemaining <= 0f)
                    _shapeDurationRemaining = GetRoleFloat("ShapeshifterDuration", 15f);

                _shapeDurationRemaining = Math.Max(0f, _shapeDurationRemaining - delta);
                if (_shapeDurationRemaining <= 0f)
                {
                    InvokeBest(player, "CmdCheckRevertShapeshift", true);
                    _shapeCooldownRemaining = GetRoleFloat("ShapeshifterCooldown", 30f);
                    shaped = false;
                }
            }

            UpdateMetamorphButton(_activeRole, shaped);
        }
        else if (_mode == SecondaryMode.ShapeshifterGetsViper && _activeRole != null)
        {
            if (_viperCopyCooldownRemaining > 0f)
                _viperCopyCooldownRemaining = Math.Max(0f, _viperCopyCooldownRemaining - delta);

            float nativeKillTimer = ReadFloat(RuntimeAccess.GetLocalPlayer(), "killTimer", -1f);
            if (nativeKillTimer >= 0f)
                _viperCopyCooldownRemaining = Math.Max(_viperCopyCooldownRemaining, nativeKillTimer);

            UpdateViperButton(_activeRole);
        }

        if (_pendingViperKillTargetId != null && RealtimeSeconds() > _pendingViperKillExpiresAt)
            _pendingViperKillTargetId = null;
    }

    private static void UpdateMetamorphButton(object role, bool shaped)
    {
        object button = GetSecondaryButton(role);
        if (button == null)
            return;

        object settings = _metamorphSettings;
        float cooldownMax = Math.Max(1f, GetRoleFloat("ShapeshifterCooldown", 30f));
        float durationMax = Math.Max(1f, GetRoleFloat("ShapeshifterDuration", 15f));

        if (shaped != _shapeVisualActive)
        {
            if (shaped)
            {
                InvokeBest(button, "SetSecondImage", settings);
                Type stringNames = RuntimeAccess.FindType("StringNames");
                object undoText = null;
                try
                {
                    if (stringNames != null)
                        undoText = Enum.Parse(stringNames, "ShapeshiftAbilityUndo", true);
                }
                catch
                {
                    // Keep the original label when this game build has no matching enum entry.
                }

                object translation = RuntimeAccess.ReadStaticMember(
                    RuntimeAccess.FindType("TranslationController"), "Instance");
                object localized = undoText == null
                    ? null
                    : InvokeBest(translation, "GetString", undoText);
                if (localized != null && !Equals(localized, InvokeFailure.Value))
                    InvokeBest(button, "OverrideText", Convert.ToString(localized));
            }
            else
            {
                InvokeBest(button, "SetFromSettings", settings);
            }

            _shapeVisualActive = shaped;
        }

        if (shaped)
            InvokeBest(button, "SetFillUp", _shapeDurationRemaining, durationMax);
        else
            InvokeBest(button, "SetCoolDown", _shapeCooldownRemaining, cooldownMax);
    }

    private static void UpdateViperButton(object role)
    {
        object button = GetSecondaryButton(role);
        if (button == null)
            return;

        float maxCooldown = Math.Max(1f, GetGameFloat("KillCooldown", 30f));
        InvokeBest(button, "SetCoolDown", _viperCopyCooldownRemaining, maxCooldown);
    }

    private static void SetButtonFromSettings(object role, object settings)
    {
        object button = GetSecondaryButton(role);
        if (button != null)
        {
            InvokeBest(button, "SetFromSettings", settings);
            InvokeBest(button, "SetEnabled");
        }
    }

    private static object GetSecondaryButton(object role)
    {
        object button = RuntimeAccess.ReadMember(role, "secondaryButtonManager");
        if (button != null)
            return button;

        object hud = RuntimeAccess.ReadStaticMember(RuntimeAccess.FindType("HudManager"), "Instance");
        return RuntimeAccess.ReadMember(hud, "SecondaryAbilityButton");
    }


    private static bool SameObject(object left, object right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null)
            return false;

        try
        {
            return left.Equals(right);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsShapeshifted(object player)
        => string.Equals(RuntimeAccess.ReadMember(player, "CurrentOutfitType")?.ToString(),
            "Shapeshifted", StringComparison.OrdinalIgnoreCase);

    private static bool IsRole(object role, string roleName)
        => string.Equals(RuntimeAccess.ReadMember(role, "Role")?.ToString(),
            roleName, StringComparison.OrdinalIgnoreCase);

    private static float GetRoleFloat(string optionName, float fallback)
        => GetFloatOption(optionName, true, fallback);

    private static float GetGameFloat(string optionName, float fallback)
        => GetFloatOption(optionName, false, fallback);

    private static float GetFloatOption(string optionName, bool roleOption, float fallback)
    {
        try
        {
            Type optionType = RuntimeAccess.FindType("FloatOptionNames");
            if (optionType == null)
                return fallback;

            object option = Enum.Parse(optionType, optionName, true);
            object source;

            if (roleOption)
            {
                object game = RuntimeAccess.ReadStaticMember(RuntimeAccess.FindType("GameManager"), "Instance");
                source = RuntimeAccess.ReadMember(game, "LogicOptions");
            }
            else
            {
                object manager = RuntimeAccess.ReadStaticMember(
                    RuntimeAccess.FindType("GameOptionsManager"), "Instance");
                source = RuntimeAccess.ReadMember(manager, "CurrentGameOptions");
            }

            string methodName = roleOption ? "GetRoleFloat" : "GetFloat";
            object value = InvokeBest(source, methodName, option);
            return value == null || Equals(value, InvokeFailure.Value) ? fallback : Convert.ToSingle(value);
        }
        catch
        {
            return fallback;
        }
    }

    private static object InstantiateUnityObject(object original)
    {
        if (original == null)
            return null;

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
            _log.LogError($"Unity Object.Instantiate failed: {ex}");
            return null;
        }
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
                    return p.Length == 1 && p[0].ParameterType.IsAssignableFrom(value.GetType());
                });

            destroy?.Invoke(null, new[] { value });
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not destroy a copied ability settings object: {ex.Message}");
        }
    }

    private static bool WriteMember(object instance, string name, object value)
    {
        if (instance == null || string.IsNullOrEmpty(name))
            return false;

        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            try
            {
                FieldInfo field = type.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(instance, value);
                    return true;
                }

                PropertyInfo property = type.GetProperty(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (property?.CanWrite == true)
                {
                    property.SetValue(instance, value);
                    return true;
                }
            }
            catch
            {
                // Try the next declaration in the inheritance chain.
            }
        }

        return false;
    }

    private enum InvokeFailure
    {
        Value
    }

    private static object InvokeBest(object instance, string methodName, params object[] args)
    {
        if (instance == null)
            return InvokeFailure.Value;

        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            foreach (MethodInfo method in type.GetMethods(AnyInstance | BindingFlags.DeclaredOnly))
            {
                if (method.Name != methodName)
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != (args?.Length ?? 0))
                    continue;

                bool compatible = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (args[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType)
                            compatible = false;
                    }
                    else if (!parameters[i].ParameterType.IsInstanceOfType(args[i]) &&
                             !(parameters[i].ParameterType.IsEnum && args[i].GetType().IsEnum))
                    {
                        compatible = false;
                    }
                }

                if (!compatible)
                    continue;

                try
                {
                    return method.Invoke(instance, args);
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"Invocation {type.Name}.{methodName} failed: {ex.GetBaseException().Message}");
                    return InvokeFailure.Value;
                }
            }
        }

        return InvokeFailure.Value;
    }

    private static bool ReadBool(object instance, string name)
    {
        object value = RuntimeAccess.ReadMember(instance, name);
        try { return value != null && Convert.ToBoolean(value); }
        catch { return false; }
    }

    private static float ReadFloat(object instance, string name, float fallback)
    {
        object value = RuntimeAccess.ReadMember(instance, name);
        try { return value == null ? fallback : Convert.ToSingle(value); }
        catch { return fallback; }
    }

    private static float GetDeltaTime()
    {
        object value = RuntimeAccess.ReadStaticMember(RuntimeAccess.FindType("Time"), "deltaTime");
        try
        {
            float delta = Convert.ToSingle(value);
            return delta > 0f && delta < 1f ? delta : 0.02f;
        }
        catch
        {
            return 0.02f;
        }
    }

    private static float RealtimeSeconds()
        => Environment.TickCount64 / 1000f;

    private static void ViperNiceNamePostfix(object __instance, ref string __result)
    {
        if (RuntimeAccess.IsFreePlay() &&
            RuntimeAccess.IsLocalPlayer(RuntimeAccess.ReadMember(__instance, "Player")))
            __result = "MetaVíbora";
    }

    private static void WarnSetup(string message)
    {
        if (_setupWarningLogged)
            return;

        _setupWarningLogged = true;
        _log.LogWarning($"MetaVibora secondary ability setup was skipped: {message}");
    }

    private static void ResetRoleState()
    {
        _shapeCooldownRemaining = 0f;
        _shapeDurationRemaining = 0f;
        _viperCopyCooldownRemaining = 0f;
        _shapeVisualActive = false;
        _pendingViperKillTargetId = null;
    }

    public static void Unload()
    {
        if (_activeRole != null)
        {
            WriteMember(_activeRole, "SecondaryAbility", null);
            MethodInfo initializeSecondary = RuntimeAccess.FindRoleMethod(
                _activeRole.GetType(), "InitializeSecondaryAbilityButton", 0);
            initializeSecondary?.Invoke(_activeRole, null);
        }

        DestroyUnityObject(_metamorphSettings);
        DestroyUnityObject(_viperSettings);

        _activeRole = null;
        _shapeshifterPrefab = null;
        _viperPrefab = null;
        _metamorphSettings = null;
        _viperSettings = null;
        _viperDeadBodyPrefab = null;
        _pendingViperKillTargetId = null;
        _mode = SecondaryMode.None;
        _allowMetaShiftCheck = false;
        ResetRoleState();
        _setupWarningLogged = false;
    }
}
