# Windows setup and permissions

## Requirements

- Windows 10/11 with Bluetooth Low Energy support.
- .NET 10 SDK for building; the published app will be self-contained only if a future publish profile explicitly requests it.
- G9N9N paired in Windows Bluetooth settings before scanning from the app.

## Permission model

| Feature | Expected privilege |
|---|---|
| BLE discovery and GATT connection | Standard user |
| Voice-session commands and WAV recording | Standard user |
| Windows SendInput key mapping | Standard user; target application may apply its own integrity/UAC restrictions |
| BthPort real-time ETW session | Administrator on typical Windows configurations |
| Enabling BthPort raw-payload registry settings | Administrator; manual opt-in only |
| Virtual microphone driver | Not included in this project |

The app does not request elevation at startup. Only the BthPort monitor requires an elevated process. If you need both BLE and ETW in one run, launch the desktop app as administrator after pairing the remote.

## BthPort raw payload logging

Windows may redact or truncate Bluetooth driver ETW payloads unless the BthPort parameters permit raw event data. The optional script scripts/Enable-BthPortEtwRawLogging.ps1 writes:

- EtwLogSensitiveData = 1
- MaxEtwBytes = 1024
- EtwDropLargeEvents = 0

These settings enable sensitive Bluetooth ETW payload logging. They are not applied by the app. Review company security policy and the script before running it in an elevated PowerShell session. BthPort.sys may require a Bluetooth adapter cycle or Windows reboot before the change takes effect.

The ETW monitor first starts a trace session, then the app sends a one-time random GATT service UUID query through the selected G9N9N. The matching outbound ATT request binds the ACL connection handle to that selected BLE device. Only inbound HID notifications on the known G9N9N report attributes are considered for key decoding.

## Diagnostics

- BLE service/characteristic discovery and ATVV packets appear in the application log.
- Decoded audio is saved under Documents/RemoteBuddy.G9N9N/Recordings.
- ETW binding and candidate key edges appear in the log.
- Do not share ETL captures or raw Bluetooth packets publicly without reviewing them for device identifiers and personal data.
