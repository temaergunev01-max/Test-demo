# CurPlay native truck-screen bridge

The WPF truck-screen preview publishes PBGRA32 frames to the local Windows mapping
`Local\\CurPlayTruckScreenFrame`. The native reader validates a versioned 64-byte
header and uses an odd/even sequence lock to reject partially written frames.

Header offsets: 0 magic (`CPFR`), 4 protocol version, 8 width, 12 height,
16 stride, 20 payload bytes, 24 sequence, 28 reserved, 32-63 reserved.
Pixel bytes begin at offset 64. Maximum dimensions are 1920x1080.

## Current boundary

The WPF-to-native frame transport and native reader are implemented. This is not
yet the in-game renderer. ETS2 1.43 still requires a verified Prism3D texture queue
hook, Direct3D 11 live-texture hook, and verified stock-screen render conditions.

The public PrismTextureStreamer project documents a similar technique, but its
published patterns and internal layouts target newer game builds. They are not
treated as valid for ETS2 1.43. No game memory is patched by this module until
the exact 1.43 executable signatures have been validated.

## Build

On Windows with CMake and Visual Studio C++ tools:

```powershell
cmake -S native/TruckScreenBridge -B build/TruckScreenBridge
cmake --build build/TruckScreenBridge --config Release
ctest --test-dir build/TruckScreenBridge -C Release --output-on-failure
```
