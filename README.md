# BT-KMA

Turn a PC into a multi-device **Bluetooth peripheral** — BLE keyboard/mouse (HID), A2DP audio
sink, and mic share — with an atomic quick-switch engine to redirect input and audio between
paired devices via screen edges, hotkeys, or a tray/menu-bar click.

> **Status: Windows feature-complete, not yet hardware-verified.** All 16 spec modules are
> implemented in the platform-agnostic core (90 unit tests) and wired into a Windows tray app.
> The **HID + switching** tier (keyboard/mouse, quick-switch, hotkeys, screen edges) is the
> mature part; the **audio** tier (A2DP sink, mic share) is fully wired but unrun on hardware
> and the SBC decoder needs a native `sbc.dll`. See [windows/README.md](windows/README.md) for
> maturity tiers + the manual test plan, and [`FUNCTION-SPEC.md`](FUNCTION-SPEC.md) for the design.

## Layout

| Path | What |
|------|------|
| [`core/BtKma.Core`](core/BtKma.Core) | Platform-agnostic logic (.NET 8). Shared across platforms. |
| [`core/BtKma.Core.Tests`](core/BtKma.Core.Tests) | xUnit tests (run on any OS). |
| [`windows/BtKma.Windows`](windows) | Windows tray app + WinRT/Win32 adapters. See [windows/README.md](windows/README.md). |
| [`CLAUDE.md`](CLAUDE.md) | Project brief. |
| [`FUNCTION-SPEC.md`](FUNCTION-SPEC.md) | Full 16-module function specification. |

## Build & test

```bash
dotnet build -c Release       # builds core + Windows project (Windows target compiles on any OS)
dotnet test                   # runs the core unit tests
```

Running the Windows app requires Windows 10 1703+ with a Bluetooth LE radio — see the
[Windows manual test plan](windows/README.md).

## What's implemented

All 16 spec modules — core logic is platform-agnostic and unit-tested; Windows provides the
OS adapters.

- **HID** — BLE GATT peripheral, keyboard (8-byte) + mouse (relative) reports, VK→HID mapping,
  input translation (modifiers, 6-key rollover, wheel)
- **Switching** — atomic quick-switch engine, screen-edge detector (dwell/debounce/multi-monitor),
  global hotkeys, connection-priority planner, multi-adapter inventory
- **Audio** — A2DP sink (AVDTP signaling + L2CAP transport + SBC decode), audio router
  (per-device/master volume, single-source/mix), mic share (WASAPI capture → RTP, Opus + G.711),
  full-duplex coordinator, virtual-mic bridge
- **Platform/UI** — device registry + connection tracking, versioned atomic JSON settings,
  notification service, system-tray UI
- **Windows adapters** — `WH_KEYBOARD_LL`/`WH_MOUSE_LL` capture, `GattServiceProvider` HID
  peripheral, WASAPI (NAudio) audio I/O, `AF_BTH` L2CAP, `RegisterHotKey`, WinRT radios

Maturity + caveats (esp. audio): see [windows/README.md](windows/README.md).

## License

TBD.
