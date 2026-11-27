# NetPulse

**NetPulse** is a native Windows 11 real-time internet speed meter built with **.NET 8**, **WPF**, and **SQLite**. It displays live download and upload throughput directly adjacent to your Windows 11 taskbar (or as a floating mini-widget / system tray popup) with low CPU overhead, multi-adapter support, and persistent bandwidth history.

---

## Architecture: Taskbar-Adjacent Widget vs. Legacy DeskBand

On Windows 10 and earlier, network meters commonly used **DeskBands** (`IDeskBand` COM shell extensions) hosted directly inside `explorer.exe`. **Windows 11 removed support for legacy DeskBands** in its redesigned XAML taskbar.

NetPulse solves this cleanly without injecting into `explorer.exe` or using fragile shell hacks:

- **Borderless Tool-Window Overlay:** Uses `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` (and `WS_EX_TOPMOST` when Always-on-Top is enabled) so the meter never steals focus, never appears in `Alt+Tab`, and never clutters the taskbar with its own button.
- **Native Taskbar & Tray Discovery:** Queries `Shell_TrayWnd` / `TrayNotifyWnd` (and `Shell_SecondaryTrayWnd` for multi-monitor setups) alongside `SHAppBarMessage` (`ABM_GETSTATE`) to position itself cleanly beside the system tray, center, or far-left of the taskbar, with automatic clamping when taskbar auto-hide is enabled.
- **Windows 11 Visual Integration:** Applies `DWMWA_WINDOW_CORNER_PREFERENCE` (`DWMWCP_ROUNDSMALL`), supports `Segoe UI Variable`, and syncs with Windows Light/Dark system themes.

> **Limitation:** Because Windows 11 does not expose a public API for third-party apps to reserve layout space *inside* the taskbar's internal stack panel, NetPulse floats cleanly over/adjacent to the taskbar rather than shifting taskbar icons. You can fine-tune `TaskbarOffsetX` / `TaskbarOffsetY` or switch to **Floating Mini** or **Tray with Popup** mode at any time.

---

## Key Features

- **Real-Time Speed Monitoring (`NetPulse.Core`)**
  - High-precision `Stopwatch` delta sampling with counter-reset and sleep-jump protection.
  - Configurable refresh intervals: `500 ms`, `1000 ms`, `2000 ms`, or `5000 ms`.
  - **Binary** (`1024`-based) or **Decimal** (`1000`-based) unit formatting (`B/s`, `KB/s`, `MB/s`, `GB/s`).
- **Flexible Adapter Selection**
  - **Current Active:** Automatically picks the active physical adapter with a default gateway, falling back cleanly.
  - **Wi-Fi Only / Ethernet Only / VPN Only:** Filter by adapter kind (detects WireGuard, OpenVPN, Tailscale, ZeroTier, Cisco AnyConnect, Wintun, etc.).
  - **Specific Adapter:** Pin monitoring to a chosen NIC.
  - **Combined All:** Aggregates throughput across all active non-loopback adapters.
- **Display & Layout Modes**
  - **Widget Modes:** `TaskbarAdjacent`, `TrayWithPopup`, `FloatingMini`, `HiddenTrayOnly`.
  - **Meter Layouts:** `StackedWithUnits`, `CompactUnits`, `SingleLine`, `NumbersOnly`.
  - Customizable font family, font size (`9–22 pt`), opacity (`35%–100%`), and download/upload accent colors.
- **SQLite History & Usage Tracking**
  - Local `history.db` (WAL mode) with automatic tiered compaction (raw samples → 1-minute averages after 2h → 15-minute averages after 48h) and configurable retention (`7–365` days).
  - Tracks **Session**, **Today**, and **This Month** data usage per adapter or combined.
  - One-click **CSV export** for both speed history and daily usage.
- **Portable & Installed Modes**
  - Supports standard Windows installation (with optional `HKCU\...\Run` startup entry) as well as zero-registry **Portable Mode**.

---

## Project Structure

```text
NetPulse/
├── NetPulse.sln
├── src/
│   ├── NetPulse.Core/          # Cross-platform .NET 8 core library (models, monitor, SQLite, settings)
│   └── NetPulse.App/           # Windows 11 WPF + Win32 integration UI
├── tests/
│   └── NetPulse.Tests/         # xUnit unit tests for NetPulse.Core
├── README.md
├── USER_GUIDE.md
└── BUILD.md
```

---

## Quick Start

- **End Users:** See [USER_GUIDE.md](USER_GUIDE.md) for installation, portable mode setup, and customization instructions.
- **Developers:** See [BUILD.md](BUILD.md) for .NET 8 build, test, publish, and Inno Setup installer instructions.
