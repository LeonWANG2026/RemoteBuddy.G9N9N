# Technical notes and implementation cautions

## Independence and licensing

This repository's source is written independently. The reference project Remote Buddy for Windows is GPL-3.0-only; its source files are not copied or translated here. Keep this repository's implementation history and design notes independent. Before redistributing binaries or combining with third-party libraries/drivers, review each dependency's license and obtain appropriate legal review where required.

## ATVV parsing status

The UUIDs and opcode values in the protocol module are protocol constants identified during research. Capability response layouts and legacy firmware variations require packet-capture confirmation. The current parser is an initial defensive scaffold, not a claim that every G9N9N firmware revision is supported. Preserve raw packets in test fixtures (with identifying Bluetooth addresses removed) before expanding parsing logic.

The meaning and byte layout of AUDIO_SYNC must be verified against actual notifications before relying on its predictor/frame-index interpretation.

## Audio decoder status

IMA ADPCM uses a stateful predictor and step index. The current decoder is a codec primitive; its nibble ordering, packet header removal, predictor initialization, and frame boundaries have not yet been validated against G9N9N captures. Do not treat successful unit tests on synthetic nibbles as proof of device audio compatibility.

## Windows input capture

The G9N9N key path may require Windows BthPort ETW rather than a conventional HID read. ETW provider metadata and event payloads can vary by Windows build and adapter. The Windows-specific collector is intentionally not stubbed as a fake working implementation. Add it only after collecting and documenting actual event payloads on the target machine.
