# BT-KMA

Turn a PC into a multi-device **Bluetooth peripheral** — BLE keyboard/mouse (HID), A2DP audio
sink, and mic share — with an atomic quick-switch engine to redirect input and audio between
paired devices via screen edges, hotkeys, or a tray/menu-bar click.

> **Status: early.** The platform-agnostic core and the **HID vertical slice** (keyboard +
> mouse forwarding, quick-switch, settings) are implemented and unit-tested. A Windows tray app
> wires the core to real WinRT/Win32 APIs. Audio (A2DP) and mic share are specified but not yet
> built. See [`FUNCTION-SPEC.md`](FUNCTION-SPEC.md) for the full design.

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

## What's implemented (HID slice)

- BLE GATT HID peripheral abstraction with keyboard (8-byte) + mouse (relative) reports
- Win32 virtual-key → USB HID usage mapping
- Input translation (modifier tracking, 6-key rollover, relative mouse + wheel)
- Device registry, connection tracking, and an atomic quick-switch engine
- Versioned, atomically-written JSON settings/persistence
- Windows: `WH_KEYBOARD_LL`/`WH_MOUSE_LL` capture, `GattServiceProvider` HID peripheral, tray UI

## License

TBD.
