# EoUser - MetaVíbora

Android IL2CPP mod for Among Us. The build targets the **BepInEx Fusion / .NET 10** runtime used by Android mod loaders.

## Intended hybrid behavior

- In **FreePlay only**, the local player keeps the original **ViperRole**. The mod no longer redirects Viper assignments to Shapeshifter.
- Viper's original kill behavior remains active, including its native dissolve effect.
- When the local Viper role initializes, the mod attempts to clone and initialize the game's native **ShapeshifterRole** for the same player. This helper is intended to provide a separate native **Metamorfar** ability button and reuse the game's original transformation flow.
- The extra helper is not meant to replace the player's Viper role or alter other players' role assignments.
- The local role display is changed to **MetaVíbora** when the game exposes a compatible `NiceName` getter.

## Build

The GitHub Actions workflow builds against the current public BepInEx Fusion source and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest successful run.
4. Download the `MetaVibora-Android` artifact and extract `MetaVibora.dll`.

Install the managed DLL in the loader's `BepInEx/plugins` directory (or import it through the loader's mod import flow).

## Compatibility and current status

Target loaders: **EriMods Celular** and **UserMods** when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

**Version 0.2.0 is experimental.** A successful build only confirms that the managed plugin compiles; it does not prove that the cloned Shapeshifter helper can create a visible second button or that Among Us accepts the transformation request while the player is still a Viper. This specific behavior must be tested in Among Us FreePlay.

The implementation uses reflection to find the game's runtime types and Unity's native object-instantiation API. If the Shapeshifter template, its `Initialize(PlayerControl)` method, or the helper's button setup is unavailable in the installed game build, the plugin logs a warning and leaves the original Viper role untouched.

The hybrid is restricted to the local player in FreePlay. It is not advertised as online-compatible.

## License

This project is proprietary and protected by copyright. All rights reserved. Copying, modifying, or redistributing it requires prior written permission from the copyright holder. See [LICENSE](LICENSE).

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- `RoleTypes.Shapeshifter` = 5; `RoleTypes.Viper` = 18.
- `RoleBehaviour` has separate native `Ability` and `SecondaryAbility` slots; this build uses a cloned native Shapeshifter role helper rather than redirecting the Viper role assignment.
- The source intentionally avoids hard references to generated game interop assemblies and resolves game types at runtime.
