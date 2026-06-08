# BT-KVM — Function Specification

## Platform Targets
- **Windows 10/11** — C# WPF/WinUI3
- **macOS 12+** — Swift / AppKit

---

## Module Index

1.  [Device Manager](#1-device-manager)
2.  [BLE HID Module](#2-ble-hid-module)
3.  [A2DP Sink Module](#3-a2dp-sink-module)
4.  [Mic Share Module](#4-mic-share-module)
5.  [Full Duplex Audio Manager](#5-full-duplex-audio-manager)
6.  [Quick Switch Engine](#6-quick-switch-engine)
7.  [Screen Edge Detector](#7-screen-edge-detector)
8.  [Hotkey Manager](#8-hotkey-manager)
9.  [Audio Router](#9-audio-router)
10. [Virtual Mic Driver Bridge](#10-virtual-mic-driver-bridge)
11. [Connection Priority Manager](#11-connection-priority-manager)
12. [Tray / Menu Bar UI](#12-tray--menu-bar-ui)
13. [Settings Manager](#13-settings-manager)
14. [Notification Service](#14-notification-service)
15. [Multi-Adapter Manager](#15-multi-adapter-manager)
16. [Persistence Layer](#16-persistence-layer)

---

## 1. Device Manager

Central registry for all paired and connected Bluetooth devices.

### Data Models

```
Device {
    id:                  UUID
    name:                string
    bdAddr:              string              // Classic BT BD_ADDR
    bleRandomAddr:       string              // BLE random address (unique per device)
    type:                enum [iPad, iPhone, Mac, Android, Other]
    roles:               Set<enum [HID, Audio, Mic]>
    state:               enum [Unpaired, Paired, Connecting, Connected, Suspended, Lost]
    activeFeatures:      Set<enum [HID, Audio, Mic]>
    assignedEdge:        enum [Left, Right, Top, Bottom, None]
    assignedAdapter:     AdapterID | null
    connectionPriority:  int                 // lower = higher priority for connection slots
    lastSeen:            DateTime
    volume:              float               // per-device audio volume 0.0–1.0
    micEnabled:          bool                // whether this device receives mic stream
}

ConnectionSlot {
    deviceId:    UUID
    bleHandle:   handle | null
    a2dpHandle:  handle | null
    micEndpoint: UDPEndpoint | null
    state:       enum [Active, Standby]
}
```

### Functions

#### `DeviceManager.init()`
- Loads persisted device list from config
- Initializes all available BT adapters via AdapterManager
- Begins background connection attempts to top-N devices by priority
- Starts ConnectionPriorityManager

#### `DeviceManager.pairDevice(bdAddr) → Device`
- Initiates Bluetooth pairing flow with target device
- Assigns unique BLE random address for this device
- Registers combined SDP record (HID + A2DP + AVRCP)
- Persists device to config
- Returns new Device record

#### `DeviceManager.unpairDevice(deviceId)`
- Tears down all active connections for device
- Removes SDP records
- Removes device from persisted config and connection slots

#### `DeviceManager.connectDevice(deviceId)`
- Establishes BLE GATT connection (HID role)
- Establishes Classic BT L2CAP connection (A2DP role)
- Starts RTP mic stream to device if mic role enabled
- Updates device state to `Connected`
- Registers connection slot

#### `DeviceManager.disconnectDevice(deviceId)`
- Gracefully closes BLE + A2DP + mic connections
- Updates device state to `Paired`
- Frees connection slot (triggers ConnectionPriorityManager to connect next device)
- Does not unpair

#### `DeviceManager.getActiveDevice() → Device`
- Returns device currently receiving HID input and audio output

#### `DeviceManager.setActiveDevice(deviceId)`
- Delegates to QuickSwitchEngine for atomic switch
- No-op if device is already active

#### `DeviceManager.onDeviceLost(deviceId)`
- Updates state to `Lost`
- Frees connection slot
- Triggers auto-switch to next available connected device
- Begins background reconnect with exponential backoff (start 5s, max 5min)
- Emits notification

#### `DeviceManager.getConnectedDevices() → List<Device>`
- Returns all devices in `Connected` or `Suspended` state

#### `DeviceManager.getPairedDevices() → List<Device>`
- Returns all paired devices regardless of connection state

#### `DeviceManager.setDeviceRole(deviceId, roles: Set<Role>)`
- Updates which features are enabled for a device (HID / Audio / Mic / any combo)
- Reconnects affected services if device is currently connected

#### `DeviceManager.setDeviceVolume(deviceId, level: float)`
- Updates per-device volume
- Passes to AudioRouter immediately if device is active

---

## 2. BLE HID Module

Manages the PC as a BLE GATT HID peripheral. Keyboard and mouse input captured from
physical devices is forwarded as HID reports to the active connected device.

### Platform APIs
- **Windows:** WinRT `GattServiceProvider`, `GattLocalCharacteristic`, `WH_KEYBOARD_LL`, `WH_MOUSE_LL`
- **macOS:** `CBPeripheralManager`, `CGEvent` tap

### GATT Services Advertised
```
HID Service (0x1812)
  ├── HID Information     (0x2A4A)  — version, country, flags
  ├── Report Map          (0x2A4B)  — HID descriptor: keyboard + mouse
  ├── HID Control Point   (0x2A4C)  — suspend/exit suspend
  ├── Report              (0x2A4D)  — input report (notify), output report (write)
  └── Protocol Mode       (0x2A4E)  — boot vs report protocol
```

### Functions

#### `HIDModule.start()`
- Registers GATT HID service with all characteristics
- Begins BLE advertisement per paired device (each with its unique random address)
- Installs `WH_KEYBOARD_LL` + `WH_MOUSE_LL` hooks on dedicated thread (Windows)
- Installs `CGEvent` tap with Accessibility permission check (macOS)

#### `HIDModule.stop()`
- Unregisters GATT service and stops advertisement
- Removes all input hooks / event taps

#### `HIDModule.setActiveConnection(connectionHandle)`
- Sets which BLE connection handle receives HID reports
- All other connections stay open but receive nothing
- Latency target: < 1ms (in-memory pointer swap)

#### `HIDModule.setBroadcastMode(enabled: bool)`
- When true: sends identical HID reports to all connected devices simultaneously
- When false: sends only to active connection
- Useful for controlling multiple screens with one input

#### `HIDModule.sendKeyboardReport(report: HIDKeyboardReport)`
- Formats 8-byte HID keyboard report (modifier byte + 6 keycodes)
- Sends via GATT Notify on active connection (or all connections in broadcast mode)

#### `HIDModule.sendMouseReport(report: HIDMouseReport)`
- Formats HID mouse report: buttons (1 byte), dx (2), dy (2), wheel (1)
- Sends via GATT Notify on active connection (or all in broadcast mode)

#### `HIDModule.setRandomAddress(deviceId, address: string)`
- Configures BLE random address used when advertising specifically to this device
- Ensures each paired device sees a distinct BLE peripheral identity

#### `HIDModule.onCentralConnected(centralId, address)`
- Fired when a remote device connects to the HID GATT service
- Matches incoming address to known Device record
- Updates device state to `Connected`

#### `HIDModule.onCentralDisconnected(centralId)`
- Fired on connection drop
- Notifies DeviceManager to handle reconnect / state update

---

## 3. A2DP Sink Module

Makes the PC appear as Bluetooth stereo headphones to paired devices.
Paired devices stream audio to the PC; the PC decodes and plays it through speakers.

### Platform APIs
- **Windows:** Win32 `AF_BTH` Winsock (`BTHPROTO_L2CAP`), `BluetoothSetServiceState`, WASAPI
- **macOS:** `IOBluetoothL2CAPChannel`, `IOBluetoothSDPServiceRecord`, CoreAudio

### Profiles
- A2DP Sink (0x110B)
- AVRCP Target (0x110E)

### Functions

#### `A2DPModule.start()`
- Registers A2DP Sink + AVRCP SDP service records
- Opens L2CAP server socket on PSM 0x0019 (AVDTP signaling)
- Begins listening for incoming AVDTP connections from paired devices

#### `A2DPModule.stop()`
- Sends AVDTP CLOSE to all active streams
- Closes all L2CAP connections
- Unregisters SDP records

#### `A2DPModule.registerSDP()`
- Registers SDP record with attributes:
  - ServiceClassIDList: AudioSink (0x110B)
  - ProtocolDescriptorList: L2CAP (PSM 0x0019) + AVDTP (version 1.3)
  - BluetoothProfileDescriptorList: AdvancedAudioDistribution 1.3
  - SupportedFeatures: 0x0003 (Headphone + Speaker)

#### `A2DPModule.onAVDTPConnect(connectionHandle, deviceBdAddr)`
- Fired when a device initiates AVDTP signaling connection
- Matches BD_ADDR to known Device record
- Proceeds to codec negotiation

#### `A2DPModule.negotiateCodec(capabilities: AVDTPCapabilities) → CodecConfig`
- Evaluates offered codecs from source device
- Selection priority: AAC (if available) > SBC
- Returns agreed CodecConfig:
  - SBC: sampling frequency, channel mode, block length, subbands, allocation method, bitpool range
  - AAC (future): object type, sampling frequency, channels, bitrate

#### `A2DPModule.onAVDTPStart(streamHandle)`
- Device has started media stream
- Opens second L2CAP channel for media (PSM 0x0019 + 1)
- Starts SBC/AAC decode pipeline
- Routes decoded PCM to AudioRouter

#### `A2DPModule.onAVDTPSuspend(streamHandle)`
- Device has paused stream
- Pauses decode pipeline
- L2CAP connection remains open for instant resume

#### `A2DPModule.suspendStream(deviceId)`
- Sends AVDTP SUSPEND command to device
- Called by QuickSwitchEngine when switching away from a device
- Latency target: < 100ms

#### `A2DPModule.resumeStream(deviceId)`
- Sends AVDTP START command to device
- Called by QuickSwitchEngine when switching to a device
- Latency target: < 200ms

#### `A2DPModule.onAVRCPCommand(command: AVRCPCommand)`
- Handles media control from connected device
- Supported: Play, Pause, Stop, Next, Previous, VolumeUp, VolumeDown, Mute
- Forwards to host OS media controls

#### `A2DPModule.decodeSBC(packet: AVDTPMediaPacket) → PCMBuffer`
- Strips 12-byte RTP header from media packet
- Extracts SBC frames
- Passes to libsbc decoder
- Returns interleaved stereo PCM at negotiated sample rate

#### `A2DPModule.getStreamStats(deviceId) → StreamStats`
- Returns: codec, bitrate, sample rate, packet loss %, buffer level
- Used by Settings UI diagnostics panel

---

## 4. Mic Share Module

Captures PC microphone audio and streams it to paired devices in real time.
PC acts as the microphone input for each connected device simultaneously.

### Full Duplex Operation
Mic Share operates concurrently with A2DP Sink:
- A2DP: device audio → PC speakers (inbound)
- Mic Share: PC mic → device mic input (outbound)
Both run at the same time per device with no interference.

### Transport by Platform

| Platform | Capture API  | Transport       | Codec        | Device receives as           |
|----------|-------------|-----------------|--------------|------------------------------|
| Windows  | WASAPI      | RTP/UDP (LAN)   | OPUS or G.711 | Network mic via VB-Audio     |
| macOS    | CoreAudio   | IOBluetooth SCO | CVSD/mSBC    | BT HFP mic (preferred)       |
| macOS    | CoreAudio   | RTP/UDP (LAN)   | OPUS or G.711 | Network mic (fallback)       |

### Why RTP on Windows
SCO links (required for Bluetooth HFP mic) are not accessible in Windows user-mode.
RTP/UDP on LAN delivers comparable latency (~10–30ms) with better audio quality than SCO.

### Functions

#### `MicModule.start()`
- Opens PC microphone capture stream (WASAPI capture client / CoreAudio input)
- Initializes RTP packetizer with configured codec (OPUS default)
- Binds UDP socket on configured port (default: 5004)
- On macOS: attempts SCO path first; falls back to RTP if unavailable

#### `MicModule.stop()`
- Closes mic capture stream
- Closes UDP socket / SCO channel
- Notifies all connected devices mic is unavailable

#### `MicModule.setMicDevice(audioDeviceId)`
- Selects PC audio input device to use as mic source
- Default: system default input device
- Hot-switchable without restarting stream

#### `MicModule.setCodec(codec: enum [G711_ULAW, OPUS])`
- Sets encoding codec for RTP stream
- OPUS: 32kbps, 20ms frames — recommended for quality
- G.711: 64kbps, 10ms frames — maximum compatibility

#### `MicModule.enableDevice(deviceId, endpoint: UDPEndpoint)`
- Adds a device to the mic broadcast list
- PC mic stream is sent to all enabled devices simultaneously
- Called when device connects and has mic role enabled

#### `MicModule.disableDevice(deviceId)`
- Removes device from mic broadcast list
- Called on device disconnect or role change

#### `MicModule.setActiveDevice(deviceId)`
- When `micFollowActiveDevice` setting is true:
  sends mic stream only to the currently active (HID+audio) device
- Called by QuickSwitchEngine on every switch

#### `MicModule.broadcastEnabled() → bool`
- Returns true if mic stream is being sent to all connected devices
- Returns false if following active device only

#### `MicModule.setGain(level: float 0.0–2.0)`
- Software gain applied before encoding
- 1.0 = unity gain; > 1.0 boosts mic level

#### `MicModule.getMicLevel() → float`
- Returns current RMS mic level (for UI level meter)

#### `MicModule.getLatency() → milliseconds`
- Returns estimated end-to-end latency
- Includes: capture buffer + encode time + network RTT estimate

### macOS SCO Path

#### `MicModule.startSCO(deviceId)`
- Opens HFP connection via IOBluetooth
- Negotiates SCO audio channel (CVSD or mSBC codec)
- Routes SCO audio input → CoreAudio virtual input device
- macOS only; preferred over RTP when available

#### `MicModule.stopSCO(deviceId)`
- Sends HFP disconnect
- Closes SCO channel

---

## 5. Full Duplex Audio Manager

Coordinates simultaneous A2DP inbound (device → PC speakers) and
Mic Share outbound (PC mic → device) for each connected device.
Ensures both directions operate without interference.

### Functions

#### `FullDuplexManager.enableForDevice(deviceId)`
- Starts A2DP sink stream for device (via A2DPModule)
- Starts mic share stream to device (via MicModule)
- Confirms both directions are active

#### `FullDuplexManager.disableForDevice(deviceId)`
- Suspends A2DP stream (via A2DPModule.suspendStream)
- Disables mic stream to device (via MicModule.disableDevice)

#### `FullDuplexManager.getStatus(deviceId) → FullDuplexStatus`
```
FullDuplexStatus {
    audioInActive:  bool       // A2DP receiving from device
    micOutActive:   bool       // mic streaming to device
    audioCodec:     string     // e.g. "SBC 44.1kHz stereo"
    micCodec:       string     // e.g. "OPUS 32kbps"
    audioLatency:   int (ms)
    micLatency:     int (ms)
}
```

#### `FullDuplexManager.getStatusAll() → Map<DeviceID, FullDuplexStatus>`
- Returns full duplex status for all connected devices
- Used by Settings diagnostics panel and tray tooltip

---

## 6. Quick Switch Engine

Orchestrates atomic device switching: HID input target, audio source, and mic target
all change simultaneously in a single coordinated sequence.

### Functions

#### `QuickSwitchEngine.switchTo(deviceId)`
- Validates target device is `Connected`
- If already active → no-op
- Executes switch sequence:
  ```
  1. A2DPModule.suspendStream(currentDeviceId)      async  target < 100ms
  2. HIDModule.setActiveConnection(newHandle)        sync   target < 1ms
  3. MicModule.setActiveDevice(newDeviceId)          sync   target < 1ms
  4. A2DPModule.resumeStream(newDeviceId)            async  target < 200ms
  5. TrayUI.setActiveIndicator(newDeviceId)          sync   target < 16ms
  6. TrayUI.showQuickSwitchOverlay(newDevice.name)   sync   target < 16ms
  ```
- Emits `onSwitchComplete` event
- Total end-to-end latency target: < 500ms

#### `QuickSwitchEngine.switchToNext()`
- Cycles to next device in configured switch order
- Wraps from last to first

#### `QuickSwitchEngine.switchToPrevious()`
- Cycles to previous device in switch order
- Wraps from first to last

#### `QuickSwitchEngine.setSwitchOrder(deviceIds: List<DeviceID>)`
- Sets ordered cycle sequence for Next/Previous
- Default: order devices were paired

#### `QuickSwitchEngine.onSwitchComplete(callback: (from: Device, to: Device, duration: ms) → void)`
- Event subscription
- Reports previous device, new active device, and actual switch duration

#### `QuickSwitchEngine.onSwitchFailed(callback: (deviceId, reason: string) → void)`
- Fired if target device fails to resume A2DP within timeout (2s)
- Caller may retry or fall back to next device

---

## 7. Screen Edge Detector

Monitors global cursor position. Triggers QuickSwitchEngine when cursor enters a
configured screen edge zone.

### Functions

#### `EdgeDetector.start()`
- Installs global cursor position monitor
- Windows: `SetWindowsHookEx(WH_MOUSE_LL, ...)` on dedicated thread
- macOS: `CGEvent` tap for `mouseMoved` events

#### `EdgeDetector.stop()`
- Removes hook / event tap

#### `EdgeDetector.setEdgeMapping(edge: enum [Left, Right, Top, Bottom], deviceId: DeviceID | null)`
- Maps a screen edge to a target device
- `null` = edge disabled (no trigger)

#### `EdgeDetector.getEdgeMappings() → Map<Edge, DeviceID>`
- Returns current edge → device assignments

#### `EdgeDetector.setDeadZone(pixels: int)`
- Distance from screen edge that activates detection
- Default: 2px | Range: 1–20px

#### `EdgeDetector.setDwellTime(milliseconds: int)`
- Duration cursor must remain in edge zone before triggering
- Default: 0ms (instant) | Range: 0–500ms
- Increase to prevent accidental triggers

#### `EdgeDetector.setMultiMonitorMode(mode: enum [PrimaryOnly, AllMonitors, PerMonitor])`
- PrimaryOnly: edge detection on primary monitor only
- AllMonitors: all monitors share the same edge → device mapping
- PerMonitor: each monitor has independent edge → device mapping

#### `EdgeDetector.setMonitorEdgeMapping(monitorId, edge, deviceId)`
- Used in PerMonitor mode to assign per-monitor edge mappings

#### `EdgeDetector.onEdgeTriggered(callback: (edge: Edge, deviceId: DeviceID) → void)`
- Event fired when trigger conditions are met
- QuickSwitchEngine subscribes to this

#### `EdgeDetector.isEnabled() → bool`
- Returns whether edge detection is currently active

---

## 8. Hotkey Manager

Global hotkey registration for device switching and feature toggling.

### Supported Actions
```
SWITCH_DEVICE_1 … SWITCH_DEVICE_N   — switch to device by index
SWITCH_NEXT                          — cycle to next device
SWITCH_PREVIOUS                      — cycle to previous device
TOGGLE_BROADCAST                     — toggle HID broadcast mode
TOGGLE_MIC                           — mute / unmute mic share globally
TOGGLE_MIC_DEVICE (deviceId)         — mute / unmute mic for specific device
SHOW_SETTINGS                        — open settings window
SHOW_OVERLAY                         — manually show device switcher overlay
```

### Functions

#### `HotkeyManager.register(action: Action, keyCombo: KeyCombo) → bool`
- Registers a system-wide hotkey
- Returns false if key combo conflicts with OS or other application
- Windows: `RegisterHotKey` Win32 API
- macOS: Carbon `RegisterEventHotKey` or `CGEvent` tap

#### `HotkeyManager.unregister(action: Action)`
- Removes hotkey for specified action

#### `HotkeyManager.unregisterAll()`
- Removes all registered hotkeys
- Called on app quit

#### `HotkeyManager.getRegistered() → Map<Action, KeyCombo>`
- Returns all currently registered hotkey bindings

#### `HotkeyManager.isAvailable(keyCombo: KeyCombo) → bool`
- Tests whether a key combo can be registered without conflict

#### `HotkeyManager.onHotkeyPressed(callback: (action: Action) → void)`
- Event subscription for hotkey activation

---

## 9. Audio Router

Manages PCM audio routing from decoded A2DP streams to PC audio output hardware.
Supports per-device volume, mix modes, and hot output device switching.

### Functions

#### `AudioRouter.init()`
- Enumerates audio output devices
- Opens WASAPI render client (Windows) / CoreAudio output unit (macOS)
- Initializes mix buffer at system sample rate (typically 48kHz stereo)

#### `AudioRouter.setOutputDevice(audioDeviceId)`
- Routes all decoded audio to specified output device
- Hot-switchable: no stream interruption required

#### `AudioRouter.enqueueBuffer(deviceId: DeviceID, buffer: PCMBuffer)`
- Called by A2DPModule with decoded PCM
- In SingleSource mode: only enqueues if deviceId == activeDevice, discards otherwise
- In Mix mode: resamples to common rate if needed, accumulates into mix buffer

#### `AudioRouter.setVolume(deviceId: DeviceID, level: float 0.0–1.0)`
- Per-device software volume applied during mix
- 0.0 = silent, 1.0 = unity gain

#### `AudioRouter.setMasterVolume(level: float 0.0–1.0)`
- Master volume applied to final output mix

#### `AudioRouter.getMixMode() → enum [SingleSource, Mix]`
- SingleSource: only active device audio plays
- Mix: all connected device audio streams are mixed together

#### `AudioRouter.setMixMode(mode: enum [SingleSource, Mix])`
- Switches mix mode; takes effect immediately

#### `AudioRouter.getOutputDevices() → List<AudioDevice>`
- Returns available system audio output devices with name and ID

#### `AudioRouter.getOutputLevel() → float`
- Returns current RMS output level (for UI level meter)

#### `AudioRouter.flush()`
- Clears mix buffer
- Called during device switch to prevent audio artifact bleed

---

## 10. Virtual Mic Driver Bridge

Windows only. Bridges the RTP mic stream received from a paired device into a
Windows virtual audio input device, making the PC mic appear as a standard
microphone to any application (Teams, Zoom, OBS, etc.).

### Supported Drivers
- VB-Audio Virtual Cable (free, recommended)
- VB-Audio Voicemeeter (free)
- Virtual Audio Cable / VAC (commercial)
- Any WDM-compatible virtual audio input device

### Functions

#### `VirtualMicBridge.detectInstalledDrivers() → List<VirtualAudioDriver>`
- Scans Windows audio device list for known virtual driver signatures
- Returns list with: id, name, driverType, isInput, isOutput

#### `VirtualMicBridge.getRecommendedDriver() → VirtualAudioDriver | null`
- Returns best available driver
- Priority: VB-Audio Cable > Voicemeeter > VAC > null

#### `VirtualMicBridge.route(rtpStream: RTPStream, driverId: VirtualAudioDriverID)`
- Decodes incoming RTP audio from paired device
- Writes decoded PCM into the virtual audio input device
- The virtual device then appears as a microphone to all Windows apps

#### `VirtualMicBridge.unroute()`
- Stops writing to virtual device

#### `VirtualMicBridge.onDriverNotFound(callback: () → void)`
- Fired during init if no compatible virtual driver is detected
- UI should prompt to install VB-Audio Cable with direct download link

#### `VirtualMicBridge.openDriverDownloadPage()`
- Opens https://vb-audio.com/Cable/ in default browser

---

## 11. Connection Priority Manager

Manages which devices hold active connection slots when more devices are paired
than the Bluetooth radio supports simultaneously (~7 per adapter).

### Functions

#### `ConnectionPriorityManager.init(maxSlots: int)`
- Sets maximum simultaneous connections per adapter
- Default: 7

#### `ConnectionPriorityManager.setPriority(deviceId, priority: int)`
- Lower integer = higher priority (1 = highest)
- High priority devices are connected first and evicted last

#### `ConnectionPriorityManager.getActiveSlots() → List<ConnectionSlot>`
- Returns currently occupied connection slots

#### `ConnectionPriorityManager.onSlotAvailable(callback: () → void)`
- Fired when a slot frees up (disconnect / eviction)
- Triggers connection attempt for highest-priority waiting device

#### `ConnectionPriorityManager.evaluateSlots()`
- Re-evaluates slot occupancy against priority list
- Evicts lowest-priority connected device if a higher-priority device is waiting
- Called when a new device is paired or priority is changed

#### `ConnectionPriorityManager.setEvictionPolicy(policy: enum [LeastRecentlyUsed, LowestPriority, Manual])`
- LeastRecentlyUsed: evict device that has been standby longest
- LowestPriority: evict device with highest priority integer
- Manual: never auto-evict; user must manually disconnect

---

## 12. Tray / Menu Bar UI

System tray (Windows) or menu bar (macOS) for status display and quick actions.

### Functions

#### `TrayUI.init()`
- Creates tray icon (Windows: `NotifyIcon` / WinUI3) or menu bar item (macOS: `NSStatusItem`)
- Loads icon set: allConnected / partialConnected / noConnection / switching

#### `TrayUI.setActiveIndicator(deviceId)`
- Updates tray icon to reflect active device
- Marks active device with ◉ in menu

#### `TrayUI.setDeviceState(deviceId, state: DeviceState)`
- Updates per-device status indicator in menu:
  - ◉ Active (HID + Audio + Mic)
  - ● Connected standby
  - ◌ Connecting…
  - ✕ Lost / reconnecting

#### `TrayUI.buildMenu()`
- Rebuilds tray menu dynamically from current device list
```
● BT-KVM                          [icon reflects connection status]
├── iPad Pro      ◉  HID·A·M      ← active, all features
├── iPhone 15     ●  HID·A·M      ← connected standby
├── MacBook Air   ◌  HID          ← connecting
├── ───────────────────────────
├── Broadcast Mode      [● ON / ○ OFF]
├── Mic Share           [● ON / ○ OFF]
├── Mix Audio           [● ON / ○ OFF]
├── ───────────────────────────
├── Settings…
└── Quit
```

#### `TrayUI.showQuickSwitchOverlay(device: Device)`
- Displays a transient on-screen overlay when switching
- Shows: device icon + name + active features
- Auto-dismisses after 1.5s
- Configurable: disable in Settings > General

#### `TrayUI.showDiagnosticsTooltip(deviceId)`
- On hover over device in menu: shows codec, latency, signal quality
- Sourced from A2DPModule.getStreamStats + MicModule.getLatency

#### `TrayUI.openSettings()`
- Opens Settings window to last-used panel

#### `TrayUI.openSettingsPanel(panel: enum [Devices, Switch, Audio, Mic, Hotkeys, General])`
- Opens Settings to a specific panel

---

## 13. Settings Manager

All user preferences. Single source of truth for app configuration.

### Settings Schema

```
Settings {
    version: int                              // schema version for migration

    // Devices
    pairedDevices:           List<Device>
    switchOrder:             List<DeviceID>
    connectionPriorityOrder: List<DeviceID>
    evictionPolicy:          enum [LRU, LowestPriority, Manual]

    // Switch behavior
    edgeEnabled:             bool
    hotkeyEnabled:           bool
    autoFollowAudio:         bool
    edgeMappings:            Map<Edge, DeviceID>
    edgeDeadZone:            int              // pixels, default 2
    edgeDwellTime:           int              // ms, default 0
    multiMonitorMode:        enum [PrimaryOnly, AllMonitors, PerMonitor]
    perMonitorEdgeMappings:  Map<MonitorID, Map<Edge, DeviceID>>

    // HID
    broadcastMode:           bool
    hotkeys:                 Map<Action, KeyCombo>

    // Audio output
    audioOutputDevice:       AudioDeviceID
    perDeviceVolume:         Map<DeviceID, float>
    masterVolume:            float
    mixMode:                 enum [SingleSource, Mix]

    // Mic
    micEnabled:              bool
    micInputDevice:          AudioDeviceID
    micCodec:                enum [G711_ULAW, OPUS]
    micRTPPort:              int              // default 5004
    micGain:                 float            // default 1.0
    micFollowActiveDevice:   bool             // true = mic only to active device
    virtualMicDriverId:      VirtualAudioDriverID | null   // Windows only
    scoPreferred:            bool             // macOS: prefer SCO over RTP

    // Per-device mic
    perDeviceMicEnabled:     Map<DeviceID, bool>

    // UI
    showSwitchOverlay:       bool
    startOnLogin:            bool
    theme:                   enum [System, Light, Dark]
    language:                string           // BCP-47 locale code
}
```

### Functions

#### `SettingsManager.load() → Settings`
- Reads config JSON from platform config path
- Applies defaults for any missing keys
- Runs schema migration if version mismatch

#### `SettingsManager.save(settings: Settings)`
- Writes atomically: write to `.tmp` then rename
- Prevents corruption on crash

#### `SettingsManager.get<T>(key: string) → T`
- Type-safe getter for individual setting

#### `SettingsManager.set<T>(key: string, value: T)`
- Updates single setting and auto-saves

#### `SettingsManager.reset()`
- Restores all settings to defaults
- Does not affect paired device list

#### `SettingsManager.openSettingsWindow(panel)`
- Opens settings UI to specified panel
- Panels: Devices / Switch / Audio / Mic / Hotkeys / General / Diagnostics

---

## 14. Notification Service

System-level user notifications for device events.

### Functions

#### `NotificationService.deviceConnected(device: Device)`
- "[Device Name] connected"

#### `NotificationService.deviceDisconnected(device: Device)`
- "[Device Name] disconnected"

#### `NotificationService.deviceSwitched(from: Device, to: Device)`
- "Switched to [Device Name]"
- Suppressed if switch overlay is enabled (overlay is sufficient)

#### `NotificationService.deviceReconnecting(device: Device)`
- "Reconnecting to [Device Name]…"

#### `NotificationService.deviceReconnected(device: Device)`
- "[Device Name] reconnected"

#### `NotificationService.micDriverMissing()`
- "Mic Share requires VB-Audio Cable — click to install"
- Actionable: clicking opens VirtualMicBridge.openDriverDownloadPage()
- Windows only

#### `NotificationService.fullDuplexActive(device: Device)`
- "[Device Name] — audio + mic active"
- Optional; can be disabled in Settings > General

#### `NotificationService.setQuiet(enabled: bool)`
- When true: suppresses all non-critical notifications
- Critical (always shown): disconnect, driver missing, connection failure

---

## 15. Multi-Adapter Manager

Optional. Manages multiple Bluetooth hardware adapters to exceed the 7-device
piconet limit or to assign separate BD_ADDRs per role/device.

### Functions

#### `AdapterManager.enumerateAdapters() → List<BTAdapter>`
- Lists all available BT adapters (built-in + USB dongles)
- Per adapter: id, name, bdAddr, firmwareVersion, capabilities (BLE / Classic / both)

#### `AdapterManager.assignAdapterToRole(adapterId, role: enum [HID, Audio, Mic, Any])`
- Assigns adapter to serve a specific role
- Example: USB dongle for Classic BT A2DP, built-in for BLE HID

#### `AdapterManager.assignAdapterToDevice(adapterId, deviceId)`
- All connections to this device route through the specified adapter
- Enables fully separate BD_ADDR per device (each adapter has its own)

#### `AdapterManager.getAdapterForDevice(deviceId) → BTAdapter`
- Returns adapter assigned to device
- Falls back to default adapter if none assigned

#### `AdapterManager.getDefaultAdapter() → BTAdapter`
- Returns highest-capability adapter as default
- Priority: dual-mode (BLE + Classic) > Classic only > BLE only

#### `AdapterManager.getTotalConnectionCapacity() → int`
- Returns sum of max connections across all adapters
- Example: 2 adapters × 7 = 14 simultaneous connections

---

## 16. Persistence Layer

Config file management with atomic writes and schema versioning.

### Functions

#### `Persistence.getConfigPath() → string`
- Windows: `%APPDATA%\BtKvm\config.json`
- macOS: `~/Library/Application Support/BtKvm/config.json`

#### `Persistence.readConfig() → Settings`
- Reads and deserializes config JSON
- Validates against current schema
- Runs migration chain if version is outdated (e.g. v1 → v2 → v3)

#### `Persistence.writeConfig(settings: Settings)`
- Serializes to JSON
- Writes to `config.tmp` in same directory
- Renames to `config.json` (atomic on both Windows and macOS)

#### `Persistence.migrate(config: JSON, fromVersion: int) → Settings`
- Applies incremental schema migrations
- Each version adds/removes/renames fields with safe defaults

#### `Persistence.exportConfig(path: string)`
- Copies current config to specified path
- Useful for backup or cross-machine migration

#### `Persistence.importConfig(path: string) → bool`
- Reads config from path
- Validates schema before applying
- Returns false if invalid; does not apply partial configs

#### `Persistence.getSchemaVersion() → int`
- Returns current expected schema version
- Bumped on every breaking settings change

---

## Summary Table

| Module                    | Windows API                          | macOS API                        | Priority |
|---------------------------|--------------------------------------|----------------------------------|----------|
| Device Manager            | WinRT BT + Win32 BluetoothAPIs       | CoreBluetooth + IOBluetooth      | P0       |
| BLE HID Module            | WinRT GattServiceProvider            | CBPeripheralManager              | P0       |
| A2DP Sink Module          | Win32 AF_BTH + WASAPI                | IOBluetooth + CoreAudio          | P0       |
| Quick Switch Engine       | (logic only)                         | (logic only)                     | P0       |
| Screen Edge Detector      | WH_MOUSE_LL hook                     | CGEvent tap                      | P0       |
| Tray / Menu Bar UI        | WinUI3 NotifyIcon                    | NSStatusItem                     | P0       |
| Settings Manager          | JSON                                 | JSON                             | P0       |
| Persistence Layer         | %APPDATA% JSON                       | ~/Library JSON                   | P0       |
| Mic Share Module (RTP)    | WASAPI capture + UDP                 | CoreAudio + UDP                  | P1       |
| Mic Share Module (SCO)    | ❌ Not available                     | IOBluetooth SCO                  | P1       |
| Full Duplex Audio Manager | (coordinates A2DP + Mic)             | (coordinates A2DP + Mic)         | P1       |
| Audio Router              | WASAPI render                        | CoreAudio output unit            | P1       |
| Hotkey Manager            | RegisterHotKey Win32                 | Carbon RegisterEventHotKey       | P1       |
| Notification Service      | WinRT Toast / Win32 Shell            | NSUserNotification               | P1       |
| Virtual Mic Driver Bridge | VB-Audio / VAC (Windows only)        | BlackHole (macOS only)           | P1       |
| Connection Priority Mgr   | (logic only)                         | (logic only)                     | P1       |
| Multi-Adapter Manager     | Win32 BluetoothAPIs                  | IOBluetooth                      | P2       |
