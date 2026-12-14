# Implementation plan

## Milestone 0 — repository baseline

- [x] Independent .NET solution and WPF shell.
- [x] ATVV UUIDs, opcodes, capability/audio-start/audio-sync parsers.
- [x] Stateful IMA ADPCM decoder with synchronization.
- [x] PCM WAV writer and audio sink abstraction.
- [x] Deterministic unit tests for protocol and decoder primitives.

## Milestone 1 — G9N9N Bluetooth and voice

- [x] Windows BLE discovery for paired Chromecast/Voice Remote names.
- [x] Connect and enumerate ATVV service/characteristics.
- [x] Subscribe to Control and Audio notifications.
- [x] Capability negotiation and Playback-to-Capture MIC_OPEN fallback.
- [x] Voice-session state handling, MIC_CLOSE and session keep-alive.
- [x] Reassemble negotiated audio frames, decode IMA ADPCM, save WAV.
- [ ] Verify command/notification layouts and decoded audio on the user's actual G9N9N firmware.

## Milestone 2 — G9N9N buttons

- [x] BthPort Event 402 ETW session and event payload parsing.
- [x] One-time GATT UUID marker probe to bind the target device's ACL connection.
- [x] Decode documented G9N9N indexed and Consumer Usage report variants.
- [x] Default single-press and long-hold mapping table.
- [x] Windows SendInput action executor; actions are opt-in and disabled until ETW binding succeeds.
- [ ] Verify every button down/up, repeat, and special key on the target G9N9N.
- [ ] Confirm BthPort raw ETW payload settings and permissions on the target Windows build.

## Milestone 3 — desktop integration

- [x] Device scan/connect/disconnect UI.
- [x] Live diagnostics and WAV recording.
- [x] ETW monitor controls and device-bound event diagnostics.
- [ ] User-configurable mapping editor and settings persistence.
- [ ] Tray/background behavior after core reliability is established.

## Milestone 4 — optional virtual microphone

- [ ] Evaluate a signed, supportable virtual audio driver strategy.
- [ ] Keep driver installation separate from the ordinary user-mode application.
- [ ] Stream decoded PCM through a documented audio endpoint.
- [ ] Verify install/update/uninstall and standard-user runtime behavior.

The virtual microphone is optional and is not included in the initial scope.
