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

## What is not complete yet

- The SCS mod builder/installer that patches the ETS2 1.43 GPS UI script to draw the 1280 x 721 texture has not yet been integrated.
- The truck-specific GPS script list for the 1.43 installation has not yet been verified.
- No live ETS2 1.43 in-cab render test has been performed.

A successful native build only verifies that the hook module compiles; it does not prove that the stock truck screen is displaying CurPlay. The renderer remains dormant until the matching screen texture is loaded by the game.
