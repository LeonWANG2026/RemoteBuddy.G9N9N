# G9N9N hardware validation checklist

Record Windows build, remote firmware/batch identifier, Bluetooth adapter, and test date with every run. Do not commit Bluetooth addresses, raw ETL files, or unredacted packet captures.

## Identity and connection

- [ ] Confirm the physical remote is G9N9N.
- [ ] Pair it in Windows Bluetooth settings.
- [ ] Confirm the application discovers the remote by its advertised name.
- [ ] Connect, disconnect, reconnect, sleep/resume.
- [ ] Record the Windows device instance ID locally (do not commit it).

## ATVV

- [ ] Confirm the four ATVV UUIDs are discovered on the device.
- [ ] Capture capability request/response.
- [ ] Confirm negotiated protocol version, codec, interaction and frame size.
- [ ] Capture START_SEARCH, MIC_OPEN, AUDIO_START and session ID.
- [ ] Test Playback mode; if unanswered, verify Capture-mode fallback behavior.
- [ ] Capture AUDIO_SYNC and validate predictor/step index/frame counter.
- [ ] Confirm MIC_CLOSE and MIC_EXTEND behavior.
- [ ] Test short tap, long hold, hands-free toggle and repeated voice-key presses.

## Audio

- [ ] Save raw notification payloads locally with timestamps.
- [ ] Verify G9N9N frame size and packet reassembly against captures.
- [ ] Verify IMA ADPCM nibble order and sync behavior against known recorded speech.
- [ ] Inspect generated WAV duration, sample rate, clipping and intelligibility.
- [ ] Test packet loss, delayed notifications, early stop and reconnect.

## Buttons and ETW

- [ ] Launch the app elevated for BthPort ETW monitoring.
- [ ] Review the optional raw ETW registry script and company policy before enabling sensitive payload logging.
- [ ] Confirm the one-time GATT marker request is observed and binds the expected ACL connection.
- [ ] Confirm the monitor only accepts inbound notifications from the bound ACL connection.
- [ ] Verify all supported HID attributes and report shapes for the user's firmware.
- [ ] Validate each key's press and release report.
- [ ] Validate short press, long press, repeat and simultaneous key behavior.
- [ ] Only after candidate edges are correct, enable the key-mapping checkbox and test every default action.
- [ ] Confirm other Bluetooth devices do not generate mapped key events.

Do not mark an item complete based only on protocol documents or synthetic packet tests. Hardware acceptance must be performed on the target Windows PC and the user's actual remote.
