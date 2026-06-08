# BT-KMA — Claude Code Project Brief

## What It Is

BT-KMA is a **Windows + macOS** system tray / menu bar application that makes a PC act as a
Bluetooth peripheral — simultaneously providing:

- **HID** (keyboard + mouse forwarding to paired devices via BLE GATT)
- **A2DP Sink** (receives stereo audio from paired devices, plays through PC speakers)
- **Mic Share** (streams PC microphone to paired devices — full duplex audio)

Multiple devices (iPad, iPhone, MacBook, Android) can be paired and stay persistently connected.
A quick-switch engine atomically redirects HID input and audio between devices via screen edge
detection, hotkeys, or tray/menu bar clicks.

No client-side agent required on paired devices. No kernel drivers. No managed cloud. No mic
(HFP/SCO) — mic is delivered via RTP/UDP on Windows, SCO or RTP on macOS.

---

## Full Duplex Audio Per Device

```
iPad / iPhone
  ├── Plays audio  ──A2DP──────────────► PC speakers   (via WASAPI / CoreAudio)
  └── Uses PC mic  ◄──RTP/UDP (Win)───── PC microphone (via WASAPI capture)
                   ◄──SCO/RTP  (Mac)──── PC microphone (via CoreAudio capture)
```

All connected devices can receive the PC mic stream simultaneously (UDP broadcast).
Only one device plays audio at a time (A2DP single active stream — AVDTP suspend/resume on switch).

---

## Platform Targets

| Platform  | Language        | UI              | Status    |
|-----------|-----------------|-----------------|-----------|
| Windows 10/11 | C# WPF/WinUI3 | System Tray   | Primary   |
| macOS 12+ | Swift / AppKit  | Menu Bar        | Primary   |
| iOS/iPadOS | —              | —               | ❌ MFi blocks HID peripheral role |

---

## Repository Structure (Monorepo)

```
bt-kma/
├── CLAUDE.md                          ← this file
├── FUNCTION-SPEC.md                   ← full function specification
│
├── core/                              ← platform-agnostic logic (reimplemented per platform)
│   ├── DeviceManager
│   ├── QuickSwitchEngine
│   ├── AudioRouter
│   ├── MicModule (RTP logic)
│   ├── AVDTP protocol
│   ├── SBC codec (libsbc wrapper)
│   └── Persistence / Settings
│
├── windows/
│   ├── BtKma.sln
│   ├── BtKma/
│   │   ├── Platform/
│   │   │   ├── WinRTGATT.cs           ← IBLEAdapter
│   │   │   ├── Win32A2DP.cs           ← IA2DPAdapter
│   │   │   ├── WASAPIAudio.cs         ← IAudioAdapter
│   │   │   └── Win32InputHook.cs      ← IInputCapture
│   │   └── UI/
│   │       ├── TrayIcon.cs
│   │       └── SettingsWindow.xaml
│   └── native/
│       └── sbc_wrapper.dll
│
└── macos/
    ├── BtKma.xcodeproj
    └── BtKma/
        ├── Platform/
        │   ├── CoreBTGATT.swift        ← IBLEAdapter
        │   ├── IOBluetoothA2DP.swift   ← IA2DPAdapter
        │   ├── CoreAudioAdapter.swift  ← IAudioAdapter
        │   └── CGEventCapture.swift    ← IInputCapture
        └── UI/
            ├── MenuBarController.swift
            └── SettingsView.swift
```

Core logic is **reimplemented in both C# and Swift** from the shared spec. The spec is the source
of truth that keeps both implementations in sync. No cross-language FFI required.

---

## Platform Interface Contracts

Each platform module implements one of these interfaces. Core logic only calls interfaces.

