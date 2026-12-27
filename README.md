# ffsend-sendto (Windhawk Mod)

A native Windows Explorer **Windhawk Mod** (`ffsend-context-menu.wh.cpp`) that integrates [ffsend](https://github.com/timvisee/ffsend) directly into the Explorer context menu — **no external `ffsend-gui.exe` or `instances.txt` required**.

Right-click any file, multiple files, or folder $\rightarrow$ **Send to** $\rightarrow$ **Send (ffsend)** $\rightarrow$ get a secure download link copied straight to your clipboard!

![Send (ffsend) Dark Mode Dialog](docs/screenshot-dark.png)

---

## ✨ Features

* 🖱️ **Direct Explorer Context Menu Integration**: Hooks `SHCreateDefaultContextMenu` and `CDefFolderMenu_Create2` to add **Wyślij przez Send (ffsend)** cleanly above *Send to* / *Wyślij do*, complete with an icon.
* 🌐 **Dynamic GitHub Discovery & Live Uptime Tracking**:
  * Fetches community instances from [timvisee/send-instances](https://github.com/timvisee/send-instances) (with built-in European fallbacks).
  * Checks live uptime via [tdulcet/send-instances-status](https://github.com/tdulcet/send-instances-status) and skips degraded servers.
* ⚡ **Pre-Compression Connection, Proximity & Size Check**:
  * Calculates uncompressed file/folder size before creating any ZIP archive.
  * Concurrently probes `/config` via WinHTTP, measuring latency (ping in ms) and rejecting servers too small for the file.
  * Automatically selects the fastest responsive server.
* 🛡️ **Automatic Fallback to Backup Instances**:
  * If the primary upload fails, seamlessly switches to the next fastest eligible backup server.
* 📦 **Flexible Archive Formats & Compression Levels**:
  * **`.zip`** — Store (instant pure C++ `StoreZipWriter`) or compressed (`7z.exe` / built-in `tar.exe`).
  * **`.tar`** — Uncompressed pure C++ `UstarTarWriter` (zero CRC32, minimal overhead, GNU `@LongLink`, UTF-8).
  * **`.tar.gz`** — Gzip compressed via built-in Windows `tar.exe` (`--options gzip:compression-level=1|5|9`).
  * **`.7z`** — Highest compression via `7z.exe` (`-mx=0|1|5|9`).
  * Compression level dropdown: `store` (0), `fast` (1), `normal` (5), `ultra` (9).
  * Temporary archive is automatically deleted after upload or cancellation.
* 📊 **Native Win32 Real-Time Progress Dialog**:
  * Runs on a dedicated thread inside `explorer.exe` (never freezes Explorer).
  * Displays transferred size, total size, percentage, speed, ETA, active server, country, and ping.
  * Copies the share URL to the clipboard automatically and auto-closes on success.
* ⚙️ **Configurable via Windhawk Settings UI**:
  * `ffsendPath`, `menuText`, `customIconPath`, `downloadLimit`, `expiryDays`, `minUptimePercent`, `useGitHubDiscovery`, `autoCloseMs`.

---

## 📋 Prerequisites

1. **Windows 10 / 11 (x86-64)**
2. **[Windhawk](https://windhawk.net/)**
3. **ffsend CLI**: Download `ffsend.exe` from [timvisee/ffsend releases](https://github.com/timvisee/ffsend/releases) and place it in `C:\bin\ffsend.exe` (or configure `ffsendPath` in the mod settings).

---

## 🚀 Installation

1. Open **Windhawk** $\rightarrow$ **Create a new mod**.
2. Paste the contents of [`ffsend-context-menu.wh.cpp`](ffsend-context-menu.wh.cpp).
3. Click **Compile Mod** and **Enable**.

*(Alternatively, copy `ffsend-context-menu.wh.cpp` to `C:\ProgramData\Windhawk\ModsSource\local@ffsend-context-menu.wh.cpp` and compile from Windhawk.)*

---

## 📂 Project Structure

```
ffsend-sendto/
├── ffsend-context-menu.wh.cpp  # Full Windhawk C++ mod (v0.4.1)
├── ffsend-gui.cs               # Upgraded standalone C# GUI source
├── installer/ffsend-sendto.iss # Inno Setup 6 installer script
├── android/                    # 1:1 Android Share Sheet app (Send v3 E2EE)
├── docs/screenshot-dark.png    # Dark mode dialog screenshot
├── ffsend.ico                  # Icon asset
├── ffsend.png                  # Source PNG icon
├── build.bat                   # Builds ffsend-gui.exe + Inno Setup installer
└── README.md                   # Documentation
```

---

## 📜 License

MIT License. Feel free to use, modify, and distribute.
