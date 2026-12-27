# ffsend-sendto

A complete multi-platform companion suite for [ffsend](https://github.com/timvisee/ffsend) that uploads files, multiple selections, or folders to the fastest healthy Send instance and copies the end-to-end encrypted download link straight to your clipboard.

Available in three editions:
1. **Windows Windhawk Mod** (`ffsend-context-menu.wh.cpp`, v0.4.1) — native C++ Explorer **Send to** submenu integration.
2. **Windows Standalone App + Installer** (`ffsend-gui.exe` / Inno Setup 6, v0.4.0) — no Windhawk required.
3. **Android Share Sheet App** (`android/`, v0.1.0) — 1:1 native Kotlin Send v3 E2EE WebSocket uploader.

![Send (ffsend) Dark Mode Dialog](docs/screenshot-dark.png)

---

## ✨ Shared Features

* 🌐 **Dynamic GitHub Discovery & Live Uptime Tracking**:
  * Fetches community instances from [timvisee/send-instances](https://github.com/timvisee/send-instances) (with built-in European fallbacks and optional manual instance list).
  * Checks live uptime via [tdulcet/send-instances-status](https://github.com/tdulcet/send-instances-status) and skips degraded servers.
* ⚡ **Pre-Compression Connection, Proximity & Size Check**:
  * Calculates total file/folder size before creating any archive.
  * Concurrently probes `/config` to measure latency (ping in ms) and reject servers whose size limit is too small.
  * Automatically selects the fastest responsive server and falls back to backup instances if an upload fails.
* 📦 **Flexible Archive Formats & Compression Levels**:
  * **`.zip`** — Store (instant, zero compression) or compressed.
  * **`.tar`** — Uncompressed archive with minimal overhead (UTF-8 / long path support).
  * **`.tar.gz`** — Gzip compressed.
  * **`.7z`** *(Windows)* — Highest compression via `7z.exe`.
  * Compression levels: `store` (0), `fast` (1), `normal` (5), `ultra` (9).
  * Temporary archives are automatically deleted after upload or cancellation.
* 🎨 **Dark / Light / System Theme & DPI Scaling** *(Windows)*:
  * Supports `system`, `light`, and `dark` themes, custom DPI scaling (`0` = auto), and configurable font size.
* 🌍 **Multi-Language UI** *(Windhawk Mod)*:
  * Auto-detects Windows language: `en`, `pl`, `de`, `fr`, `es`, `ru`, `uk`, `zh`.

---

## 1️⃣ Windhawk Mod (Windows Explorer)

A native C++ Windhawk mod (`ffsend-context-menu.wh.cpp`) that injects **Send (ffsend)** directly into the Explorer **Send to / Wyślij do** submenu with an embedded icon and real-time Win32 progress dialog — no external `ffsend-gui.exe` required.

### Prerequisites
* Windows 10 / 11 (x86-64)
* [Windhawk](https://windhawk.net/)
* `ffsend.exe` from [timvisee/ffsend releases](https://github.com/timvisee/ffsend/releases) in `PATH` (or configured via `ffsendPath` in mod settings)

### Installation
1. Open **Windhawk** $\rightarrow$ **Create a new mod**.
2. Paste the contents of [`ffsend-context-menu.wh.cpp`](ffsend-context-menu.wh.cpp).
3. Click **Compile Mod** and **Enable**.

*(Alternatively, copy `ffsend-context-menu.wh.cpp` to `C:\ProgramData\Windhawk\ModsSource\local@ffsend-context-menu.wh.cpp` and compile from Windhawk.)*

### Key Settings
* `ffsendPath`, `manualInstances`, `menuText`, `customIconPath`
* `downloadLimit`, `expiryDays`, `minUptimePercent`, `checkPing`, `checkUptime`, `useGitHubDiscovery`
* `archiveFormat` (`.zip`/`.tar`/`.tar.gz`/`.7z`), `compressionLevel`, `sevenZipPath`
* `theme`, `dpiScalePercent`, `fontSize`, `language`, `autoCloseMs`

---

## 2️⃣ Standalone Windows App & Inno Setup Installer

A C# WinForms companion (`ffsend-gui.cs` $\rightarrow$ `ffsend-gui.exe`) with feature parity for users who do not use Windhawk. Includes a per-user **Inno Setup 6** installer (`installer/ffsend-sendto.iss`) with English and Polish wizard languages.

### Features
* Installs per-user to `%LOCALAPPDATA%\ffsend-sendto` (no admin rights required).
* Adds **Send (ffsend)** to the Windows **Send to** context menu (`shell:sendto`).
* Creates a Start Menu shortcut for **Send (ffsend) — Settings** (`--settings`).
* Stores settings in `%APPDATA%\ffsend-sendto\config.ini`.
* Supports dark/light/system theme, DPI/font scaling, archive formats & compression levels, and live GitHub server discovery.

### Prerequisites
* Windows 10 / 11 with .NET Framework 4.8 (built-in)
* `ffsend.exe` in `PATH` (or configured inside Settings)

### Installation
* **Recommended:** Download and run `ffsend-sendto-setup-0.4.0.exe` from the **Releases** page.
* **Build from source:** Run [`build.bat`](build.bat) — it compiles `ffsend-gui.exe` with `csc.exe` and, if Inno Setup 6 (`ISCC.exe`) is installed, generates `installer\dist\ffsend-sendto-setup-0.4.0.exe`.

---

## 3️⃣ Android Share Sheet App

A native Kotlin Android app (`android/`, v0.1.0, Android 8.0+ / API 26–35) bringing the same workflow to mobile via the Android **Share Sheet**.

### Features
* Appears in the system **Share** menu (`ACTION_SEND` / `ACTION_SEND_MULTIPLE`) with a floating upload dialog (`ShareUploadActivity`).
* Pure-Kotlin **Send v3 end-to-end encrypted WebSocket** uploader (`SendV3Uploader.kt`) — no external binaries needed.
* Built-in server picker with live GitHub discovery, ping measurement, uptime check, and size validation (`ServerPicker.kt`).
* Multi-file archiving to `.zip`, `.tar`, or `.tar.gz` (`ArchiveBuilder.kt`).
* Settings screen (`MainActivity.kt`) and automatic clipboard copy on completion.

### Installation & Build
* **APK:** Download `app-debug.apk` from the **Releases** page and install it on your Android 8.0+ device.
* **Build from source:** Open `android/` in Android Studio or run Gradle with JDK 17–22:
  ```bash
  cd android
  ./gradlew assembleDebug
  ```
  Output: `android/app/build/outputs/apk/debug/app-debug.apk`.

---

## 📂 Project Structure

```
ffsend-sendto/
├── ffsend-context-menu.wh.cpp  # Windhawk C++ Explorer mod (v0.4.1)
├── ffsend-gui.cs               # Standalone Windows C# WinForms app (v0.4.0)
├── installer/
│   └── ffsend-sendto.iss       # Inno Setup 6 installer script
├── android/                    # Android Share Sheet app (Kotlin, Send v3 E2EE, v0.1.0)
├── docs/
│   └── screenshot-dark.png     # Dark mode dialog screenshot
├── ffsend.ico                  # Icon asset
├── ffsend.png                  # Source PNG icon
├── build.bat                   # Builds ffsend-gui.exe + Inno Setup installer
└── README.md                   # Documentation
```

---

## 📜 License

MIT License. Feel free to use, modify, and distribute.
