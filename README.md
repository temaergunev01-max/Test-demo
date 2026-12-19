# CurPlay

CurPlay is an independent truck multimedia dashboard for Euro Truck Simulator 2, built with C# and WPF.

## Current status
The repository contains the first WPF desktop shell: a dark tablet-oriented dashboard, navigation for Home, Maps, Music, Radio, VK Video, Browser, Weather and Settings, Russian-service shortcuts, and a placeholder Now Playing panel.

This is an early UI scaffold, not yet an in-game ETS2 mod. The game bridge, live map data, embedded web content, audio integration, steering-wheel controls and installer are not implemented yet.

## Technology
- C#
- WPF
- .NET 8 for Windows

## Build
Open CurPlay/CurPlay.csproj in Visual Studio 2022 with the .NET desktop development workload, then build the project. Or run dotnet build .\CurPlay\CurPlay.csproj from PowerShell on Windows.

## Planned milestones
1. Stabilize the dashboard shell and tablet layout.
2. Add configurable ETS2 installation discovery and version checks, including the user's legacy ETS2 1.43 environment.
3. Research a compatible game integration approach for that ETS2 version.
4. Add online services: Yandex Music, VK Music, VK Video, maps, browser, radio and weather.
5. Add player controls and configurable next/previous steering-wheel inputs.
6. Add installer, diagnostics and safe configuration backup/restore.

## Reference and attribution
WestPlay is used as a high-level product and interaction reference only. CurPlay is an independent implementation; no WestPlay 3.x source code or assets are copied into this repository. The WestPlay v3.0.0 README states that its source has not been published since 3.0.0-beta.1. Any future reuse of third-party code or assets must be checked against the exact version and its licence before inclusion.

Reference project: https://github.com/enes-less/WestPlay
Reference release examined: v3.0.0

## Compatibility
The target environment reported for this project is Euro Truck Simulator 2 1.43.x. WestPlay 3.0.0 documentation targets much newer ETS2/ATS releases, so compatibility cannot be assumed. CurPlay will treat ETS2 1.43 support as a separate engineering requirement.
