# RemoteBuddy.G9N9N

A Windows desktop application written independently in C# for the Google Chromecast Voice Remote **G9N9N** (VID `18D1`, PID `9450`).

> This repository is an independent implementation. It does not copy or translate Remote Buddy source code. Publicly documented device/protocol behavior is used as a technical reference; all implementation code here is authored for this project.

## Scope

- G9N9N only; no generic multi-remote framework.
- Windows desktop only (WPF).
- BLE/ATVV voice session, audio frame parsing and IMA ADPCM decoding.
- G9N9N button input and user-configurable Windows actions.
- PCM/WAV diagnostics and an audio-output abstraction.
- Optional virtual microphone is a later, separate driver-backed feature. It is not required for the first usable build.
- No local ASR, cloud speech service, ESP32, mobile app, or virtual microphone driver in the initial milestone.

## Device facts used by the implementation

- Bluetooth identity: VID `18D1`, PID `9450` (Windows HID identity; BLE discovery may expose a different device identifier).
- ATVV service: `AB5E0001-5A21-4F05-BC7D-AF01F617B664`
- ATVV TX: `AB5E0002-5A21-4F05-BC7D-AF01F617B664`
- ATVV Audio: `AB5E0003-5A21-4F05-BC7D-AF01F617B664`
- ATVV Control: `AB5E0004-5A21-4F05-BC7D-AF01F617B664`

Protocol details vary across firmware batches. The implementation must negotiate capabilities and validate packet lengths rather than assuming one fixed frame layout.

## Repository layout

- `src/RemoteBuddy.G9N9N.Core`: protocol, audio decoder, WAV output and domain logic.
- `src/RemoteBuddy.G9N9N.App`: Windows WPF application.
- `tests/RemoteBuddy.G9N9N.Core.Tests`: deterministic protocol/audio tests.
- `docs`: implementation notes, hardware validation checklist and decisions.

## Build

Requires the .NET 10 SDK and Windows for the WPF application.

```powershell
dotnet restore .\RemoteBuddy.G9N9N.sln
dotnet build .\RemoteBuddy.G9N9N.sln -c Release
dotnet test .\RemoteBuddy.G9N9N.sln -c Release
```

## Current status

The initial repository baseline establishes the solution, protocol primitives, stateful IMA ADPCM decoder, WAV writer, WPF shell, and tests. Real G9N9N BLE connection, Windows BthPort ETW button capture, and end-to-end hardware validation are tracked as subsequent milestones; they must not be described as complete until tested on the target Windows machine and remote.

See [docs/IMPLEMENTATION-PLAN.md](docs/IMPLEMENTATION-PLAN.md) and [docs/HARDWARE-VALIDATION.md](docs/HARDWARE-VALIDATION.md).
