# EoUser - MetaVíbora

Android IL2CPP mod for Among Us. The build targets the **BepInEx Fusion / .NET 10** runtime used by Android mod loaders.

## Intended hybrid behavior

In **FreePlay only**, the mod keeps whichever original role the local player receives and adds the other role's ability through the game's native secondary ability slot:

- **Viper:** keeps the original Viper kill button and dissolve behavior, and receives the original Shapeshifter transformation menu on the secondary button.
- **Shapeshifter:** keeps the original transformation and receives a secondary button that uses the Viper kill effect.
- The normal role assignment is not changed.
- No second `RoleBehaviour` or cloned role component is initialized. Only the button settings are copied.
- The local Viper role display is changed to **MetaVíbora** when the compatible `NiceName` getter is available.

## Implementation notes

- The game button is configured through `RoleBehaviour.SecondaryAbility` and `InitializeSecondaryAbilityButton()`.
- The native `SecondaryAbilityButton` dispatches to `RoleBehaviour.UseSecondaryAbility()`; the plugin routes that call to the copied ability for the active local role.
- For the Viper-to-Shapeshifter direction, the game’s original Shapeshifter selection menu and `CmdCheckShapeshift` flow are reused. In FreePlay, the role check is temporarily adapted only while the native shapeshift request is validated.
- The original Shapeshift animation callback expects a `ShapeshifterRole` instance for the optional evidence effect. A guarded Harmony transpiler skips that evidence call when the actual role is still Viper, without replacing the player's role object. Role-instance matching uses IL2CPP wrapper equality so the secondary button click reaches the Viper ability handler.
- For the Shapeshifter-to-Viper direction, the copied button uses the existing kill target and native murder validation. The mod requests the Viper body prefab and applies `ViperDeadBody.SetupViperInfo` when the kill animation runs.
- The implementation is reflection-based so it does not require generated Among Us interop assemblies at compile time.

## Build

The GitHub Actions workflow builds against the current public BepInEx Fusion source and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest successful run.
4. Download the `MetaVibora-Android` artifact and extract `MetaVibora.dll`.

Install the managed DLL in the loader's `BepInEx/plugins` directory (or import it through the loader's mod import flow).

## Compatibility and current status

Target loaders: **EriMods Celular** and **UserMods** when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

**Version 0.3.2 is an implementation build, not yet verified in-game.** A successful build confirms compilation only. Test both role directions in Among Us FreePlay:

1. Receive Viper and verify the original Viper kill plus the extra Shapeshifter secondary button.
2. Receive Shapeshifter and verify the original transformation plus the extra Viper secondary button.
3. Confirm that changing roles repeatedly does not cause the earlier freeze or heavy lag.

The Viper copied-kill dissolve depends on the installed game build exposing a Viper-specific body prefab through `GameManager.GetDeadBody(ViperRole)`. The plugin logs a warning if it cannot resolve this prefab or the native secondary-button setup.

This hybrid is restricted to the local player in FreePlay. It is not advertised as online-compatible.

## License

This project is proprietary and protected by copyright. All rights reserved. Copying, modifying, or redistributing it requires prior written permission from the copyright holder. See [LICENSE](LICENSE).

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- `RoleTypes.Shapeshifter` = 5; `RoleTypes.Viper` = 18.
- `RoleBehaviour` has separate `Ability` and `SecondaryAbility` slots.
- The native secondary button calls `UseSecondaryAbility()`; Viper and Shapeshifter use the base implementation in the inspected game build.
