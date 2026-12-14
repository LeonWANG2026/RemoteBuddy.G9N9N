# RemoteBuddy.G9N9N

An independent C# Windows desktop application for the Google Chromecast Voice Remote **G9N9N** (VID 18D1, PID 9450).

This repository does not copy or translate Remote Buddy source code. Publicly documented device behavior is used as a protocol reference; implementation code is authored independently.

## Scope

- G9N9N only; no generic multi-remote framework.
- Windows desktop/WPF only.
- BLE connection and ATVV GATT voice sessions.
- IMA ADPCM decode and WAV recording for audio diagnostics.
- BthPort ETW capture with a one-time GATT marker probe to bind the active ACL connection to the selected remote.
- Documented G9N9N button decoding and default Windows key mappings.
- No local ASR, cloud speech service, ESP32, mobile app, or virtual microphone driver.

## Device and protocol

- Windows HID identity: VID 18D1, PID 9450. BLE discovery name and identifier may differ.
- ATVV service: AB5E0001-5A21-4F05-BC7D-AF01F617B664
- ATVV TX: AB5E0002-5A21-4F05-BC7D-AF01F617B664
- ATVV Audio: AB5E0003-5A21-4F05-BC7D-AF01F617B664
- ATVV Control: AB5E0004-5A21-4F05-BC7D-AF01F617B664

Firmware revisions can vary. The app negotiates capabilities and uses the reported frame size; raw packet layouts still require real-device validation.

## Build

Requires the .NET 10 SDK and Windows.

```powershell
dotnet restore .\RemoteBuddy.G9N9N.sln
dotnet build .\RemoteBuddy.G9N9N.sln -c Release
dotnet test .\RemoteBuddy.G9N9N.sln -c Release
```

## Run and permissions

1. Pair the G9N9N in Windows Bluetooth settings.
2. Start the app and scan/connect to the remote.
3. Voice sessions run as a standard user; WAV files are saved under Documents\RemoteBuddy.G9N9N\Recordings.
4. To capture button events, launch the app as administrator, then start the BthPort monitor. It sends a one-time GATT UUID marker probe to bind ETW packets to the selected remote.
5. The key-mapping checkbox remains disabled until that binding succeeds. It is also unchecked by default; enable it only after confirming the logged button edges.

BthPort raw ETW payload logging may require optional registry settings. The app never changes them automatically because they enable sensitive Bluetooth payload logging. Review [Windows setup and permissions](docs/WINDOWS-SETUP.md) and the opt-in script before using it.

## Current development status

The repository contains the BLE/ATVV transport, voice-session flow, audio frame decoder, WAV writer, BthPort ETW marker-binding path, G9N9N report parser, and default key action layer. The remaining acceptance gate is real G9N9N testing across voice, all button edges, and firmware variations. A green CI build is not a substitute for hardware verification.

See:
- [Implementation plan](docs/IMPLEMENTATION-PLAN.md)
- [Windows setup and permissions](docs/WINDOWS-SETUP.md)
- [Hardware validation checklist](docs/HARDWARE-VALIDATION.md)
- [Technical notes](docs/TECHNICAL-NOTES.md)
