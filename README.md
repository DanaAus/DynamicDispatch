# Dynamic Dispatch

A script mod for GTA V (Legacy) that removes instant telepathic police responses and replaces them with witness 911 calls, CCTV and plate checks, physical evidence traces, and post-pursuit Heat.

## How it works

### Witnesses and 911 calls
Ambient wanted stars stay suppressed until an officer sees the crime or someone successfully calls it in.
- Nearby NPCs react to gunfire, explosions, carjackings, melee attacks, brandishing, and fatal hit-and-runs.
- On-foot callers retreat or run at a reduced pace (`0.85x`) while holding a phone and dialing. Aiming at them or injuring them stops the call, and another witness nearby can pick it up after a short delay.
- Drivers and passengers in passing cars can also call 911, at lower odds on city streets (`45%`) and much lower odds on highways (`15%`). You can interrupt them by ramming their car, shooting, or aiming at them while they are stopped or slow.
- Traffic collisions only trigger reports when a bystander is killed. Solo crashes or minor bumps only make a few nearby pedestrians stop and look for a moment.
- Story Mode family members, close associates, and active hangout companions will not report you or flee when you have Heat or stars.

### Police search and Persistent Heat
- When a 911 call goes through without a cop already on scene, police dispatch to your last known location and search the area for `60s`. If they do not spot you before the search expires, the game enters Persistent Heat instead of dropping everything cleanly.
- If you get into a vanilla police chase, leaving the active search region at 1 to 4 stars pins the Heat Zone to your last seen spot so cops stop spawning out of thin air across the map.
- Heat duration scales by star level (from 2.5 minutes at 1 star up to a 15-minute hard cap) and ticks up further as you kill NPCs, shoot cops, blow up vehicles, or cause property damage.
- At 1 to 4 stars, Heat Zones (`200m` to `600m`) stay active around crime scenes with extra cruiser patrols. At 5 stars, NOOSE/SWAT and military patrols lock down the whole map.
- Character switching (`CharacterWheel` and `F5-F8`) is locked while you are wanted, under investigation, or carrying Heat.

### Surveillance and traces
- In-world CCTV cameras (`~30m`) and traffic light cameras (`~40m`) scan suspects and upload footage over `2.0s`. Shooting a CCTV prop disables it.
- Patrol cruisers and traffic cameras run ALPR checks against flagged getaway vehicles.
- Instead of a binary wanted/clear state, police track five independent clues: `FACE`, `HAIRCUT`, `OUTFIT`, `MASK`, and `VEHICLE`. Swapping clothes clears `OUTFIT` while leaving `FACE` and `HAIRCUT` active; putting on a mask hides `FACE` and `HAIRCUT` separately. Ditching or respraying a hot vehicle clears `VEHICLE`.
- As long as any visual trace matches, civilians anywhere on the map can recognize you on sight (`18m`) and call the cops. Clearing your traces and staying away from Heat Zones and crowds decays Heat at `1.75x`.

### HUD and trainer support
- Custom top-right wanted stars match vanilla sizing with high-res textures: solid red when cops have line-of-sight or when matching traces expose you in public/Heat Zones, and blinking outline (500ms) when breaking line-of-sight or during an active search.
- A compact `TRACES` list under the stars shows only the clues police currently have on you and updates live as you change outfits, put on a mask, or switch cars.
- Compatible with Native Trainer, Menyoo 2.0, and similar trainers (`TrainerCompatibility=true`). Manually raising/lowering stars, clearing wanted level, or toggling Never Wanted works as expected.

## Requirements

- Grand Theft Auto V (Legacy Edition)
- [ScriptHookV](http://www.dev-c.com/gtav/scripthookv/)
- [ScriptHookVDotNet v3.6.0+](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) (`ScriptHookVDotNet3.dll`)

## Installation

1. Build the project or grab the release `GTAVI_DynamicDispatch.dll` and `GTAVI_DynamicDispatch.ini`.
2. Drop both files into `<GTA V>/scripts/`.

## Configuration

All timings, detection radii, probabilities, Heat values, and HUD toggles live in [`GTAVI_DynamicDispatch.ini`](GTAVI_DynamicDispatch.ini).

## Building from source

Requires the .NET 8 SDK (builds against `net48` using NuGet reference assemblies; `nuget.config` is included at the repo root).

```powershell
dotnet restore
dotnet build -c Release
```

Build output goes to `src/GTAVI_DynamicDispatch/bin/Release/net48/`:
- `GTAVI_DynamicDispatch.dll`
- `GTAVI_DynamicDispatch.ini`

## Repository layout

```text
GTAVI_DynamicDispatch.sln
GTAVI_DynamicDispatch.ini
nuget.config
src/
  GTAVI_DynamicDispatch/
    GTAVI_DynamicDispatch.csproj
    DynamicDispatchScript.cs
    Config/        ModConfig.cs
    Models/        CrimeEvent.cs, CrimeSceneRecord.cs, HeatState.cs
    Core/          WorldScanCache.cs, RelativeProtection.cs
    Detection/     CrimeDetector.cs, WitnessScanner.cs, SurveillanceManager.cs, PlayerProfileTracker.cs
    Dispatch/      WantedSuppressor.cs, WitnessCallStateMachine.cs, InvestigationManager.cs, HeatManager.cs
    UI/            WantedStarsHud.cs, WitnessHudRenderer.cs
```

## License

[MIT](LICENSE)
