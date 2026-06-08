# BT-KMA — Windows Platform (HID slice)

The Windows tray app that turns this PC into a BLE keyboard+mouse for paired devices.
This is the **HID vertical slice** — keyboard + mouse forwarding and quick-switch only.
A2DP audio and mic share are not wired yet (the core doesn't implement them yet).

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
8. **Persistence** — Quit, relaunch; previously seen devices and the broadcast setting are
   restored from `%APPDATA%\BtKma\config.json`.

## Known limitations / caveats (honest status)

- **Not yet runtime-verified.** All code here is written to the documented WinRT/Win32 APIs and
  compiles clean, but it has **not been executed on hardware** (developed on Linux). Expect to
  iterate on step 5/6 against a real central.
- **Per-device BLE random address** (`SetRandomAddress`) is a no-op: WinRT `GattServiceProvider`
  advertises a single identity. Distinct per-device identities need the Multi-Adapter path (P2).
- **Windows as a HID-over-GATT peripheral** is only partially supported by the OS; some central
  OSes accept the advertised HID service, others ignore it. This is the main runtime risk to
  validate first.
- `Protocol Mode` / `HID Control Point` writes from the central are accepted but not acted on
  in this slice.

## What's tested automatically (on any OS)

`dotnet test` runs 59 unit tests covering the core: HID report formatting, the VK→HID usage
map, input translation, active-connection routing, broadcast, quick-switch sequencing,
device auto-registration, and settings persistence. The Windows adapters themselves are thin
glue over OS APIs and are exercised by the manual plan above.
