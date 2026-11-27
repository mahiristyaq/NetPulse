# NetPulse User Guide

Welcome to **NetPulse**, a lightweight real-time network speed meter and bandwidth tracker for Windows 11.

---

## 1. Installation

### Standard Installer
1. Download and run `NetPulse-Setup.exe`.
2. Follow the installation wizard.
3. Launch **NetPulse** from the Start Menu.
4. Configuration, logs, and history are stored in:
   ```text
   %LocalAppData%\NetPulse\
   ├── settings.json
   ├── history.db
   └── logs\netpulse.log
   ```

### Portable Mode
Portable mode stores all configuration and database files right next to `NetPulse.exe` without writing to `%LocalAppData%` or requiring installation:
1. Extract the NetPulse portable ZIP to a writable folder (e.g., `D:\Tools\NetPulse\`).
2. Ensure the portable marker file (`portable.flag`) is present in the same directory as `NetPulse.exe` (included in portable builds, or create an empty `portable.flag` file).
3. Run `NetPulse.exe`. Your `settings.json`, `history.db`, and `logs\` will be created in that folder.

> **Note:** Enabling **Start with Windows** adds a per-user entry under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` pointing to the current `NetPulse.exe` path (with `--minimized` if **Launch Minimized** is enabled).

---

## 2. Widget & Display Modes

Right-click the NetPulse meter or its system tray icon to switch modes or open **Settings**:

| Widget Mode | Description |
| :--- | :--- |
| **Taskbar Adjacent** *(Default)* | Anchors a compact, borderless meter next to the Windows 11 taskbar (Near Tray Left, Center, or Far Left). |
| **Tray with Popup** | Keeps only the system tray icon visible; click the tray icon to open the detailed speed & chart popup. |
| **Floating Mini** | Displays a draggable mini speed widget anywhere on your desktop, remembering its last position. |
| **Hidden (Tray Only)** | Monitors bandwidth silently in the background with only a tray icon. |

### Taskbar Positioning Tips
- **Anchor:** Choose `NearTrayLeft`, `Center`, or `FarLeft` depending on your Windows 11 taskbar alignment.
- **Offsets (`TaskbarOffsetX` / `TaskbarOffsetY`):** Nudge the widget horizontally or vertically in pixels if it overlaps with tray icons or widgets.
- **Multi-Monitor:** Select a specific monitor via **Target Screen** or leave it on the primary display.
- **Auto-Hide Taskbar:** NetPulse automatically detects `ABS_AUTOHIDE` and clamps the widget to the screen edge when the taskbar collapses.

### Meter Layouts
- **Stacked with Units:** Two-line display (`↓ 2.84 MB/s` / `↑ 124 KB/s`).
- **Compact Units:** Short unit badges (`B`, `K`, `M`, `G`) for narrow spaces.
- **Single Line:** Horizontal layout (`↓ 2.84 MB/s | ↑ 124 KB/s`).
- **Numbers Only:** Minimal numeric readout.

---

## 3. Network & Adapter Settings

- **Adapter Mode:**
  - `CurrentActive`: Automatically tracks your primary active interface.
  - `WifiOnly` / `EthernetOnly` / `VpnOnly`: Monitors only adapters of that type.
  - `SpecificAdapter`: Lock onto a single network interface by name.
  - `CombinedAll`: Sums download and upload traffic across all active interfaces.
- **Refresh Interval:** `500 ms` (fast), `1000 ms` (balanced, default), `2000 ms`, or `5000 ms` (ultra-low overhead).
- **Unit System:**
  - **Binary (1024):** Matches Windows Explorer file sizes (`1 KB/s = 1024 B/s`).
  - **Decimal (1000):** Matches ISP and networking hardware specs (`1 KB/s = 1000 B/s`).

---

## 4. History, Usage & CSV Export

- **Live & Historical Charts:** View throughput over the **Last Hour**, **Last 24 Hours**, **Last 7 Days**, or **Last 30 Days**, complete with Peak and Average speeds.
- **Data Usage Summary:** Track **Session**, **Today**, and **This Month** totals.
- **Reset & Cleanup:**
  - Reset today's usage counter without deleting historical speed graphs.
  - Clear all history (`history.db`) from Privacy & Data settings.
- **Export to CSV:** Export speed history (`Timestamp,DownloadBytesPerSec,UploadBytesPerSec`) or daily usage (`Date,AdapterScope,DownloadedBytes,UploadedBytes`) for external analysis.

---

## 5. Troubleshooting

- **Meter shows `0 B/s` or `No Active Adapter`:** Check your **Adapter Mode** in Settings. If set to `SpecificAdapter` or `VpnOnly` while disconnected, switch back to `CurrentActive`.
- **Diagnostic Logs:** Enable **Diagnostic Logging** in Settings and inspect `logs\netpulse.log` (automatically rotated at 5 MB, keeping up to 3 archives).
