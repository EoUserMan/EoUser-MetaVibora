# EoUser - MetaVíbora

Android IL2CPP mod for Among Us. The build targets the **BepInEx Fusion / .NET 10** runtime used by Android mod loaders.

## What this first implementation does

- Loads as a managed .NET plugin (`MetaVibora.dll`), not a Windows-native DLL and not an Android `.so`.
- In **FreePlay only**, changes a Viper role assignment to Shapeshifter for the local player.
- Keeps the game's original Shapeshifter ability button and its original shapeshift implementation.
- Tries to route the local Shapeshifter's kill setup through the game's own `ViperRole.KillAnimSpecialSetup`, so the native Viper dissolve effect is reused.
- Changes the local Shapeshifter role display name to **MetaVíbora** when the game exposes a string `NiceName` property.
- Does not intentionally change role assignments or kill effects for other players.

## Build

The GitHub Actions workflow builds against the current public BepInEx Fusion source and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest successful run.
4. Download the `MetaVibora-Android` artifact and extract `MetaVibora.dll`.

Install the managed DLL in the loader's `BepInEx/plugins` directory (or import it through the loader's mod import flow).

## Compatibility and current status

Target loaders: **EriMods Celular** and **UserMods** when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

This is the first runtime implementation, not a verified release yet. The repository code has not been tested inside Among Us on-device. In particular, the Viper dissolve bridge depends on the runtime exposing a ViperRole instance that can execute its native kill-setup method. If that lookup or invocation fails, the Shapeshifter ability remains the native game ability, but the dissolve effect will not be applied; check the BepInEx log for the `MetaVibora` entries.

The role conversion is intentionally restricted to FreePlay and the local player until the behavior is validated. Do not treat the current build as online-compatible.

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- `RoleTypes.Shapeshifter` = 5; `RoleTypes.Viper` = 18.
- Native `RoleBehaviour.Ability` and `SecondaryAbility` are separate slots. Viper itself does not define a second special ability button: its defining behavior is its dissolve-on-kill setup.
- The project uses reflection for game types so it can compile without bundling generated game interop assemblies. Runtime names and method availability are checked before patches are installed.
