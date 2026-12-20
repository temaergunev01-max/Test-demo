# ETS2 1.43 stock-screen renderer

## Renderer backend now in the integration branch

`D3D11ScreenRenderer` installs hooks on the Direct3D 11 device/context methods obtained from a temporary D3D11 device:

- `ID3D11Device::CreateTexture2D` (vtable slot 5)
- `ID3D11DeviceContext::PSSetShaderResources` (vtable slot 8)

This path does not use the WestPlay 2.4.1 Prism3D mount/pool signatures. The user's read-only scan of ETS2 1.43.3.4 returned zero matches for those four signatures/strings, so those hooks are not used.

## Frame flow

1. CurPlay publishes PBGRA32 frames through `Local\\CurPlayTruckScreenFrame`.
2. The game must load a screen texture with the marker dimensions below.
3. When that texture is created, the renderer changes it to a CPU-writable BGRA sRGB shader-resource texture.
4. Before the game binds that texture through `PSSetShaderResources`, the renderer copies the newest shared-memory frame into it.

## Screen texture contract

The current marker is **1280 x 721**, one mip, one array slice, one sample, shader-resource bind, default usage, and no initial data. The extra row makes the texture size distinctive. The SCS UI mod must create a texture matching this contract. The source frame is resized to fit.

## Mod builder now integrated

CurPlay now has a WPF installer service that:

- reads the user's installed HashFS v1/ZIP game archives (the archive format expected for ETS2 1.43);
- finds the generic GPS UI script and available known truck-specific GPS scripts;
- adds the CurPlay image layer to the existing screen-on group;
- builds a ZIP-packed `.scs` mod containing the patched scripts and a 1280 x 721 BGRA sRGB texture;
- installs the mod into the game's `mod` folder without changing the original game archives.

The player must enable **CurPlay — экран грузовика** in the ETS2 Mod Manager. The CurPlay telemetry installer copies both SCS telemetry and `CurPlayScreenBridge.dll`; when both the plugin and screen mod are present, CurPlay starts its frame publisher in a hidden preview window.

## Validation boundary

- The four legacy WestPlay 2.4.1 Prism3D mount/pool signatures returned zero matches in the user's ETS2 1.43 scan; the implementation deliberately does not use them.
- Native frame protocol tests and the D3D11 bridge compile are separate from a live in-game render test.
- No live ETS2 1.43 in-cab render test has been performed yet. The exact 1.43 GPS script structure and D3D texture creation path still need confirmation in the running game.

A successful build verifies compilation and packaging only; it does not prove that the stock truck screen is displaying CurPlay. The first in-game test must confirm the screen texture is matched and frames are uploaded.
