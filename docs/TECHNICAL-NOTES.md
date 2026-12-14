# Technical notes and implementation cautions

## Independence and licensing

This repository's source is written independently. Remote Buddy for Windows is GPL-3.0-only; do not copy, translate, or port its implementation code. Use public protocol documentation and observed device behavior as references, and keep this repository's implementation history and design notes independent. Before redistributing binaries or combining with third-party libraries/drivers, review each dependency's license and obtain appropriate legal review where required.

## ATVV transport and connection behavior

The Windows BLE client discovers the ATVV service and its three characteristics, attaches notification handlers before enabling notifications, subscribes Audio before Control, and sends the capability request only after both subscriptions succeed. GATT discovery follows the reference Windows behavior: use the Windows cache first and retry uncached discovery only when discovery fails. CCCD subscription retries are limited to transient `Unreachable` results. The client uses `WriteClientCharacteristicConfigurationDescriptorWithResultAsync` so a returned GATT protocol error is logged separately from a WinRT exception. If WinRT throws `0x80650003` (`The attribute cannot be written`), it performs a diagnostic fallback that explicitly enumerates UUID `0x2902`, reads the current CCCD value when possible, and writes the standard Notify bit (`01 00`) through the descriptor API. A direct-write failure is still fatal; the app never pretends that notifications are enabled. ATT `ProtocolError` responses such as `0x03 Write Not Permitted` are not retried or bypassed.

The client also reads the standard Device Information service on a best-effort basis and logs manufacturer, model, firmware, hardware, software, and PnP identity. This is diagnostic information: missing Device Information characteristics must not block ATVV connection.

The UUIDs and opcode values are protocol constants. Capability response layouts and legacy firmware variations still require packet-capture confirmation. The current parser is an initial defensive implementation, not a claim that every G9N9N firmware revision is supported.

## Audio decoder status

IMA ADPCM uses a stateful predictor and step index. The current decoder is a codec primitive. Its nibble ordering, packet header removal, predictor initialization, AUDIO_SYNC frame-counter alignment, and frame boundaries have not yet been validated against G9N9N captures. In particular, a passing synthetic unit test is not proof of device audio compatibility.

The decoder currently assumes that the negotiated frame size is the number of encoded ADPCM bytes in each frame and that audio notifications can be concatenated into that frame stream. Validate this against raw notification captures before relying on generated WAV files.

## Windows input capture

The Windows app currently implements BthPort ETW Event 402 collection and a one-time random GATT marker probe to associate the active ACL connection handle with the selected G9N9N. It requires an elevated process on typical Windows configurations. Raw Bluetooth payload logging is a separate, sensitive registry opt-in and is never enabled automatically.

The current button parser is deliberately restricted to the known G9N9N HID notification attributes `0x0029` and `0x0046`. It recognizes indexed reports, Consumer Usage reports, Report-ID forms, and explicit all-zero release reports. Unknown non-zero payloads are rejected rather than being mistaken for key releases. This avoids synthetic key-up edges but means new firmware layouts must be captured and added with tests before being enabled.

ETW provider metadata, event payloads, GATT attribute handles, and report layouts can vary by Windows build, Bluetooth adapter, and remote firmware. The current fixed-attribute filter is narrower than a dynamically discovered HID-service handle range; retain that restriction unless a real-device capture supports a safe expansion. Never accept arbitrary GATT notifications as key reports, because ATVV Control and Audio traffic must not become keyboard input.
