# CurPlay truck-screen frame bridge

## Purpose

The WPF truck-screen renderer publishes its current visual to a local, versioned shared-memory frame. A native ETS2 plugin can consume this buffer and upload it to a Direct3D texture once a verified ETS2 1.43 screen-texture hook is available.

This is a transport layer only. It does **not** currently draw into the in-game truck display.

## Shared-memory contract

- Mapping: `Local\\CurPlayTruckScreenFrame`
- Magic: `0x43504652` (`CPFR`)
- Protocol version: `1`
- Header size: `64` bytes
- Pixel format: `DXGI_FORMAT_B8G8R8A8_UNORM` compatible PBGRA32 byte order
- Maximum frame: `1920 x 1080`
- Target update interval: approximately `30 FPS`

| Offset | Type | Meaning |
|---:|---|---|
| 0 | uint32 | Magic |
| 4 | uint32 | Protocol version |
| 8 | int32 | Width |
| 12 | int32 | Height |
| 16 | int32 | Row stride in bytes |
| 20 | int32 | Pixel byte count |
| 24 | int32 | Sequence lock; odd means write in progress, even means stable |
| 28 | int32 | Reserved |
| 64 | byte[] | PBGRA32 pixels |

A consumer should read the sequence value, reject odd values, copy the frame, then read the sequence again. Accept the frame only if both sequence reads are equal and even, and validate magic, version, dimensions, stride and byte count before touching the pixel data.

## ETS2 1.43 integration status

The texture consumer and the executable-specific Prism3D signatures are not implemented yet. Do not install a test DLL that patches unknown game addresses. The exact ETS2 1.43 executable must be used to identify and validate the relevant patterns before enabling any hook.
