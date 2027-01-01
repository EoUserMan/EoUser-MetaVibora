# EoUser - MetaVíbora

Android IL2CPP mod for Among Us. The build targets the **BepInEx Fusion / .NET 10** runtime used by Android mod loaders.

## Intended hybrid behavior

- The project is a managed .NET plugin (`MetaVibora.dll`), not a Windows-native DLL and not an Android `.so`.
- In **FreePlay only**, if the local player receives Viper, the assignment is redirected to the native Shapeshifter role.
- The original Shapeshifter transformation ability and button are kept.
- The local Shapeshifter kill setup is bridged to the game's original `ViperRole.KillAnimSpecialSetup`, which configures the original Viper body-dissolve behavior.
- The local role display is changed to **MetaVíbora** when the game exposes a compatible `NiceName` getter.
- Other players' role assignments are not intentionally changed.

**Important game-mechanics note:** Viper's defining behavior is its dissolve-on-kill effect. It is not a second standalone ability button. MetaVíbora therefore combines the original Shapeshifter ability with the original Viper kill behavior, rather than inventing a second button.

## Build

The GitHub Actions workflow builds against the current public BepInEx Fusion source and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest successful run.
4. Download the `MetaVibora-Android` artifact and extract `MetaVibora.dll`.

Install the managed DLL in the loader's `BepInEx/plugins` directory (or import it through the loader's mod import flow).

## Compatibility and current status

Target loaders: **EriMods Celular** and **UserMods** when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

This is an experimental test build, not a verified release. Compilation only confirms that the plugin builds; it does not prove that Among Us accepts the runtime patches. The role-assignment hook now locates the `RoleTypes` argument by its type and checks the local player across both possible argument positions, instead of assuming one fixed parameter order.

The Viper dissolve bridge still depends on the runtime exposing a usable `ViperRole` object and accepting the original method invocation. If the bridge cannot run, the transformation remains native but the dissolve effect will not be applied. Check the BepInEx log for the `MetaVibora` messages.

The combination is intentionally restricted to FreePlay and the local player until it has been verified in-game. Do not treat the current build as online-compatible.

## License

This project is proprietary and protected by copyright. All rights reserved. Copying, modifying, or redistributing it requires prior written permission from the copyright holder. See [LICENSE](LICENSE).

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- `RoleTypes.Shapeshifter` = 5; `RoleTypes.Viper` = 18.
- `RoleBehaviour.Ability` and `SecondaryAbility` are separate native slots, but Viper's original special behavior is performed through its kill-setup method.
- The project uses reflection for game types so it can compile without bundling generated game interop assemblies. Runtime names and method availability are checked before patches are installed.
