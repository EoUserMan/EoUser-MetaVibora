# EoUser - MetaVíbora

Android IL2CPP mod for Among Us, built for the BepInEx Fusion / .NET 10 runtime used by Android mod loaders.

## Version 0.5.0 — secondary ability bridge

In **FreePlay**, when the local player receives one of the following roles:

- **Viper:** keeps the original Viper ability and receives a second native button configured with the original Shapeshifter ability settings. The second click is forwarded to the original `ShapeshifterRole.UseAbility()` entry point.
- **Shapeshifter:** keeps the original Shapeshifter ability and receives a second native button configured with the original Viper ability settings. The second click invokes the native Kill button; the matching kill-animation hook forwards its body setup to the original `ViperRole.KillAnimSpecialSetup()` method.

No role assignment is changed, and no additional RoleBehaviour component is created. The Shapeshifter role definition is temporarily used as the source of its original ability method and is restored when the mod unloads or the local role changes.

The supplied button images are embedded in the DLL.

## Important test status

**Version 0.5.0 is an experimental connection build and has not yet been verified in-game.** The dump provides method signatures and RVAs, not the native method bodies. In particular, the game may expect additional runtime state on the Shapeshifter role object, and the Viper animation setup depends on the actual body object produced by the game. Do not consider the two abilities confirmed until they are tested in FreePlay.

Suggested test:
1. As Viper, confirm the original Viper action still works.
2. Press the second button and check whether the original Metamorph target-selection menu opens.
3. Complete a transformation and confirm that the game reverts it normally.
4. As Shapeshifter, confirm the original transformation still works.
5. Press the second button near a valid target and check whether the native Viper dissolve behavior occurs.
6. Change roles and unload the plugin to check that the extra button and borrowed player reference are cleaned up.

This build is limited to **FreePlay**. Online behavior is not advertised.

## Build

GitHub Actions builds the Android managed DLL against BepInEx Fusion and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest run and download `MetaVibora-Android`.
4. Extract `MetaVibora.dll` and install it through EriMods or UserMods.

Target loaders: **EriMods Celular** and **UserMods**, when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- Uses `RoleBehaviour.SecondaryAbility` and `InitializeSecondaryAbilityButton()`.
- Uses the original Shapeshifter ability settings as the native secondary-button UI template for both roles; the Viper kill remains a native Kill-button action.
- Hooks `SecondaryAbilityButton.DoClick()` so the second button can be routed independently.
- The Viper-on-Shapeshifter path uses the native Kill button and forwards the matching kill-animation setup to the original Viper implementation.
- The Viper-on-Shapeshifter path and the borrowed Shapeshifter ability engine still require in-game validation.

## License

This project is proprietary and protected by copyright. Copying, modifying, or redistributing it requires prior written permission from the copyright holder. See [LICENSE](LICENSE).