```
IBLEAdapter
  start(), stop()
  setRandomAddress(deviceId, address)
  setActiveConnection(handle)
  setBroadcastMode(bool)
  sendKeyboardReport(report)
  sendMouseReport(report)
  onCentralConnected(id, address)
  onCentralDisconnected(id)

IA2DPAdapter
  start(), stop()
  registerSDP()
  suspendStream(deviceId)
  resumeStream(deviceId)
  onAVDTPConnect(handle, bdAddr)
  negotiateCodec(capabilities) → CodecConfig
  onAVDTPStart(handle)
  onAVDTPSuspend(handle)
  onAVRCPCommand(command)
  decodeSBC(packet) → PCMBuffer

IAudioAdapter
  init()
  setOutputDevice(deviceId)
  enqueueBuffer(deviceId, pcmBuffer)
  setVolume(deviceId, level)
  getOutputDevices() → List<AudioDevice>
  getMicDevices() → List<AudioDevice>
  startMicCapture(deviceId) → MicStream
  stopMicCapture()

IInputCapture
  start(), stop()
  onKeyboardEvent(callback)
  onMouseEvent(callback)
```

---

## Bluetooth Stack Summary

### HID (BLE GATT)
- Service UUID: 0x1812
- PC role: GATT Peripheral; paired device role: Central
- BLE Random Address per device — each paired device sees a unique BLE identity
- Characteristics: HID Information (0x2A4A), Report Map (0x2A4B), HID Control Point (0x2A4C),
  Report (0x2A4D), Protocol Mode (0x2A4E)
- Windows: WinRT `GattServiceProvider` + `WH_KEYBOARD_LL` / `WH_MOUSE_LL`
- macOS: `CBPeripheralManager` + `CGEvent` tap

### A2DP Sink (Classic BT)
- Profiles: A2DP Sink (0x110B) + AVRCP Target (0x110E)
- PC role: Classic BT Peripheral (headphones/speaker)
- Codec: SBC baseline; AAC future
- Transport: L2CAP PSM 0x0019 (AVDTP signaling + media)
- Shared BD_ADDR across Classic BT connections (normal — same as Bluetooth speakers)
- Windows: Win32 `AF_BTH` Winsock + `BluetoothSetServiceState` + WASAPI
- macOS: `IOBluetoothL2CAPChannel` + `IOBluetoothSDPServiceRecord` + CoreAudio

### Mic Share
- Windows: WASAPI capture → OPUS/G.711 RTP → UDP port 5004 → paired device
  - Paired device receives PC mic as a network audio input
  - VB-Audio Virtual Cable bridges RTP stream into a Windows virtual mic device
- macOS: IOBluetooth SCO (preferred, pure BT) or RTP/UDP fallback
- All connected devices receive mic stream simultaneously (UDP multicast/broadcast)
- Full duplex: A2DP in + Mic out operate concurrently per device

### SDP Records Advertised
```
BD_ADDR: <PC Bluetooth Address>
├── HID Service (0x1812)       — keyboard + mouse
├── A2DP Sink  (0x110B)        — stereo audio receiver
└── AVRCP      (0x110E)        — media play/pause/skip/volume
```
iOS/iPadOS presents this as a single accessory with multiple capabilities (same pattern as AirPods).

---

## Multi-Device

- **Always-connected model** — all paired devices stay connected simultaneously; no reconnect on switch
- **Connection limit** — ~7 devices per BT adapter (BLE piconet limit); unlimited with multiple adapters
- **Unlimited paired devices** — only connected slots are radio-limited
- **Connection priority queue** — configurable which devices hold connection slots when > 7 paired
- **A2DP** — multiple connected, one active audio stream; AVDTP suspend/resume on switch
- **HID** — one active target (or broadcast mode: all devices receive same input)
- **Mic** — UDP stream broadcast to all devices with mic role enabled

---

## Quick Switch

### Latency Targets
| Action               | Target  |
|----------------------|---------|
| HID redirect         | < 1ms   |
| Mic redirect         | < 1ms   |
| A2DP suspend old     | < 100ms |
| A2DP resume new      | < 200ms |
| UI feedback          | < 100ms |
| **Total end-to-end** | **< 500ms** |

