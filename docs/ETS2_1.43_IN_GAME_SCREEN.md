# ETS2 1.43 in-game CurPlay screen: implementation notes

## Goal

Render the CurPlay interface on the truck's actual in-cabin display in Euro Truck Simulator 2 1.43.3.4s. A separate WPF preview window is not the deliverable.

## Findings

1. The SCS Telemetry SDK is a data interface, not a screen-rendering interface. Its documented stable API is 1.17; the SDK/game compatibility table lists ETS2 1.41–1.44 as game SDK 1.17. This covers the target game generation, but does not itself put pixels on a truck display.
2. ETS2 already has UI scripts for GPS/dashboard displays. A mod can patch the relevant GPS UI script to draw an additional full-screen image in its screen-on group. The image must be backed by a texture included in the generated mod.
3. A native in-process plugin can observe D3D11 texture creation/binding and update the dedicated screen texture from frames produced by the CurPlay host app. This avoids treating the telemetry shared-memory map as a graphics surface.
4. SCS's `accessory_addon_int_ui_data` custom screen-accessory unit is documented in the 1.46 modding guide. It is not the baseline path for ETS2 1.43; the 1.43 implementation should target the existing GPS UI path instead.
5. The public PrismTextureStreamer project documents a different, game-version-specific Prism3D texture-queue hook whose sample signature is labelled 1.60. Do not copy its 1.60 memory offsets/signatures into the 1.43 plugin.
6. WestPlay 2.4.1 published source under GPL-3.0-or-later and contains an older D3D11 screen/frame bridge and GPS-script mod builder. It is a useful reference and a possible GPL-compatible base, but any reused/modified covered code must retain notices and comply with GPL-3.0-or-later. WestPlay 3.0.0-beta.1 onward does not publish its source.

## CurPlay implementation sequence

- [x] Correct telemetry offsets against the SCS shared-memory structure (PR #2).
- [ ] Keep telemetry reading separate from the graphics bridge.
- [ ] Add a host-to-plugin frame transport with versioned shared-memory metadata and a D3D11 shared texture (or a bounded CPU-frame fallback).
- [ ] Add a native x64 SCS telemetry plugin that hooks D3D11 through device/context vtables, with guarded hooks and clean shutdown.
- [ ] Generate a small `.scs` mod from the installed game's own GPS UI script; patch only the screen-on group and add a uniquely sized CurPlay texture.
- [ ] Detect the game's actual GPS texture/layout and select the corresponding CurPlay screen profile.
- [ ] Add installation/uninstallation with backups and validation; never overwrite another plugin silently.
- [ ] Verify on the exact ETS2 1.43.3.4s executable and a real truck. CI compilation alone is not in-game validation.

## Compatibility and safety constraints

- Target: Windows 10, ETS2 1.43.3.4s, x64 first.
- The SCS telemetry plugin can provide game/frame events and telemetry, but graphics hooks are a separate subsystem.
- Do not use hard-coded addresses copied from newer game versions.
- If a D3D hook or screen texture cannot be identified, log a clear unsupported status and leave the game's original GPS screen untouched.
- Do not report the in-game screen as implemented until verified inside ETS2.

## References

- SCS Telemetry SDK: https://modding.scssoft.com/wiki/Documentation/Engine/SDK/Telemetry
- SCS 1.46 interior UI/accessory changes: https://modding.scssoft.com/wiki/Games/ETS2/Modding_guides/1.46
- Dynamic UI accessory unit: https://modding.scssoft.com/wiki/Documentation/Engine/Units/accessory_addon_int_ui_data
- PrismTextureStreamer implementation notes (its queue hook is version-specific): https://github.com/Baldywaldy09/PrismTextureStreamer
- WestPlay 2.4.1 GPL source: https://github.com/enes-less/WestPlay/tree/v2.4.1
- WestPlay current README/source availability: https://github.com/enes-less/WestPlay
