# Implementation plan

## Milestone 0 — repository baseline

- [x] Independent .NET solution and WPF shell.
- [x] ATVV UUIDs, control opcodes, capability/audio-start/audio-sync parsers.
- [x] Stateful IMA ADPCM decoder with sync support.
- [x] PCM WAV writer and audio sink abstraction.
- [x] Deterministic unit tests for protocol and decoder primitives.

## Milestone 1 — G9N9N Bluetooth

- [ ] Discover and identify the paired G9N9N on Windows.
- [ ] Connect using Windows BLE APIs.
- [ ] Enumerate ATVV GATT service and characteristics.
- [ ] Subscribe to Control and Audio notifications.
- [ ] Write capability negotiation and microphone control packets.
- [ ] Handle disconnect, cancellation, notification ordering and reconnect.

Acceptance: a real G9N9N connects, reports negotiated capabilities, and cleanly disconnects/reconnects without leaving a stale session.

## Milestone 2 — voice capture and audio

- [ ] Implement a tested ATVV voice-session state machine.
- [ ] Handle firmware-specific MIC_OPEN mode fallback only when observed/required.
- [ ] Capture AUDIO_START session ID and use it for close/keep-alive.
- [ ] Parse AUDIO_SYNC and reset the decoder state.
- [ ] Validate actual G9N9N frame format and nibble ordering against recorded samples.
- [ ] Stream decoded PCM to WAV without gaps or corrupt RIFF headers.

Acceptance: repeatable real-device recordings are intelligible and have correct duration/sample rate. Packet captures and sample fixtures are retained for regression tests.

## Milestone 3 — G9N9N buttons

- [ ] Implement the verified Windows BthPort ETW event source.
- [ ] Decode supported G9N9N HID report variants and reject ATVV packets.
- [ ] Verify key down/up, repeat, debounce and reconnect behavior.
- [ ] Add editable key-to-Windows-action mappings.

Acceptance: every supported key is verified on the user's actual G9N9N firmware. Unsupported reports are logged and never trigger a guessed action.

## Milestone 4 — desktop integration

- [ ] Device scan/connect/disconnect UI.
- [ ] Live diagnostic log and exportable diagnostics.
- [ ] Audio recording controls and output folder settings.
- [ ] Tray/background behavior only after core reliability is established.

## Milestone 5 — optional virtual microphone

- [ ] Evaluate a signed, supportable virtual audio driver strategy.
- [ ] Keep driver installation separate from the ordinary user-mode application.
- [ ] Stream decoded PCM through a documented audio endpoint.
- [ ] Verify install/update/uninstall and standard-user runtime behavior.

The virtual microphone is optional and does not block the core G9N9N remote/audio functionality.