### Switch Triggers
1. **Screen edge** — cursor hits configured edge → atomic switch (HID + audio + mic)
2. **Hotkey** — global key combo per device or cycle next/previous
3. **Tray/menu bar click** — explicit device selection
4. **Auto-follow audio** — switch when a device initiates A2DP stream

### Switch Sequence
```
1. A2DPModule.suspendStream(oldDevice)      async ~100ms
2. HIDModule.setActiveConnection(newHandle) sync  ~1ms
3. MicModule.setActiveDevice(newDeviceId)   sync  ~1ms
4. A2DPModule.resumeStream(newDevice)       async ~200ms
5. TrayUI.setActiveIndicator(newDeviceId)   sync  ~16ms
```

### Screen Edge Mapping
- Each screen edge (Left / Right / Top / Bottom) maps to a device
- Dead zone: configurable 1–20px from edge (default 2px)
- Dwell time: configurable 0–500ms before trigger (default 0ms)
- Multi-monitor modes: PrimaryOnly / AllMonitors / PerMonitor

---

## Key Implementation Notes

### Windows
- WinRT GATT peripheral requires Windows 10 1703+ (Creators Update)
- `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks require dedicated message loop thread
- `AF_BTH` + `BTHPROTO_L2CAP` for raw L2CAP sockets
- `BluetoothSetServiceState` lives in `bthprops.lib`
- libsbc compiled as native DLL, P/Invoked from C#
- WASAPI shared mode sufficient (no exclusive mode needed)
- App requires Bluetooth capability in manifest; may need admin for hooks
- VB-Audio Virtual Cable required for mic share — auto-detect on startup, prompt if missing

### macOS
- `IOBluetooth` has deprecated APIs in macOS 13+ — still functional, monitor for removal
- `CBPeripheralManager` requires `NSBluetoothAlwaysUsageDescription` in Info.plist
- `CGEvent` tap requires Accessibility permission (prompt on first launch)
- Menu bar app: `LSUIElement = YES` in Info.plist
- App Sandbox likely needs to be disabled for BT Classic access
- SCO mic path preferred over RTP when available

### Both Platforms
- AVDTP protocol must be implemented (signaling + media channel management)
- SBC decode via libsbc — same C library, platform-appropriate FFI
- Config written atomically: write to `.tmp` then rename to prevent corruption on crash
- Exponential backoff reconnect: start 5s, max 5min interval

---

## Out of Scope
- ❌ HFP / HSP / SCO on Windows (SCO not user-mode accessible)
- ❌ AAC / aptX codec (SBC only, v1)
- ❌ Client-side agent on paired devices
- ❌ Cloud sync or accounts
- ❌ iOS/iPadOS as host

---

## Reference Spec
See `FUNCTION-SPEC.md` for full per-function documentation of all 15 modules.

---

## References
- [WinRT GattServiceProvider](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattserviceprovider)
- [Win32 Bluetooth Winsock (AF_BTH)](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-programming-with-windows-sockets)
- [BluetoothSetServiceState](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothsetservicestate)
- [CoreBluetooth CBPeripheralManager](https://developer.apple.com/documentation/corebluetooth/cbperipheralmanager)
- [IOBluetooth Framework](https://developer.apple.com/documentation/iobluetooth)
- [A2DP Specification 1.4](https://www.bluetooth.com/specifications/specs/advanced-audio-distribution-profile-1-4/)
- [AVDTP Specification 1.3](https://www.bluetooth.com/specifications/specs/audio-video-distribution-transport-protocol-1-3/)
- [HID over GATT Profile 1.0](https://www.bluetooth.com/specifications/specs/hid-over-gatt-profile-1-0/)
- [libsbc](https://git.kernel.org/pub/scm/bluetooth/sbc.git)
- [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)
