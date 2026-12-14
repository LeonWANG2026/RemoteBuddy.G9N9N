# G9N9N hardware validation checklist

Record the Windows build, remote firmware/batch identifier, Bluetooth adapter, and test date with every run.

## Identity and connection

- [ ] Confirm the physical remote is G9N9N.
- [ ] Record Windows device instance ID and BLE address (do not commit personal identifiers).
- [ ] Confirm VID/PID where Windows exposes them: 18D1 / 9450.
- [ ] Connect, disconnect, reconnect, sleep/resume.

## ATVV

- [ ] Record service and characteristic UUIDs discovered on the device.
- [ ] Capture capability request/response.
- [ ] Confirm codec, interaction mode and frame size from the actual response.
- [ ] Capture START_SEARCH, MIC_OPEN, AUDIO_START and session ID.
- [ ] Capture AUDIO_SYNC packets and validate predictor/step index.
- [ ] Confirm MIC_CLOSE and AUDIO_STOP behavior.
- [ ] Confirm keep-alive requirements empirically before enabling them.

## Audio

- [ ] Save raw notification payloads as test fixtures with timestamps.
- [ ] Determine whether the G9N9N firmware uses raw ADPCM frames or an in-band header.
- [ ] Verify nibble order and sync behavior against known recorded speech.
- [ ] Save decoded WAV and inspect duration, sample rate, clipping and intelligibility.
- [ ] Test packet loss, delayed notifications, early stop and reconnect.

## Buttons

- [ ] Record BthPort ETW provider/event metadata on the target Windows build.
- [ ] Validate each key's press and release report.
- [ ] Validate short press, long press, repeat and simultaneous key behavior.
- [ ] Verify all mappings before enabling Windows actions.

Do not mark a checklist item complete based only on a protocol document or simulated packet.
