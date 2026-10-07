# ffsend-sendto

A lightweight, zero-dependency Windows **"Send to" Context Menu** companion and mini-GUI for [ffsend](https://github.com/timvisee/ffsend) (Firefox Send / Send service client).

Right-click any file or folder $\rightarrow$ **Send to** $\rightarrow$ **Send (ffsend)** $\rightarrow$ get a secure download link copied straight to your clipboard!

---

## ✨ Features

* 🖱️ **Seamless Context Menu Integration**: Send files straight from Windows Explorer via the native *Send to* (*Wyślij do*) menu.
* 📦 **Automatic ZIP Packaging**: Selecting multiple files or directories automatically bundles them into a standard `.zip` archive using Store mode (`NoCompression` / zero CPU overhead) instead of `ffsend`'s default `.tar`, so any recipient on Windows, macOS, or mobile can open it natively.
* 📊 **Real-Time Progress & Speed**: Live determinate progress bar displaying:
  * Transferred vs Total size (e.g. `14.2 MB / 45.0 MB (31%)`)
  * Real-time upload speed (e.g. `• 2.85 MB/s`)
  * Estimated time remaining (e.g. `• ok. 11s`)
* 📋 **Automatic Clipboard Copy**: Generated share URLs are instantly copied to your Windows clipboard (`Ctrl + V`).
* ⏱️ **Preconfigured Limits**: Uploads default to **10 downloads** and **2 days (48h)** expiry.
* 🪟 **Native Mini-GUI**: Clean, lightweight Windows dialog (~13 KB binary) with zero console flashing and an embedded icon. Auto-closes after 1.5 seconds on success or instantly on `Esc`/`Enter`.
* 🪶 **Zero External Dependencies**: Pure C# WinForms application compiled with the built-in Microsoft .NET Framework compiler (`csc.exe`). No heavy runtimes or package managers required.

---

## 📋 Prerequisites

1. **Windows 10 / 11**
2. **ffsend CLI**: Download `ffsend.exe` from the [official repository](https://github.com/timvisee/ffsend/releases) and place it in your `PATH` or `C:\bin\ffsend.exe`.

---

## 🚀 Installation & Setup

### 1. Build the Executable
Run the included `build.bat` script or execute:

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /win32icon:"ffsend.ico" /out:"C:\bin\ffsend-gui.exe" /r:System.Windows.Forms.dll,System.Drawing.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll ffsend-gui.cs
```

This compiles a standalone `ffsend-gui.exe` (with the application icon embedded directly into the binary).

### 2. Add to the Windows "Send to" Menu
1. Press `Win + R`, type `shell:sendto`, and press `Enter`.
2. Right-click inside the folder $\rightarrow$ **New** $\rightarrow$ **Shortcut**.
3. Set the target location to:
   ```
   C:\bin\ffsend-gui.exe
   ```
4. Name the shortcut `Send (ffsend)`.

*(Or configure it via PowerShell)*:
```powershell
$WshShell = New-Object -ComObject WScript.Shell
$shortcut = $WshShell.CreateShortcut("$env:APPDATA\Microsoft\Windows\SendTo\Send (ffsend).lnk")
$shortcut.TargetPath = "C:\bin\ffsend-gui.exe"
$shortcut.WorkingDirectory = "C:\bin"
$shortcut.IconLocation = "C:\bin\ffsend-gui.exe,0"
$shortcut.Description = "Upload files via ffsend and copy link to clipboard"
$shortcut.Save()
```

---

## 💡 Usage

1. Select one or multiple files / folders in Windows Explorer.
2. Right-click $\rightarrow$ **Send to** $\rightarrow$ **Send (ffsend)**.
   *(On Windows 11, click "Show more options" or press `Shift + F10` if using the modern context menu)*.
3. The mini-window will show the live upload progress.
4. Once completed, the window confirms success and the link is already in your clipboard — just press **`Ctrl + V`** to paste and share!

---

## ⚙️ Configuration & Customization

The upload parameters can be customized directly in `ffsend-gui.cs` under the `DoUpload` method:

```csharp
psi.Arguments = "upload -f -d 10 -e 2d -c -y \"" + targetFileToUpload + "\"";
```

* `-d <COUNT>`: Download limit (e.g. `-d 5`, `-d 10`, `-d 20`).
* `-e <TIME>`: Expiry duration (e.g. `-e 1h`, `-e 24h`, `-e 2d`, `-e 3d`).
* `-p <PASS>`: Add password protection if desired.

After modifying, simply run `build.bat` to recompile.

---

## 📂 Project Structure

```
ffsend-sendto/
├── ffsend-gui.cs        # Main C# source code with GUI & progress parser
├── ffsend.ico           # Windows icon asset embedded during compilation
├── ffsend.png           # Raw 64x64 PNG icon source
├── build.bat            # Automated build script using csc.exe
├── ffsend-sendto.cmd    # Lightweight headless CMD alternative
└── README.md            # Documentation
```

---

## 📜 License

MIT License. Feel free to use, modify, and distribute.
