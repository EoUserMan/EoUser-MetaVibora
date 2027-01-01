# EoUser - MetaVíbora

Android IL2CPP mod for Among Us, built for the BepInEx Fusion / .NET 10 runtime used by Android mod loaders.

## Current stage: second button

In **FreePlay**, when the local player receives the original **Viper** role:

- The original Viper ability and its game behavior are kept.
- A second native ability button is added using the supplied Metamorph icon.
- The supplied Viper icon is applied to the original Viper button when the game accepts the custom sprite.
- The new secondary button is visual only in this stage. Its action is deliberately not connected yet.
- The player's assigned role is never changed, and no duplicate role component is created.

The images are embedded in the DLL, so they do not need to be copied separately beside the plugin.

## Next investigation

After confirming that the second button appears correctly, investigate the original Among Us Metamorph ability flow and connect the new button to it without changing the player's Viper role. Do not treat the transformation as implemented in this version.

## Build

GitHub Actions builds the Android managed DLL against BepInEx Fusion and .NET 10.

1. Open **Actions** in this repository.
2. Select **Build MetaVibora Android DLL**.
3. Open the latest run and download `MetaVibora-Android`.
4. Extract `MetaVibora.dll` and install it through EriMods or UserMods.

## Compatibility and current status

Target loaders: **EriMods Celular** and **UserMods**, when they run the compatible BepInEx Fusion / .NET 10 IL2CPP runtime.

**Version 0.4.0 is a button-setup test build, not yet verified in-game.** A successful build only confirms that it compiles. Test in FreePlay with the Viper role and verify that:
1. The original Viper ability still appears and works.
2. A second button appears with the supplied Metamorph icon.
3. Repeated role changes do not leave an extra button behind or cause lag.

This version does not implement Metamorph transformation and is not advertised as online-compatible.

## Technical notes

- Game version used for the initial investigation: Among Us 2026.12.1.
- Uses `RoleBehaviour.SecondaryAbility` and `InitializeSecondaryAbilityButton()`.
- Uses the original Shapeshifter ability settings as a template, but replaces only the button images.
- User-supplied button images are embedded as Base64 PNG resources.
- Reflection is used so the project does not need generated Among Us interop references at compile time.

## License

This project is proprietary and protected by copyright. Copying, modifying, or redistributing it requires prior written permission from the copyright holder. See [LICENSE](LICENSE).
