# CurPlay native truck-screen bridge

The WPF truck-screen preview publishes PBGRA32 frames to the local Windows mapping
`Local\\CurPlayTruckScreenFrame`. The native reader validates a versioned 64-byte
header and uses an odd/even sequence lock to reject partially written frames.
The reader opens the mapping read-only and performs aligned read-only sequence loads.

Header offsets: 0 magic (`CPFR`), 4 protocol version, 8 width, 12 height,
16 stride, 20 payload bytes, 24 sequence, 28 reserved, 32-63 reserved.
Pixel bytes begin at offset 64. Maximum dimensions are 1920x1080.

## ETS2 runtime graphics inventory plugin

`CurPlayScreenBridge.dll` is a separate SCS telemetry plugin built for x64 and x86.
It waits for the game's frame-start callback, then records the loaded executable,
D3D11 and DXGI module bases, PE timestamps, image sizes, section metadata, and
`.text` fingerprints. It also records the addresses of selected D3D11/DXGI exports.
The log is written to:

`Documents\\Euro Truck Simulator 2\\CurPlayScreenBridge.log`

The plugin is deliberately read-only: it does not patch game memory, install hooks,
or change rendering. This inventory is the runtime validation stage needed before
adding a version-specific renderer.

## Current boundary

The WPF-to-native frame transport, native frame reader, and runtime graphics
inventory plugin are implemented. **This is not yet the in-game renderer.**
ETS2 1.43 still requires verified Prism3D texture-queue and Direct3D texture
integration points, plus confirmation of which stock-screen texture is active.

The public PrismTextureStreamer project documents a similar technique, but its
published patterns and internal layouts target newer game builds. They are not
treated as valid for ETS2 1.43. No game memory is patched until exact 1.43
signatures and render conditions have been verified.

## Build

Native frame reader and protocol tests:

```powershell
cmake -S native/TruckScreenBridge -B build/TruckScreenBridge
cmake --build build/TruckScreenBridge --config Release
ctest --test-dir build/TruckScreenBridge -C Release --output-on-failure
```

Runtime inventory plugin (from the repository root, after obtaining the SCS SDK):

```powershell
cmake -S native/TruckScreenBridge -B build/TruckScreenProbe -G "Visual Studio 18 2026" -A x64 -DCURPLAY_BUILD_RUNTIME_PROBE=ON -DSCS_SDK_INCLUDE_DIR="path/to/scs_sdk/include"
cmake --build build/TruckScreenProbe --config Release --target CurPlayScreenBridge
```
