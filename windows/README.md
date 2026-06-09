# BT-KMA — Windows Platform

The Windows tray app that turns this PC into a multi-device Bluetooth peripheral: BLE
keyboard+mouse (HID), A2DP audio sink, and mic share, with quick-switch via tray click,
**hotkeys**, and **screen edges**.

**Maturity tiers (read this before testing):**
- 🟢 **HID + switching** — keyboard/mouse forwarding, quick-switch, hotkeys, edge detection.
  These are the parts you can exercise now; hotkey/edge switching is even testable with no
  paired device.
- 🟠 **Audio (A2DP / mic share)** — fully wired (NAudio WASAPI, managed Opus, AVDTP signaling,
  L2CAP transport) but **never run on hardware** and the SBC decoder needs a native `sbc.dll`.
  Expect to iterate. See "Audio caveats" below.

## Projects

| Project | What it is |
|---|---|
| `core/BtKma.Core` | Platform-agnostic logic (net8.0). Shared with future macOS build. |
| `windows/BtKma.Windows` | Tray app + Windows adapters (net8.0-windows). Output assembly: `BtKma.exe`. |

Windows-specific pieces:
- `Platform/Win32InputCapture.cs` — global `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks on a
  dedicated message-loop thread; translates virtual keys to HID usages via `Win32KeyMap`.
- `Platform/WinRtBleAdapter.cs` — BLE GATT HID peripheral via WinRT `GattServiceProvider`
  (HID service 0x1812, keyboard Report ID 1 / mouse Report ID 2).
- `Tray/TrayApplication.cs` — `NotifyIcon` UI, device list, quick-switch on click.

## Build

The project sets `EnableWindowsTargeting=true`, so it **compiles on any OS** (used for CI on
the Linux dev box). **Running requires Windows 10 1703+ (build 15063) with a Bluetooth LE radio.**

```powershell
# On Windows, from repo root:
dotnet build -c Release
# or run directly:
dotnet run --project windows/BtKma.Windows
```

Run as a normal user. To control elevated/admin windows on the target, run BtKma elevated too
(UIPI restricts low-level hooks from seeing input bound for higher-integrity windows).

## Manual test plan (must be done on real Windows hardware — cannot be automated on Linux)

Prereqs: a Windows PC with Bluetooth LE, and a test "central" device (iPad / Android / another PC).

1. **Launch** — run `BtKma.exe`. A tray icon appears. On a machine with no BT radio you'll get
   an error balloon ("BT-KMA failed to start") — expected.
2. **Pair** — on the *central* device, open Bluetooth settings and look for this PC / a HID
   accessory, and pair. (BT-KMA advertises the HID service while running.)
3. **Auto-register** — once the central subscribes to HID notifications, it appears in the tray
   menu (auto-registered as `Device <id>`, marked `●` connected).
4. **Activate** — click the device in the tray menu. It gets the `◉` marker and a "Switched"
   balloon; tray tooltip shows the active device name.
5. **Type** — with the central focused on a text field, type on the PC keyboard. Characters
   should appear on the central. Move the PC mouse → pointer moves on the central. Scroll wheel
   and left/right/middle clicks should work.
6. **Quick switch** — pair a second device, click between them in the menu; input should follow
   the active device within a fraction of a second, with no stuck modifier keys across switches.
7. **Broadcast** — enable "Broadcast Mode"; input should now go to all connected devices at once.
8. **Hotkeys** (no central needed to observe) — default bindings: `Ctrl+Alt+→` / `Ctrl+Alt+←`
   cycle the active device, `Ctrl+Alt+B` toggles broadcast. The tray active marker + balloon
   should change as you press them (with ≥2 devices present).
9. **Edge switching** (no central needed to observe) — enable "Edge Switching". The four screen
   edges auto-map to the first connected devices; slam the cursor into an edge → it switches to
   that device. Tune dead-zone/dwell in the config file.
10. **Mic Share** — enable "Mic Share"; the PC mic is captured (WASAPI) and streamed as RTP/Opus
    to each device's UDP endpoint. Receiving requires a network-mic receiver (e.g. VB-Audio) on
    the device side.
11. **Audio (A2DP)** — pair as a Bluetooth *audio* device; play audio from the source. ⚠️ See
    audio caveats — this path is unverified.
12. **Persistence** — Quit, relaunch; devices, broadcast, mic, mix, and edge settings restore
    from `%APPDATA%\BtKma\config.json`.

## Known limitations / caveats (honest status)

- **Not runtime-verified.** Everything compiles clean (0 warnings) and 90 core unit tests pass,
  but the app has **never been executed on Windows hardware** (developed on Linux). The HID and
  switching tiers should work; the audio tier is more likely to need iteration.
- **Per-device BLE random address** (`SetRandomAddress`) is a no-op: WinRT `GattServiceProvider`
  advertises a single identity. Distinct per-device identities need the Multi-Adapter path (P2).
- **Windows as a HID-over-GATT peripheral** is only partially supported by the OS; validate first.

### Audio caveats (the 🟠 tier)
- **SBC decode needs a native `sbc.dll`** (bluez libsbc) beside the exe. Without it, A2DP media
  packets are dropped (no audio) but the app still runs — `NativeSbcDecoder` degrades gracefully.
- **A2DP SDP record isn't published yet** (`Win32A2dpTransport.RegisterSdp` is a TODO), so most
  sources won't discover the PC as a speaker until that's wired (WSASetService /
  BluetoothSetServiceState). The L2CAP listen/accept/AVDTP signaling scaffolding is in place.
- **Opus mic** uses managed Concentus (no native dep); **G.711** is a pure-C# fallback codec.

## What's tested automatically (on any OS)

`dotnet test` runs **90 unit tests** covering the core: HID report formatting, VK→HID mapping,
input translation, active-connection routing, broadcast, quick-switch sequencing, device
auto-registration, settings (schema + get/set/reset), connection-priority planning, edge
detection (dwell/debounce/multi-monitor), hotkey mapping, audio gain/mix routing, RTP
packetization, AVDTP message coding, and G.711 encoding. The platform adapters are thin glue
over OS APIs and are exercised by the manual plan above.
