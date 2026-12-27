// ==WindhawkMod==
// @id              ffsend-context-menu
// @name            Context Menu: Send (ffsend)
// @description     Adds "Wyślij przez Send (ffsend)" directly to the Explorer context menu with live ping/uptime server selection from GitHub, pre-compression size check, native Store ZIP bundling, and a real-time progress dialog.
// @version         0.1.0
// @author          Antigravity
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -lshlwapi -lole32 -lshell32 -luser32 -lgdi32 -lwinhttp -lcomctl32
// ==/WindhawkMod==

// ==WindhawkModReadme==
/*
# Context Menu: Send (ffsend)

Integrates [ffsend](https://github.com/timvisee/ffsend) directly into the Windows Explorer context menu — **no external `ffsend-gui.exe` or `instances.txt` required**.

### Features
- **Direct Context Menu Entry**: Right-click any file, multiple files, or folder → **Wyślij przez Send (ffsend)**.
- **Dynamic GitHub Discovery & Live Uptime**:
  - Fetches community instances from [timvisee/send-instances](https://github.com/timvisee/send-instances) (with built-in European fallbacks).
  - Checks live uptime from [tdulcet/send-instances-status](https://github.com/tdulcet/send-instances-status) and skips degraded servers.
- **Pre-Compression Connection, Size & Ping Check**:
  - Measures latency (ping in ms) concurrently across instances and picks the closest/fastest server.
  - Calculates uncompressed size before creating any ZIP archive and ensures the chosen server accepts it.
- **Native Store ZIP Bundling**:
  - Multiple files or folders are automatically bundled into a standard UTF-8 `.zip` archive (method 0 / Store, zero CPU overhead, chunked I/O) instead of `.tar`.
  - Temporary `.zip` is deleted automatically when finished or cancelled.
- **Real-Time Win32 Progress Dialog**:
  - Native Segoe UI dialog running on a dedicated thread (never freezes Explorer).
  - Shows transferred size, total size, percentage, speed, ETA, active server, country, and ping.
  - Automatic fallback to backup instances if the primary upload fails.
  - Copies the resulting download link straight to your clipboard and auto-closes on success.

### Prerequisites
- `ffsend.exe` placed in `C:\bin\ffsend.exe` (or set a custom path in **Settings**).
*/
// ==/WindhawkModReadme==

// ==WindhawkModSettings==
/*
- ffsendPath: C:\bin\ffsend.exe
  $name: Path to ffsend.exe
  $description: Full path to ffsend.exe (or just "ffsend.exe" if it is in PATH).
- menuText: "Wyślij przez Send (ffsend)"
  $name: Context menu text
  $description: Label shown in the Windows Explorer context menu.
- customIconPath: ""
  $name: Custom icon path (optional)
  $description: Optional full path to an .ico or .exe file for the menu/dialog icon.
- downloadLimit: 10
  $name: Default download limit
  $description: Requested download count limit (automatically clamped to each server's maximum).
- expiryDays: 2
  $name: Default expiry (days)
  $description: Requested link lifetime in days (automatically clamped to each server's maximum).
- minUptimePercent: 80
  $name: Minimum server uptime (%)
  $description: Skip Send instances whose reported GitHub uptime is below this percentage.
- useGitHubDiscovery: true
  $name: Discover instances from GitHub
  $description: Dynamically fetch the latest instances list and live uptime stats from GitHub.
- autoCloseMs: 1500
  $name: Auto-close delay (ms)
  $description: Milliseconds before the dialog closes automatically after a successful upload (0 = keep open).
*/
// ==/WindhawkModSettings==

#include <windhawk_utils.h>

#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shobjidl.h>
#include <winhttp.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cwchar>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <unordered_set>
#include <vector>

constexpr ULONG_PTR kWhSendMenuTag = 0x57484653; // "WHFS"
constexpr UINT WM_APP_UPDATE_STATUS = WM_APP + 1;
constexpr UINT WM_APP_UPDATE_PROGRESS = WM_APP + 2;
constexpr UINT WM_APP_UPDATE_TITLE = WM_APP + 3;
constexpr UINT WM_APP_UPLOAD_DONE = WM_APP + 4;
constexpr UINT_PTR kAutoCloseTimerId = 1001;

constexpr int kCtrlTitle = 201;
constexpr int kCtrlStatus = 202;
constexpr int kCtrlProgress = 203;
constexpr int kCtrlLink = 204;
constexpr int kCtrlCloseBtn = 205;
constexpr int kCtrlIcon = 206;

// ============================================================================
// Settings
// ============================================================================

struct Settings {
    std::wstring ffsendPath = L"C:\\bin\\ffsend.exe";
    std::wstring menuText = L"Wy\u015blij przez Send (ffsend)";
    std::wstring customIconPath;
    int downloadLimit = 10;
    int expiryDays = 2;
    int minUptimePercent = 80;
    bool useGitHubDiscovery = true;
    int autoCloseMs = 1500;
};

Settings g_settings;
std::mutex g_settingsMutex;

std::wstring GetStringSettingSafe(PCWSTR name) {
    PCWSTR raw = Wh_GetStringSetting(name);
    std::wstring val = raw ? raw : L"";
    if (raw) {
        Wh_FreeStringSetting(raw);
    }
    return val;
}

void LoadSettings() {
    Settings s;
    s.ffsendPath = GetStringSettingSafe(L"ffsendPath");
    if (s.ffsendPath.empty()) {
        s.ffsendPath = L"C:\\bin\\ffsend.exe";
    }
    s.menuText = GetStringSettingSafe(L"menuText");
    if (s.menuText.empty()) {
        s.menuText = L"Wy\u015blij przez Send (ffsend)";
    }
    s.customIconPath = GetStringSettingSafe(L"customIconPath");

    s.downloadLimit = Wh_GetIntSetting(L"downloadLimit");
    if (s.downloadLimit < 1) s.downloadLimit = 1;
    if (s.downloadLimit > 1000) s.downloadLimit = 1000;

    s.expiryDays = Wh_GetIntSetting(L"expiryDays");
    if (s.expiryDays < 1) s.expiryDays = 1;
    if (s.expiryDays > 30) s.expiryDays = 30;

    s.minUptimePercent = Wh_GetIntSetting(L"minUptimePercent");
    if (s.minUptimePercent < 0) s.minUptimePercent = 0;
    if (s.minUptimePercent > 100) s.minUptimePercent = 100;

    s.useGitHubDiscovery = Wh_GetIntSetting(L"useGitHubDiscovery") != 0;

    s.autoCloseMs = Wh_GetIntSetting(L"autoCloseMs");
    if (s.autoCloseMs < 0) s.autoCloseMs = 0;
    if (s.autoCloseMs > 60000) s.autoCloseMs = 60000;

    std::lock_guard<std::mutex> lock(g_settingsMutex);
    g_settings = std::move(s);
}

Settings GetSettingsCopy() {
    std::lock_guard<std::mutex> lock(g_settingsMutex);
    return g_settings;
}

// ============================================================================
// String & File Helpers
// ============================================================================

std::string WideToUtf8(const std::wstring& w) {
    if (w.empty()) return {};
    int needed = WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), nullptr, 0, nullptr, nullptr);
    if (needed <= 0) return {};
    std::string out(needed, '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), out.data(), needed, nullptr, nullptr);
    return out;
}

std::wstring Utf8ToWide(const std::string& s) {
    if (s.empty()) return {};
    int needed = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
    if (needed <= 0) return {};
    std::wstring out(needed, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), out.data(), needed);
    return out;
}

std::string TrimA(const std::string& s) {
    size_t a = 0;
    while (a < s.size() && (unsigned char)s[a] <= 32) ++a;
    size_t b = s.size();
    while (b > a && (unsigned char)s[b - 1] <= 32) --b;
    return s.substr(a, b - a);
}

std::wstring TrimW(const std::wstring& s) {
    size_t a = 0;
    while (a < s.size() && iswspace(s[a])) ++a;
    size_t b = s.size();
    while (b > a && iswspace(s[b - 1])) --b;
    return s.substr(a, b - a);
}

std::wstring ToLowerW(std::wstring s) {
    std::transform(s.begin(), s.end(), s.begin(), [](wchar_t c) { return (wchar_t)towlower(c); });
    return s;
}

std::wstring GetFileNameW(const std::wstring& path) {
    std::wstring trimmed = path;
    while (trimmed.size() > 1 && (trimmed.back() == L'\\' || trimmed.back() == L'/')) {
        trimmed.pop_back();
    }
    size_t pos = trimmed.find_last_of(L"\\/");
    return (pos == std::wstring::npos) ? trimmed : trimmed.substr(pos + 1);
}

std::wstring GetFileNameWithoutExtW(const std::wstring& path) {
    std::wstring name = GetFileNameW(path);
    size_t dot = name.find_last_of(L'.');
    if (dot != std::wstring::npos && dot > 0) {
        return name.substr(0, dot);
    }
    return name;
}

bool IsDirectoryW(const std::wstring& path) {
    DWORD attr = GetFileAttributesW(path.c_str());
    return (attr != INVALID_FILE_ATTRIBUTES) && (attr & FILE_ATTRIBUTE_DIRECTORY);
}

bool IsFileW(const std::wstring& path) {
    DWORD attr = GetFileAttributesW(path.c_str());
    return (attr != INVALID_FILE_ATTRIBUTES) && !(attr & FILE_ATTRIBUTE_DIRECTORY);
}

std::wstring FormatBytesW(uint64_t bytes) {
    wchar_t buf[64];
    if (bytes >= (1024ULL * 1024ULL * 1024ULL)) {
        swprintf_s(buf, L"%.2f GB", (double)bytes / (1024.0 * 1024.0 * 1024.0));
    } else if (bytes >= (1024ULL * 1024ULL)) {
        swprintf_s(buf, L"%.2f MB", (double)bytes / (1024.0 * 1024.0));
    } else if (bytes >= 1024ULL) {
        swprintf_s(buf, L"%.2f KB", (double)bytes / 1024.0);
    } else {
        swprintf_s(buf, L"%llu B", (unsigned long long)bytes);
    }
    return buf;
}

uint64_t CalculateDirSize(const std::wstring& dirPath) {
    uint64_t total = 0;
    std::wstring pattern = dirPath;
    if (!pattern.empty() && pattern.back() != L'\\' && pattern.back() != L'/') {
        pattern += L'\\';
    }
    pattern += L'*';

    WIN32_FIND_DATAW fd;
    HANDLE hFind = FindFirstFileW(pattern.c_str(), &fd);
    if (hFind == INVALID_HANDLE_VALUE) {
        return 0;
    }

    do {
        if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) {
            continue;
        }
        std::wstring full = dirPath;
        if (!full.empty() && full.back() != L'\\' && full.back() != L'/') {
            full += L'\\';
        }
        full += fd.cFileName;

        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
            if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) {
                total += CalculateDirSize(full);
            }
        } else {
            ULARGE_INTEGER sz;
            sz.LowPart = fd.nFileSizeLow;
            sz.HighPart = fd.nFileSizeHigh;
            total += sz.QuadPart;
        }
    } while (FindNextFileW(hFind, &fd));

    FindClose(hFind);
    return total;
}

uint64_t CalculateTotalInputSize(const std::vector<std::wstring>& paths) {
    uint64_t total = 0;
    for (const auto& p : paths) {
        DWORD attr = GetFileAttributesW(p.c_str());
        if (attr == INVALID_FILE_ATTRIBUTES) continue;
        if (attr & FILE_ATTRIBUTE_DIRECTORY) {
            total += CalculateDirSize(p);
        } else {
            WIN32_FILE_ATTRIBUTE_DATA fad = {};
            if (GetFileAttributesExW(p.c_str(), GetFileExInfoStandard, &fad)) {
                ULARGE_INTEGER sz;
                sz.LowPart = fad.nFileSizeLow;
                sz.HighPart = fad.nFileSizeHigh;
                total += sz.QuadPart;
            }
        }
    }
    return total;
}

std::wstring ResolveFfsendPath(const Settings& settings) {
    if (IsFileW(settings.ffsendPath)) {
        return settings.ffsendPath;
    }
    wchar_t found[MAX_PATH] = {};
    DWORD len = SearchPathW(nullptr, settings.ffsendPath.c_str(), L".exe", MAX_PATH, found, nullptr);
    if (len > 0 && len < MAX_PATH) {
        return found;
    }
    len = SearchPathW(nullptr, L"ffsend.exe", nullptr, MAX_PATH, found, nullptr);
    if (len > 0 && len < MAX_PATH) {
        return found;
    }
    return settings.ffsendPath;
}

bool CopyTextToClipboardW(HWND hwnd, const std::wstring& text) {
    if (text.empty()) return false;
    size_t bytes = (text.size() + 1) * sizeof(wchar_t);
    for (int attempt = 0; attempt < 10; ++attempt) {
        if (OpenClipboard(hwnd)) {
            EmptyClipboard();
            HGLOBAL hMem = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (hMem) {
                void* ptr = GlobalLock(hMem);
                if (ptr) {
                    memcpy(ptr, text.c_str(), bytes);
                    GlobalUnlock(hMem);
                    SetClipboardData(CF_UNICODETEXT, hMem);
                    CloseClipboard();
                    return true;
                }
                GlobalFree(hMem);
            }
            CloseClipboard();
        }
        Sleep(50);
    }
    return false;
}

// ============================================================================
// Icon & Bitmap Helpers
// ============================================================================

std::mutex g_iconMutex;
HBITMAP g_hbmpMenuIcon = nullptr;
HICON g_hIconDialog = nullptr;
bool g_iconsLoaded = false;
std::wstring g_loadedIconSource;

HBITMAP IconToMenuBitmap(HICON hIcon) {
    if (!hIcon) return nullptr;
    int cx = GetSystemMetrics(SM_CXSMICON);
    int cy = GetSystemMetrics(SM_CYSMICON);
    if (cx <= 0) cx = 16;
    if (cy <= 0) cy = 16;

    BITMAPINFO bmi = {};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = cx;
    bmi.bmiHeader.biHeight = -cy;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HDC hdcScreen = GetDC(nullptr);
    HBITMAP hbm = CreateDIBSection(hdcScreen, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (hbm) {
        HDC hdcMem = CreateCompatibleDC(hdcScreen);
        if (hdcMem) {
            HGDIOBJ old = SelectObject(hdcMem, hbm);
            DrawIconEx(hdcMem, 0, 0, hIcon, cx, cy, 0, nullptr, DI_NORMAL);
            SelectObject(hdcMem, old);
            DeleteDC(hdcMem);
        }
    }
    ReleaseDC(nullptr, hdcScreen);
    return hbm;
}

HICON LoadAppIcon(const Settings& settings, int size) {
    // 1. Custom icon path
    if (!settings.customIconPath.empty() && IsFileW(settings.customIconPath)) {
        HICON hIcon = (HICON)LoadImageW(nullptr, settings.customIconPath.c_str(), IMAGE_ICON, size, size, LR_LOADFROMFILE);
        if (hIcon) return hIcon;
        HICON extracted = nullptr;
        if (ExtractIconExW(settings.customIconPath.c_str(), 0, size >= 32 ? &extracted : nullptr, size < 32 ? &extracted : nullptr, 1) > 0 && extracted) {
            return extracted;
        }
    }

    // 2. Icon from ffsend.exe
    std::wstring ffsend = ResolveFfsendPath(settings);
    if (IsFileW(ffsend)) {
        HICON extracted = nullptr;
        if (ExtractIconExW(ffsend.c_str(), 0, size >= 32 ? &extracted : nullptr, size < 32 ? &extracted : nullptr, 1) > 0 && extracted) {
            return extracted;
        }
    }

    // 3. Fallback system shell icon (globe/share)
    HICON sysIcon = nullptr;
    if (ExtractIconExW(L"shell32.dll", 14, size >= 32 ? &sysIcon : nullptr, size < 32 ? &sysIcon : nullptr, 1) > 0 && sysIcon) {
        return sysIcon;
    }
    return nullptr;
}

HBITMAP GetMenuIconBitmap(const Settings& settings) {
    std::wstring key = settings.customIconPath + L"|" + settings.ffsendPath;
    std::lock_guard<std::mutex> lock(g_iconMutex);
    if (g_iconsLoaded && g_loadedIconSource == key) {
        return g_hbmpMenuIcon;
    }
    if (g_hbmpMenuIcon) {
        DeleteObject(g_hbmpMenuIcon);
        g_hbmpMenuIcon = nullptr;
    }
    int sm = GetSystemMetrics(SM_CXSMICON);
    HICON hIcon = LoadAppIcon(settings, sm > 0 ? sm : 16);
    if (hIcon) {
        g_hbmpMenuIcon = IconToMenuBitmap(hIcon);
        DestroyIcon(hIcon);
    }
    g_loadedIconSource = key;
    g_iconsLoaded = true;
    return g_hbmpMenuIcon;
}

// ============================================================================
// Pure C++ Store-mode ZIP Writer (UTF-8 filenames, zero compression, chunked)
// ============================================================================

uint32_t g_crcTable[256];
std::once_flag g_crcInitFlag;

void InitCrc32Table() {
    for (uint32_t i = 0; i < 256; ++i) {
        uint32_t c = i;
        for (int j = 0; j < 8; ++j) {
            c = (c & 1) ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
        }
        g_crcTable[i] = c;
    }
}

uint32_t UpdateCrc32(uint32_t crc, const uint8_t* data, size_t len) {
    uint32_t c = crc ^ 0xFFFFFFFFu;
    for (size_t i = 0; i < len; ++i) {
        c = g_crcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
    }
    return c ^ 0xFFFFFFFFu;
}

class StoreZipWriter {
public:
    bool Open(const std::wstring& path) {
        std::call_once(g_crcInitFlag, InitCrc32Table);
        m_file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        m_offset = 0;
        m_entries.clear();
        return m_file != INVALID_HANDLE_VALUE;
    }

    bool AddFile(const std::wstring& diskPath, const std::string& zipEntryNameUtf8, const std::atomic<bool>& cancelled) {
        if (m_file == INVALID_HANDLE_VALUE) return false;
        HANDLE hIn = CreateFileW(diskPath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
        if (hIn == INVALID_HANDLE_VALUE) return false;

        LARGE_INTEGER fileSizeLI = {};
        if (!GetFileSizeEx(hIn, &fileSizeLI)) {
            CloseHandle(hIn);
            return false;
        }
        uint64_t fileSize = (uint64_t)fileSizeLI.QuadPart;

        FILETIME ftWrite = {};
        GetFileTime(hIn, nullptr, nullptr, &ftWrite);
        WORD dosDate = 0, dosTime = 0;
        FileTimeToDosDateTime(&ftWrite, &dosDate, &dosTime);

        uint64_t localHeaderOffset = m_offset;
        uint32_t crc = 0;

        // Write placeholder Local File Header (30 bytes + name)
        uint8_t lfh[30] = {};
        WriteU32(lfh + 0, 0x04034B50u); // signature
        WriteU16(lfh + 4, 20);          // version needed (2.0)
        WriteU16(lfh + 6, 0x0800u);     // UTF-8 filename flag
        WriteU16(lfh + 8, 0);           // method: Store (no compression)
        WriteU16(lfh + 10, dosTime);
        WriteU16(lfh + 12, dosDate);
        WriteU32(lfh + 14, 0);          // CRC placeholder
        WriteU32(lfh + 18, (uint32_t)(fileSize & 0xFFFFFFFFu));
        WriteU32(lfh + 22, (uint32_t)(fileSize & 0xFFFFFFFFu));
        WriteU16(lfh + 26, (uint16_t)zipEntryNameUtf8.size());
        WriteU16(lfh + 28, 0);          // extra length

        if (!WriteAll(lfh, sizeof(lfh)) || !WriteAll(zipEntryNameUtf8.data(), zipEntryNameUtf8.size())) {
            CloseHandle(hIn);
            return false;
        }

        // Stream file contents & compute CRC32
        const size_t kBufSize = 1024 * 1024;
        std::vector<uint8_t> buf(kBufSize);
        uint64_t bytesWritten = 0;
        DWORD readBytes = 0;
        while (ReadFile(hIn, buf.data(), (DWORD)kBufSize, &readBytes, nullptr) && readBytes > 0) {
            if (cancelled.load()) {
                CloseHandle(hIn);
                return false;
            }
            crc = UpdateCrc32(crc, buf.data(), readBytes);
            if (!WriteAll(buf.data(), readBytes)) {
                CloseHandle(hIn);
                return false;
            }
            bytesWritten += readBytes;
        }
        CloseHandle(hIn);

        // Seek back to patch CRC32 and exact size
        uint64_t endOffset = m_offset;
        LARGE_INTEGER pos;
        pos.QuadPart = (LONGLONG)(localHeaderOffset + 14);
        if (SetFilePointerEx(m_file, pos, nullptr, FILE_BEGIN)) {
            uint8_t patch[12];
            WriteU32(patch + 0, crc);
            WriteU32(patch + 4, (uint32_t)(bytesWritten & 0xFFFFFFFFu));
            WriteU32(patch + 8, (uint32_t)(bytesWritten & 0xFFFFFFFFu));
            DWORD written = 0;
            WriteFile(m_file, patch, sizeof(patch), &written, nullptr);
        }
        pos.QuadPart = (LONGLONG)endOffset;
        SetFilePointerEx(m_file, pos, nullptr, FILE_BEGIN);

        Entry e;
        e.name = zipEntryNameUtf8;
        e.crc = crc;
        e.size = (uint32_t)(bytesWritten & 0xFFFFFFFFu);
        e.localOffset = (uint32_t)(localHeaderOffset & 0xFFFFFFFFu);
        e.dosTime = dosTime;
        e.dosDate = dosDate;
        m_entries.push_back(std::move(e));
        return true;
    }

    bool AddFolderRecursive(const std::wstring& folderPath, const std::string& relPrefix, const std::atomic<bool>& cancelled) {
        std::wstring pattern = folderPath;
        if (!pattern.empty() && pattern.back() != L'\\' && pattern.back() != L'/') {
            pattern += L'\\';
        }
        pattern += L'*';

        WIN32_FIND_DATAW fd;
        HANDLE hFind = FindFirstFileW(pattern.c_str(), &fd);
        if (hFind == INVALID_HANDLE_VALUE) return true;

        bool ok = true;
        do {
            if (cancelled.load()) {
                ok = false;
                break;
            }
            if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) {
                continue;
            }
            std::wstring full = folderPath;
            if (!full.empty() && full.back() != L'\\' && full.back() != L'/') {
                full += L'\\';
            }
            full += fd.cFileName;

            std::string entryUtf8 = relPrefix.empty()
                ? WideToUtf8(fd.cFileName)
                : (relPrefix + "/" + WideToUtf8(fd.cFileName));

            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
                if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) {
                    if (!AddFolderRecursive(full, entryUtf8, cancelled)) {
                        ok = false;
                        break;
                    }
                }
            } else {
                if (!AddFile(full, entryUtf8, cancelled)) {
                    ok = false;
                    break;
                }
            }
        } while (FindNextFileW(hFind, &fd));

        FindClose(hFind);
        return ok;
    }

    bool Finalize() {
        if (m_file == INVALID_HANDLE_VALUE) return false;
        uint64_t cdOffset = m_offset;
        uint64_t cdSize = 0;

        for (const auto& e : m_entries) {
            uint8_t cdh[46] = {};
            WriteU32(cdh + 0, 0x02014B50u); // signature
            WriteU16(cdh + 4, 20);          // version made by
            WriteU16(cdh + 6, 20);          // version needed
            WriteU16(cdh + 8, 0x0800u);     // UTF-8 flag
            WriteU16(cdh + 10, 0);          // method: Store
            WriteU16(cdh + 12, e.dosTime);
            WriteU16(cdh + 14, e.dosDate);
            WriteU32(cdh + 16, e.crc);
            WriteU32(cdh + 20, e.size);
            WriteU32(cdh + 24, e.size);
            WriteU16(cdh + 28, (uint16_t)e.name.size());
            WriteU32(cdh + 42, e.localOffset);

            if (!WriteAll(cdh, sizeof(cdh)) || !WriteAll(e.name.data(), e.name.size())) {
                Close();
                return false;
            }
            cdSize += sizeof(cdh) + e.name.size();
        }

        uint8_t eocd[22] = {};
        WriteU32(eocd + 0, 0x06054B50u);
        WriteU16(eocd + 8, (uint16_t)m_entries.size());
        WriteU16(eocd + 10, (uint16_t)m_entries.size());
        WriteU32(eocd + 12, (uint32_t)(cdSize & 0xFFFFFFFFu));
        WriteU32(eocd + 16, (uint32_t)(cdOffset & 0xFFFFFFFFu));

        bool ok = WriteAll(eocd, sizeof(eocd));
        Close();
        return ok;
    }

    void Close() {
        if (m_file != INVALID_HANDLE_VALUE) {
            CloseHandle(m_file);
            m_file = INVALID_HANDLE_VALUE;
        }
    }

    ~StoreZipWriter() { Close(); }

private:
    struct Entry {
        std::string name;
        uint32_t crc = 0;
        uint32_t size = 0;
        uint32_t localOffset = 0;
        WORD dosTime = 0;
        WORD dosDate = 0;
    };

    HANDLE m_file = INVALID_HANDLE_VALUE;
    uint64_t m_offset = 0;
    std::vector<Entry> m_entries;

    bool WriteAll(const void* data, size_t len) {
        DWORD written = 0;
        if (!WriteFile(m_file, data, (DWORD)len, &written, nullptr) || written != len) {
            return false;
        }
        m_offset += written;
        return true;
    }

    static void WriteU16(uint8_t* p, uint16_t v) {
        p[0] = (uint8_t)(v & 0xFF);
        p[1] = (uint8_t)((v >> 8) & 0xFF);
    }

    static void WriteU32(uint8_t* p, uint32_t v) {
        p[0] = (uint8_t)(v & 0xFF);
        p[1] = (uint8_t)((v >> 8) & 0xFF);
        p[2] = (uint8_t)((v >> 16) & 0xFF);
        p[3] = (uint8_t)((v >> 24) & 0xFF);
    }
};

// ============================================================================
// HTTP Helpers (WinHTTP) & GitHub Instance Discovery
// ============================================================================

struct SendInstance {
    std::string url;
    std::string host;
    std::string country;
    std::string slug;
    double uptime = 99.0;
    uint64_t pingMs = 9999;
    bool isAlive = false;
    int maxDownloads = 10;
    int64_t maxExpireSec = 172800;
    uint64_t maxFileSize = 2684354560ULL;
};

bool HttpGetUtf8(const std::string& fullUrl, int timeoutMs, std::string& outBody, DWORD& outStatus, uint64_t& outElapsedMs) {
    outBody.clear();
    outStatus = 0;
    outElapsedMs = 9999;

    std::wstring wUrl = Utf8ToWide(fullUrl);
    URL_COMPONENTS uc = {};
    uc.dwStructSize = sizeof(uc);
    wchar_t hostBuf[256] = {};
    wchar_t pathBuf[2048] = {};
    uc.lpszHostName = hostBuf;
    uc.dwHostNameLength = ARRAYSIZE(hostBuf);
    uc.lpszUrlPath = pathBuf;
    uc.dwUrlPathLength = ARRAYSIZE(pathBuf);

    if (!WinHttpCrackUrl(wUrl.c_str(), (DWORD)wUrl.size(), 0, &uc)) {
        return false;
    }

    ULONGLONG tStart = GetTickCount64();

    HINTERNET hSession = WinHttpOpen(L"ffsend-wh-mod/0.1", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!hSession) return false;

    WinHttpSetTimeouts(hSession, timeoutMs, timeoutMs, timeoutMs, timeoutMs);

    HINTERNET hConnect = WinHttpConnect(hSession, hostBuf, uc.nPort, 0);
    if (!hConnect) {
        WinHttpCloseHandle(hSession);
        return false;
    }

    DWORD flags = (uc.nScheme == INTERNET_SCHEME_HTTPS) ? WINHTTP_FLAG_SECURE : 0;
    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"GET", pathBuf, nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, flags);
    if (!hRequest) {
        WinHttpCloseHandle(hConnect);
        WinHttpCloseHandle(hSession);
        return false;
    }

    bool ok = false;
    if (WinHttpSendRequest(hRequest, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) &&
        WinHttpReceiveResponse(hRequest, nullptr)) {

        outElapsedMs = GetTickCount64() - tStart;

        DWORD statusSize = sizeof(outStatus);
        WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &outStatus, &statusSize, WINHTTP_NO_HEADER_INDEX);

        if (outStatus == 200) {
            char buf[4096];
            DWORD read = 0;
            while (WinHttpReadData(hRequest, buf, sizeof(buf), &read) && read > 0) {
                if (outBody.size() + read > 256 * 1024) break;
                outBody.append(buf, read);
            }
            ok = true;
        }
    } else {
        outElapsedMs = GetTickCount64() - tStart;
    }

    WinHttpCloseHandle(hRequest);
    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);
    return ok;
}

bool ExtractJsonUint64(const std::string& json, const char* key, uint64_t& outVal) {
    std::string needle = std::string("\"") + key + "\"";
    size_t pos = json.find(needle);
    if (pos == std::string::npos) return false;
    pos = json.find(':', pos + needle.size());
    if (pos == std::string::npos) return false;
    ++pos;
    while (pos < json.size() && (json[pos] == ' ' || json[pos] == '\t' || json[pos] == '\r' || json[pos] == '\n')) ++pos;
    if (pos >= json.size() || json[pos] < '0' || json[pos] > '9') return false;
    outVal = strtoull(json.c_str() + pos, nullptr, 10);
    return true;
}

bool ExtractJsonString(const std::string& json, const char* key, std::string& outVal) {
    std::string needle = std::string("\"") + key + "\"";
    size_t pos = json.find(needle);
    if (pos == std::string::npos) return false;
    pos = json.find(':', pos + needle.size());
    if (pos == std::string::npos) return false;
    pos = json.find('"', pos + 1);
    if (pos == std::string::npos) return false;
    size_t end = json.find('"', pos + 1);
    if (end == std::string::npos) return false;
    outVal = json.substr(pos + 1, end - pos - 1);
    return true;
}

std::string ExtractHostFromUrl(const std::string& url) {
    size_t p = url.find("://");
    size_t start = (p == std::string::npos) ? 0 : (p + 3);
    size_t end = url.find_first_of("/:?#", start);
    return (end == std::string::npos) ? url.substr(start) : url.substr(start, end - start);
}

std::vector<SendInstance> DiscoverInstances(bool useGitHub) {
    std::vector<SendInstance> list;
    std::unordered_set<std::string> seen;

    auto addInst = [&](const std::string& url, const std::string& country, const std::string& slug, double defaultUptime) {
        std::string clean = url;
        while (!clean.empty() && clean.back() == '/') clean.pop_back();
        if (clean.empty()) return;
        if (seen.insert(clean).second) {
            SendInstance inst;
            inst.url = clean;
            inst.host = ExtractHostFromUrl(clean);
            inst.country = country;
            inst.slug = slug;
            inst.uptime = defaultUptime;
            list.push_back(std::move(inst));
        }
    };

    // Proven EU defaults closest to Poland
    addInst("https://send.turingpoint.de", "Germany", "send-turingpoint-de", 99.24);
    addInst("https://send.codespace.cz", "Czechia", "send-codespace-cz", 99.42);
    addInst("https://upload.nolog.cz", "Czechia", "upload-nolog-cz", 99.93);
    addInst("https://drop.chapril.org", "Germany", "drop-chapril-org", 99.49);
    addInst("https://send.vis.ee", "Netherlands", "send-vis-ee", 99.75);

    if (useGitHub) {
        std::string md;
        DWORD status = 0;
        uint64_t elapsed = 0;
        if (HttpGetUtf8("https://raw.githubusercontent.com/timvisee/send-instances/master/README.md", 1500, md, status, elapsed)) {
            size_t pos = 0;
            while (pos < md.size()) {
                size_t lineEnd = md.find('\n', pos);
                std::string line = (lineEnd == std::string::npos) ? md.substr(pos) : md.substr(pos, lineEnd - pos);
                pos = (lineEnd == std::string::npos) ? md.size() : (lineEnd + 1);

                size_t imgEnd = line.find('>');
                if (imgEnd == std::string::npos || line.find("<img") == std::string::npos) continue;

                size_t httpPos = line.find("https://", imgEnd);
                if (httpPos == std::string::npos) continue;
                size_t urlEnd = line.find_first_of(" \t|", httpPos);
                if (urlEnd == std::string::npos) continue;
                std::string url = line.substr(httpPos, urlEnd - httpPos);

                // Parse pipe-separated columns: url | size | time | dl | notes | country | version | uptime
                std::vector<std::string> cols;
                size_t colStart = 0;
                while (colStart <= line.size()) {
                    size_t pipe = line.find('|', colStart);
                    cols.push_back(TrimA((pipe == std::string::npos) ? line.substr(colStart) : line.substr(colStart, pipe - colStart)));
                    if (pipe == std::string::npos) break;
                    colStart = pipe + 1;
                }
                std::string country;
                if (cols.size() >= 6) {
                    // Strip non-ASCII flag emoji bytes for clean GDI rendering
                    for (char ch : cols[5]) {
                        if ((unsigned char)ch < 128) country.push_back(ch);
                    }
                    country = TrimA(country);
                }

                std::string slug;
                size_t apiMarker = line.find("api%2F");
                if (apiMarker != std::string::npos) {
                    size_t slugStart = apiMarker + 6;
                    size_t slugEnd = line.find("%2Fuptime.json", slugStart);
                    if (slugEnd != std::string::npos) {
                        slug = line.substr(slugStart, slugEnd - slugStart);
                    }
                }

                if (!slug.empty()) {
                    addInst(url, country, slug, 99.0);
                }
            }
        }
    }

    return list;
}

std::vector<SendInstance> EvaluateInstances(
    std::vector<SendInstance> candidates,
    uint64_t totalInputSize,
    int minUptimePercent,
    bool useGitHubUptime,
    const std::atomic<bool>& cancelled)
{
    std::vector<std::thread> workers;
    workers.reserve(candidates.size() * 2);

    for (size_t i = 0; i < candidates.size(); ++i) {
        SendInstance* item = &candidates[i];

        // 1. Probe /config and measure ping
        workers.emplace_back([item, &cancelled]() {
            if (cancelled.load()) return;
            std::string body;
            DWORD status = 0;
            uint64_t elapsed = 9999;
            if (HttpGetUtf8(item->url + "/config", 2200, body, status, elapsed) && status == 200) {
                item->pingMs = elapsed;
                uint64_t val = 0;
                if (ExtractJsonUint64(body, "MAX_DOWNLOADS", val) && val > 0) {
                    item->maxDownloads = (int)val;
                }
                if (ExtractJsonUint64(body, "MAX_EXPIRE_SECONDS", val) && val > 0) {
                    item->maxExpireSec = (int64_t)val;
                }
                if (ExtractJsonUint64(body, "MAX_FILE_SIZE", val) && val > 0) {
                    item->maxFileSize = val;
                }
                item->isAlive = true;
            } else {
                item->pingMs = elapsed;
            }
        });

        // 2. Fetch live uptime from GitHub status API
        if (useGitHubUptime && !item->slug.empty()) {
            workers.emplace_back([item, &cancelled]() {
                if (cancelled.load()) return;
                std::string uptimeUrl = "https://raw.githubusercontent.com/tdulcet/send-instances-status/HEAD/api/" + item->slug + "/uptime.json";
                std::string body;
                DWORD status = 0;
                uint64_t elapsed = 0;
                if (HttpGetUtf8(uptimeUrl, 1800, body, status, elapsed) && status == 200) {
                    std::string msg;
                    if (ExtractJsonString(body, "message", msg)) {
                        double up = strtod(msg.c_str(), nullptr);
                        if (up > 0.0) {
                            item->uptime = up;
                        }
                    }
                    std::string color;
                    if (ExtractJsonString(body, "color", color) && color == "red") {
                        item->uptime = 30.0;
                    }
                }
            });
        }
    }

    for (auto& th : workers) {
        if (th.joinable()) th.join();
    }

    std::vector<SendInstance> eligible;
    for (const auto& c : candidates) {
        if (c.isAlive && c.uptime >= (double)minUptimePercent) {
            if (totalInputSize == 0 || c.maxFileSize == 0 || c.maxFileSize >= totalInputSize) {
                eligible.push_back(c);
            }
        }
    }

    std::sort(eligible.begin(), eligible.end(), [](const SendInstance& a, const SendInstance& b) {
        return a.pingMs < b.pingMs;
    });

    return eligible;
}

// ============================================================================
// Progress Parsing from ffsend stderr
// ============================================================================

bool ParseFfsendProgressLine(const std::string& line, const std::string& hostName, int& outPct, std::wstring& outStatus) {
    // Example: Encrypt & Upload 583.85 KB / 5.00 MB [==>----------------] 11.40 % 1.37 MB/s 3s
    size_t start = line.find("Encrypt & Upload");
    if (start == std::string::npos) return false;
    start += 16;

    size_t slash = line.find('/', start);
    if (slash == std::string::npos) return false;
    std::string up = TrimA(line.substr(start, slash - start));

    size_t lbrack = line.find('[', slash + 1);
    if (lbrack == std::string::npos) return false;
    std::string total = TrimA(line.substr(slash + 1, lbrack - slash - 1));

    size_t rbrack = line.find(']', lbrack + 1);
    if (rbrack == std::string::npos) return false;

    size_t pctPos = line.find('%', rbrack + 1);
    if (pctPos == std::string::npos) return false;
    std::string pctStr = TrimA(line.substr(rbrack + 1, pctPos - rbrack - 1));
    double pctVal = strtod(pctStr.c_str(), nullptr);
    outPct = (int)std::min(100.0, std::max(0.0, std::round(pctVal)));

    std::string rest = TrimA(line.substr(pctPos + 1));
    std::string speed;
    std::string eta;
    if (!rest.empty()) {
        // e.g. "1.37 MB/s 3s"
        size_t sPos = rest.find("/s");
        if (sPos != std::string::npos) {
            speed = TrimA(rest.substr(0, sPos + 2));
            eta = TrimA(rest.substr(sPos + 2));
        } else {
            speed = rest;
        }
    }

    std::wstring status = Utf8ToWide(hostName) + L" \u2022 " + Utf8ToWide(up) + L" / " + Utf8ToWide(total)
        + L" (" + std::to_wstring(outPct) + L"%)";
    if (!speed.empty()) {
        status += L" \u2022 " + Utf8ToWide(speed);
    }
    if (!eta.empty()) {
        status += L" \u2022 ok. " + Utf8ToWide(eta);
    }
    outStatus = std::move(status);
    return true;
}

std::string ExtractShareUrlFromStdout(const std::string& stdoutText) {
    size_t pos = 0;
    while (pos < stdoutText.size()) {
        size_t end = stdoutText.find_first_of("\r\n", pos);
        std::string line = TrimA((end == std::string::npos) ? stdoutText.substr(pos) : stdoutText.substr(pos, end - pos));
        if (line.rfind("https://", 0) == 0 || line.rfind("http://", 0) == 0) {
            return line;
        }
        if (end == std::string::npos) break;
        pos = end + 1;
    }
    return {};
}

// ============================================================================
// Upload Dialog State & Win32 UI
// ============================================================================

struct UploadDialogState {
    std::vector<std::wstring> filePaths;
    Settings settings;
    HWND hwnd = nullptr;
    HWND hTitle = nullptr;
    HWND hStatus = nullptr;
    HWND hProgress = nullptr;
    HWND hLink = nullptr;
    HWND hCloseBtn = nullptr;
    HWND hIconCtrl = nullptr;
    HFONT hFontRegular = nullptr;
    HFONT hFontBold = nullptr;
    HICON hDialogIcon = nullptr;
    bool isMarquee = true;
    bool isError = false;
    bool isSuccess = false;
    std::atomic<bool> cancelled{false};
    std::mutex procMutex;
    HANDLE hUploadProc = nullptr;
    std::thread workerThread;
};

void PostStatus(HWND hwnd, const std::wstring& text, bool isError = false, bool isSuccess = false) {
    if (!hwnd || !IsWindow(hwnd)) return;
    auto* msg = new std::wstring(text);
    PostMessageW(hwnd, WM_APP_UPDATE_STATUS, (WPARAM)((isError ? 1 : 0) | (isSuccess ? 2 : 0)), (LPARAM)msg);
}

void PostTitle(HWND hwnd, const std::wstring& text) {
    if (!hwnd || !IsWindow(hwnd)) return;
    auto* msg = new std::wstring(text);
    PostMessageW(hwnd, WM_APP_UPDATE_TITLE, 0, (LPARAM)msg);
}

void PostProgress(HWND hwnd, int pct, bool marquee) {
    if (!hwnd || !IsWindow(hwnd)) return;
    PostMessageW(hwnd, WM_APP_UPDATE_PROGRESS, (WPARAM)pct, (LPARAM)(marquee ? 1 : 0));
}

struct DonePayload {
    bool success = false;
    std::wstring statusText;
    std::wstring linkOrError;
};

void PostDone(HWND hwnd, bool success, const std::wstring& statusText, const std::wstring& linkOrError) {
    if (!hwnd || !IsWindow(hwnd)) return;
    auto* p = new DonePayload{success, statusText, linkOrError};
    PostMessageW(hwnd, WM_APP_UPLOAD_DONE, 0, (LPARAM)p);
}

void RunUploadWorker(UploadDialogState* st) {
    std::wstring tempZipPath;
    HWND hwnd = st->hwnd;

    auto cleanupTemp = [&]() {
        if (!tempZipPath.empty()) {
            DeleteFileW(tempZipPath.c_str());
            tempZipPath.clear();
        }
    };

    try {
        std::wstring ffsendExe = ResolveFfsendPath(st->settings);
        if (!IsFileW(ffsendExe)) {
            PostDone(hwnd, false, L"Nie znaleziono pliku ffsend.exe", L"Ustaw poprawn\u0105 \u015bcie\u017ck\u0119 do ffsend.exe w ustawieniach moda Windhawk.");
            return;
        }

        uint64_t totalInputSize = CalculateTotalInputSize(st->filePaths);

        PostStatus(hwnd, st->settings.useGitHubDiscovery
            ? L"Sprawdzanie serwer\u00f3w z GitHub (uptime i ping)..."
            : L"Sprawdzanie po\u0142\u0105czenia i pingu serwer\u00f3w Send...");

        auto candidates = DiscoverInstances(st->settings.useGitHubDiscovery);
        if (st->cancelled.load()) return;

        auto eligible = EvaluateInstances(candidates, totalInputSize, st->settings.minUptimePercent, st->settings.useGitHubDiscovery, st->cancelled);
        if (st->cancelled.load()) return;

        if (eligible.empty()) {
            uint64_t maxLimit = 0;
            bool anyAlive = false;
            for (const auto& c : candidates) {
                if (c.isAlive) {
                    anyAlive = true;
                    if (c.maxFileSize > maxLimit) maxLimit = c.maxFileSize;
                }
            }
            if (anyAlive && maxLimit > 0 && totalInputSize > maxLimit) {
                std::wstring err = L"Rozmiar (" + FormatBytesW(totalInputSize) + L") przekracza limit najwi\u0119kszego serwera (" + FormatBytesW(maxLimit) + L").";
                PostDone(hwnd, false, L"Plik jest za du\u017cy", err);
            } else {
                PostDone(hwnd, false, L"Brak po\u0142\u0105czenia z serwerami Send", L"Sprawd\u017a po\u0142\u0105czenie z internetem lub spr\u00f3buj ponownie.");
            }
            return;
        }

        const SendInstance& best = eligible[0];
        std::wstring targetFileToUpload;
        bool needZip = (st->filePaths.size() > 1) || (st->filePaths.size() == 1 && IsDirectoryW(st->filePaths[0]));

        if (needZip) {
            wchar_t statusBuf[256];
            swprintf_s(statusBuf, L"%s (ping: %llu ms \u2022 Uptime: %.1f%%) \u2022 Pakowanie ZIP...",
                Utf8ToWide(best.host).c_str(), (unsigned long long)best.pingMs, best.uptime);
            PostStatus(hwnd, statusBuf);

            std::wstring zipName;
            if (st->filePaths.size() == 1) {
                zipName = GetFileNameW(st->filePaths[0]) + L".zip";
            } else {
                zipName = GetFileNameWithoutExtW(st->filePaths[0]) + L"_paczka.zip";
            }

            wchar_t tempDir[MAX_PATH] = {};
            GetTempPathW(MAX_PATH, tempDir);
            tempZipPath = std::wstring(tempDir) + zipName;
            DeleteFileW(tempZipPath.c_str());

            StoreZipWriter zip;
            if (!zip.Open(tempZipPath)) {
                PostDone(hwnd, false, L"B\u0142\u0105d tworzenia archiwum ZIP", L"Nie uda\u0142o si\u0119 utworzy\u0107 pliku tymczasowego: " + tempZipPath);
                return;
            }

            bool zipOk = true;
            for (const auto& item : st->filePaths) {
                if (st->cancelled.load()) {
                    zipOk = false;
                    break;
                }
                if (IsFileW(item)) {
                    if (!zip.AddFile(item, WideToUtf8(GetFileNameW(item)), st->cancelled)) {
                        zipOk = false;
                        break;
                    }
                } else if (IsDirectoryW(item)) {
                    std::string rootName = WideToUtf8(GetFileNameW(item));
                    if (!zip.AddFolderRecursive(item, rootName, st->cancelled)) {
                        zipOk = false;
                        break;
                    }
                }
            }

            if (!zipOk || !zip.Finalize()) {
                cleanupTemp();
                if (!st->cancelled.load()) {
                    PostDone(hwnd, false, L"B\u0142\u0105d pakowania ZIP", L"Nie uda\u0142o si\u0119 spakowa\u0107 zaznaczonych plik\u00f3w.");
                }
                return;
            }

            targetFileToUpload = tempZipPath;
            PostTitle(hwnd, zipName);
        } else {
            targetFileToUpload = st->filePaths[0];
        }

        if (st->cancelled.load()) {
            cleanupTemp();
            return;
        }

        // Upload with automatic fallback
        bool uploaded = false;
        std::wstring finalHostW;
        std::wstring shareUrlW;
        std::wstring lastErrorW;
        DWORD lastExitCode = (DWORD)-1;

        for (size_t i = 0; i < eligible.size(); ++i) {
            if (st->cancelled.load()) {
                cleanupTemp();
                return;
            }

            const SendInstance& cur = eligible[i];
            finalHostW = Utf8ToWide(cur.host);

            wchar_t statusBuf[256];
            if (i > 0) {
                swprintf_s(statusBuf, L"Zapasowy: %s (%llu ms \u2022 Uptime: %.1f%%) \u2022 Wysy\u0142anie...",
                    finalHostW.c_str(), (unsigned long long)cur.pingMs, cur.uptime);
            } else if (!cur.country.empty()) {
                swprintf_s(statusBuf, L"%s (%llu ms \u2022 %s) \u2022 Szyfrowanie i wysy\u0142anie...",
                    finalHostW.c_str(), (unsigned long long)cur.pingMs, Utf8ToWide(cur.country).c_str());
            } else {
                swprintf_s(statusBuf, L"%s (%llu ms) \u2022 Szyfrowanie i wysy\u0142anie...",
                    finalHostW.c_str(), (unsigned long long)cur.pingMs);
            }
            PostStatus(hwnd, statusBuf);
            PostProgress(hwnd, 0, true);

            int effectiveDownloads = std::min(st->settings.downloadLimit, cur.maxDownloads > 0 ? cur.maxDownloads : st->settings.downloadLimit);
            if (effectiveDownloads < 1) effectiveDownloads = 1;

            int64_t desiredExpireSec = (int64_t)st->settings.expiryDays * 86400LL;
            int64_t effectiveExpireSec = (cur.maxExpireSec > 0 && cur.maxExpireSec < desiredExpireSec)
                ? cur.maxExpireSec
                : desiredExpireSec;
            std::wstring expireParam = (effectiveExpireSec >= 86400)
                ? (std::to_wstring(effectiveExpireSec / 86400) + L"d")
                : (std::to_wstring(std::max<int64_t>(1, effectiveExpireSec / 3600)) + L"h");

            std::wstring cmdLine = L"\"" + ffsendExe + L"\" upload --host \"" + Utf8ToWide(cur.url)
                + L"\" -f -d " + std::to_wstring(effectiveDownloads)
                + L" -e " + expireParam
                + L" -c -y \"" + targetFileToUpload + L"\"";

            SECURITY_ATTRIBUTES sa = {};
            sa.nLength = sizeof(sa);
            sa.bInheritHandle = TRUE;

            HANDLE hOutRead = nullptr, hOutWrite = nullptr;
            HANDLE hErrRead = nullptr, hErrWrite = nullptr;
            CreatePipe(&hOutRead, &hOutWrite, &sa, 0);
            CreatePipe(&hErrRead, &hErrWrite, &sa, 0);
            SetHandleInformation(hOutRead, HANDLE_FLAG_INHERIT, 0);
            SetHandleInformation(hErrRead, HANDLE_FLAG_INHERIT, 0);

            STARTUPINFOW si = {};
            si.cb = sizeof(si);
            si.dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW;
            si.wShowWindow = SW_HIDE;
            si.hStdOutput = hOutWrite;
            si.hStdError = hErrWrite;
            si.hStdInput = nullptr;

            PROCESS_INFORMATION pi = {};
            std::vector<wchar_t> cmdBuf(cmdLine.begin(), cmdLine.end());
            cmdBuf.push_back(L'\0');

            BOOL started = CreateProcessW(nullptr, cmdBuf.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi);
            CloseHandle(hOutWrite);
            CloseHandle(hErrWrite);

            if (!started) {
                CloseHandle(hOutRead);
                CloseHandle(hErrRead);
                lastErrorW = L"Nie uda\u0142o si\u0119 uruchomi\u0107 ffsend.exe";
                break;
            }

            {
                std::lock_guard<std::mutex> lock(st->procMutex);
                st->hUploadProc = pi.hProcess;
            }

            std::string stdoutAll;
            std::string stderrAll;

            // Read stdout in a side thread
            std::thread outReader([&]() {
                char buf[2048];
                DWORD rd = 0;
                while (ReadFile(hOutRead, buf, sizeof(buf), &rd, nullptr) && rd > 0) {
                    stdoutAll.append(buf, rd);
                }
            });

            // Read stderr in real time for progress updates
            std::string lineBuf;
            char errBuf[512];
            DWORD rd = 0;
            while (ReadFile(hErrRead, errBuf, sizeof(errBuf), &rd, nullptr) && rd > 0) {
                for (DWORD k = 0; k < rd; ++k) {
                    char ch = errBuf[k];
                    if (ch == '\r' || ch == '\n') {
                        if (!lineBuf.empty()) {
                            stderrAll += lineBuf + "\n";
                            int pct = 0;
                            std::wstring progText;
                            if (ParseFfsendProgressLine(lineBuf, cur.host, pct, progText)) {
                                PostProgress(hwnd, pct, false);
                                PostStatus(hwnd, progText);
                            }
                            lineBuf.clear();
                        }
                    } else {
                        lineBuf.push_back(ch);
                    }
                }
            }
            if (!lineBuf.empty()) {
                stderrAll += lineBuf + "\n";
                int pct = 0;
                std::wstring progText;
                if (ParseFfsendProgressLine(lineBuf, cur.host, pct, progText)) {
                    PostProgress(hwnd, pct, false);
                    PostStatus(hwnd, progText);
                }
            }

            WaitForSingleObject(pi.hProcess, INFINITE);
            if (outReader.joinable()) outReader.join();

            DWORD exitCode = (DWORD)-1;
            GetExitCodeProcess(pi.hProcess, &exitCode);
            lastExitCode = exitCode;

            {
                std::lock_guard<std::mutex> lock(st->procMutex);
                st->hUploadProc = nullptr;
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            CloseHandle(hOutRead);
            CloseHandle(hErrRead);

            if (st->cancelled.load()) {
                cleanupTemp();
                return;
            }

            std::string extracted = ExtractShareUrlFromStdout(stdoutAll);
            if (exitCode == 0 && !extracted.empty()) {
                shareUrlW = Utf8ToWide(extracted);
                uploaded = true;
                break;
            }

            lastErrorW = Utf8ToWide(TrimA(stderrAll.empty() ? stdoutAll : stderrAll));
            if (lastErrorW.empty()) {
                lastErrorW = L"Kod b\u0142\u0119du: " + std::to_wstring(exitCode);
            }

            if (i + 1 < eligible.size()) {
                wchar_t fbBuf[256];
                swprintf_s(fbBuf, L"B\u0142\u0105d na %s! Prze\u0142\u0105czanie na: %s (%llu ms)...",
                    finalHostW.c_str(), Utf8ToWide(eligible[i + 1].host).c_str(), (unsigned long long)eligible[i + 1].pingMs);
                PostStatus(hwnd, fbBuf);
                Sleep(500);
            }
        }

        cleanupTemp();

        if (uploaded) {
            CopyTextToClipboardW(hwnd, shareUrlW);
            PostDone(hwnd, true, L"\u2713 Wys\u0142ano na " + finalHostW + L"! Link skopiowany do schowka.", shareUrlW);
        } else {
            PostDone(hwnd, false, L"B\u0142\u0105d wysy\u0142ania (kod " + std::to_wstring(lastExitCode) + L")", lastErrorW);
        }
    } catch (...) {
        cleanupTemp();
        PostDone(hwnd, false, L"Wyst\u0105pi\u0142 nieoczekiwany b\u0142\u0105d", L"Sprawd\u017a po\u0142\u0105czenie i konfiguracj\u0119 ffsend.exe.");
    }
}

LRESULT CALLBACK UploadDialogProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    auto* st = (UploadDialogState*)GetWindowLongPtrW(hwnd, GWLP_USERDATA);

    switch (msg) {
        case WM_NCCREATE: {
            auto* cs = (CREATESTRUCTW*)lParam;
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, (LONG_PTR)cs->lpCreateParams);
            return TRUE;
        }
        case WM_CREATE: {
            st = (UploadDialogState*)((CREATESTRUCTW*)lParam)->lpCreateParams;
            st->hwnd = hwnd;

            st->hFontRegular = CreateFontW(-12, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
            st->hFontBold = CreateFontW(-14, 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");

            st->hDialogIcon = LoadAppIcon(st->settings, 32);
            if (st->hDialogIcon) {
                SendMessageW(hwnd, WM_SETICON, ICON_BIG, (LPARAM)st->hDialogIcon);
                SendMessageW(hwnd, WM_SETICON, ICON_SMALL, (LPARAM)st->hDialogIcon);
            }

            st->hIconCtrl = CreateWindowExW(0, L"STATIC", nullptr, WS_CHILD | WS_VISIBLE | SS_ICON | SS_REALSIZECONTROL,
                16, 16, 36, 36, hwnd, (HMENU)kCtrlIcon, nullptr, nullptr);
            if (st->hDialogIcon) {
                SendMessageW(st->hIconCtrl, STM_SETICON, (WPARAM)st->hDialogIcon, 0);
            }

            std::wstring titleText;
            if (st->filePaths.empty()) {
                titleText = L"Nie wybrano pliku";
            } else if (st->filePaths.size() == 1) {
                titleText = IsDirectoryW(st->filePaths[0]) ? (GetFileNameW(st->filePaths[0]) + L".zip") : GetFileNameW(st->filePaths[0]);
            } else {
                titleText = GetFileNameWithoutExtW(st->filePaths[0]) + L"_paczka.zip";
            }

            st->hTitle = CreateWindowExW(0, L"STATIC", titleText.c_str(), WS_CHILD | WS_VISIBLE | SS_ENDELLIPSIS,
                62, 14, 422, 22, hwnd, (HMENU)kCtrlTitle, nullptr, nullptr);
            SendMessageW(st->hTitle, WM_SETFONT, (WPARAM)st->hFontBold, TRUE);

            st->hStatus = CreateWindowExW(0, L"STATIC", L"Wyszukiwanie serwer\u00f3w Send...", WS_CHILD | WS_VISIBLE | SS_ENDELLIPSIS,
                62, 38, 422, 20, hwnd, (HMENU)kCtrlStatus, nullptr, nullptr);
            SendMessageW(st->hStatus, WM_SETFONT, (WPARAM)st->hFontRegular, TRUE);

            st->hProgress = CreateWindowExW(0, PROGRESS_CLASSW, nullptr, WS_CHILD | WS_VISIBLE | PBS_MARQUEE,
                16, 70, 468, 22, hwnd, (HMENU)kCtrlProgress, nullptr, nullptr);
            SendMessageW(st->hProgress, PBM_SETRANGE, 0, MAKELPARAM(0, 100));
            SendMessageW(st->hProgress, PBM_SETMARQUEE, TRUE, 30);

            st->hLink = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"", WS_CHILD | ES_AUTOHSCROLL | ES_READONLY,
                16, 70, 468, 23, hwnd, (HMENU)kCtrlLink, nullptr, nullptr);
            SendMessageW(st->hLink, WM_SETFONT, (WPARAM)st->hFontRegular, TRUE);

            st->hCloseBtn = CreateWindowExW(0, L"BUTTON", L"Anuluj", WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON | WS_TABSTOP,
                394, 114, 90, 30, hwnd, (HMENU)kCtrlCloseBtn, nullptr, nullptr);
            SendMessageW(st->hCloseBtn, WM_SETFONT, (WPARAM)st->hFontRegular, TRUE);

            st->workerThread = std::thread(RunUploadWorker, st);
            return 0;
        }
        case WM_CTLCOLORSTATIC: {
            if (st) {
                HDC hdc = (HDC)wParam;
                HWND hCtrl = (HWND)lParam;
                SetBkMode(hdc, TRANSPARENT);
                if (hCtrl == st->hStatus) {
                    if (st->isError) {
                        SetTextColor(hdc, RGB(200, 30, 30));
                    } else if (st->isSuccess) {
                        SetTextColor(hdc, RGB(0, 140, 60));
                    } else {
                        SetTextColor(hdc, RGB(90, 90, 90));
                    }
                } else {
                    SetTextColor(hdc, RGB(25, 25, 25));
                }
                return (LRESULT)GetSysColorBrush(COLOR_WINDOW);
            }
            break;
        }
        case WM_APP_UPDATE_TITLE: {
            std::wstring* s = (std::wstring*)lParam;
            if (s) {
                if (st && st->hTitle) SetWindowTextW(st->hTitle, s->c_str());
                delete s;
            }
            return 0;
        }
        case WM_APP_UPDATE_STATUS: {
            std::wstring* s = (std::wstring*)lParam;
            if (s) {
                if (st && st->hStatus) {
                    st->isError = (wParam & 1) != 0;
                    st->isSuccess = (wParam & 2) != 0;
                    SetWindowTextW(st->hStatus, s->c_str());
                    InvalidateRect(st->hStatus, nullptr, TRUE);
                }
                delete s;
            }
            return 0;
        }
        case WM_APP_UPDATE_PROGRESS: {
            if (st && st->hProgress) {
                bool wantMarquee = (lParam != 0);
                if (wantMarquee != st->isMarquee) {
                    LONG_PTR style = GetWindowLongPtrW(st->hProgress, GWL_STYLE);
                    if (wantMarquee) {
                        style |= PBS_MARQUEE;
                        SetWindowLongPtrW(st->hProgress, GWL_STYLE, style);
                        SendMessageW(st->hProgress, PBM_SETMARQUEE, TRUE, 30);
                    } else {
                        SendMessageW(st->hProgress, PBM_SETMARQUEE, FALSE, 0);
                        style &= ~PBS_MARQUEE;
                        SetWindowLongPtrW(st->hProgress, GWL_STYLE, style);
                    }
                    st->isMarquee = wantMarquee;
                }
                if (!wantMarquee) {
                    SendMessageW(st->hProgress, PBM_SETPOS, wParam, 0);
                }
            }
            return 0;
        }
        case WM_APP_UPLOAD_DONE: {
            DonePayload* p = (DonePayload*)lParam;
            if (p && st) {
                st->isSuccess = p->success;
                st->isError = !p->success;
                SetWindowTextW(st->hStatus, p->statusText.c_str());
                InvalidateRect(st->hStatus, nullptr, TRUE);

                ShowWindow(st->hProgress, SW_HIDE);
                SetWindowTextW(st->hLink, p->linkOrError.c_str());
                ShowWindow(st->hLink, SW_SHOW);
                SetWindowTextW(st->hCloseBtn, L"Zamknij");

                if (p->success && st->settings.autoCloseMs > 0) {
                    SetTimer(hwnd, kAutoCloseTimerId, (UINT)st->settings.autoCloseMs, nullptr);
                }
            }
            delete p;
            return 0;
        }
        case WM_TIMER: {
            if (wParam == kAutoCloseTimerId) {
                KillTimer(hwnd, kAutoCloseTimerId);
                DestroyWindow(hwnd);
                return 0;
            }
            break;
        }
        case WM_COMMAND: {
            if (LOWORD(wParam) == kCtrlCloseBtn) {
                DestroyWindow(hwnd);
                return 0;
            }
            break;
        }
        case WM_KEYDOWN: {
            if (wParam == VK_ESCAPE || wParam == VK_RETURN) {
                DestroyWindow(hwnd);
                return 0;
            }
            break;
        }
        case WM_CLOSE: {
            DestroyWindow(hwnd);
            return 0;
        }
        case WM_DESTROY: {
            if (st) {
                st->cancelled.store(true);
                {
                    std::lock_guard<std::mutex> lock(st->procMutex);
                    if (st->hUploadProc) {
                        TerminateProcess(st->hUploadProc, 1);
                    }
                }
                if (st->workerThread.joinable()) {
                    st->workerThread.join();
                }
                if (st->hFontRegular) { DeleteObject(st->hFontRegular); st->hFontRegular = nullptr; }
                if (st->hFontBold) { DeleteObject(st->hFontBold); st->hFontBold = nullptr; }
                if (st->hDialogIcon) { DestroyIcon(st->hDialogIcon); st->hDialogIcon = nullptr; }
            }
            PostQuitMessage(0);
            return 0;
        }
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

std::once_flag g_wndClassFlag;
const wchar_t* kDialogClassName = L"WhFfsendUploadDialog";

void LaunchUploadDialogAsync(std::vector<std::wstring> paths, Settings settings) {
    if (paths.empty()) return;

    std::thread([paths = std::move(paths), settings = std::move(settings)]() mutable {
        INITCOMMONCONTROLSEX icc = {sizeof(icc), ICC_PROGRESS_CLASS};
        InitCommonControlsEx(&icc);

        std::call_once(g_wndClassFlag, []() {
            WNDCLASSEXW wc = {};
            wc.cbSize = sizeof(wc);
            wc.lpfnWndProc = UploadDialogProc;
            wc.hInstance = GetModuleHandleW(nullptr);
            wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
            wc.hbrBackground = GetSysColorBrush(COLOR_WINDOW);
            wc.lpszClassName = kDialogClassName;
            RegisterClassExW(&wc);
        });

        auto* st = new UploadDialogState();
        st->filePaths = std::move(paths);
        st->settings = std::move(settings);

        RECT rc = {0, 0, 500, 160};
        DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU;
        AdjustWindowRectEx(&rc, style, FALSE, 0);
        int w = rc.right - rc.left;
        int h = rc.bottom - rc.top;
        int x = (GetSystemMetrics(SM_CXSCREEN) - w) / 2;
        int y = (GetSystemMetrics(SM_CYSCREEN) - h) / 2;

        HWND hwnd = CreateWindowExW(
            WS_EX_APPWINDOW | WS_EX_DLGMODALFRAME,
            kDialogClassName,
            L"Send (ffsend)",
            style,
            x, y, w, h,
            nullptr, nullptr, GetModuleHandleW(nullptr), st);

        if (hwnd) {
            ShowWindow(hwnd, SW_SHOW);
            UpdateWindow(hwnd);
            SetForegroundWindow(hwnd);

            MSG msg;
            while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
                if (msg.message == WM_KEYDOWN && (msg.wParam == VK_ESCAPE || msg.wParam == VK_RETURN)) {
                    PostMessageW(hwnd, WM_CLOSE, 0, 0);
                    continue;
                }
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }

        delete st;
    }).detach();
}

// ============================================================================
// Explorer Context Menu Hooking
// ============================================================================

struct MenuContextData {
    bool isBackground = false;
    std::vector<std::wstring> allPaths;
    UINT cmdOffsetSend = (UINT)-1;
};

std::mutex g_menuMapMutex;
std::unordered_map<IContextMenu*, MenuContextData> g_menuDataMap;
std::mutex g_vtableHookMutex;

void ExtractPathsFromShell(
    IShellFolder* psf,
    PCIDLIST_ABSOLUTE pidlFolder,
    UINT cidl,
    PCUITEMID_CHILD_ARRAY apidl,
    MenuContextData& data)
{
    data.isBackground = (cidl == 0 || !apidl);
    if (data.isBackground || !psf) {
        return;
    }

    for (UINT i = 0; i < cidl; ++i) {
        if (!apidl[i]) continue;
        PIDLIST_ABSOLUTE fullPidl = pidlFolder ? ILCombine(pidlFolder, apidl[i]) : nullptr;
        if (fullPidl) {
            wchar_t pathBuf[MAX_PATH * 2] = {};
            if (SHGetPathFromIDListW(fullPidl, pathBuf) && pathBuf[0] != L'\0') {
                data.allPaths.push_back(pathBuf);
            }
            CoTaskMemFree(fullPidl);
        } else {
            STRRET str = {};
            if (SUCCEEDED(psf->GetDisplayNameOf(apidl[i], SHGDN_FORPARSING, &str))) {
                LPWSTR psz = nullptr;
                if (SUCCEEDED(StrRetToStrW(&str, apidl[i], &psz)) && psz) {
                    if (psz[0] != L'\0' && !PathIsURLW(psz) && psz[0] != L':') {
                        data.allPaths.push_back(psz);
                    }
                    CoTaskMemFree(psz);
                }
            }
        }
    }
}

UINT FindInsertPosition(HMENU hmenu, UINT defaultPos) {
    int count = GetMenuItemCount(hmenu);
    if (count <= 0) return defaultPos;

    // Place cleanly right before "Send to" / "Wyślij do" or near 7-Zip
    for (int i = 0; i < count; ++i) {
        wchar_t text[256] = {};
        MENUITEMINFOW mii = {};
        mii.cbSize = sizeof(mii);
        mii.fMask = MIIM_STRING | MIIM_FTYPE | MIIM_SUBMENU;
        mii.dwTypeData = text;
        mii.cch = ARRAYSIZE(text);
        if (!GetMenuItemInfoW(hmenu, i, TRUE, &mii)) continue;
        if (mii.fType & MFT_SEPARATOR) continue;

        std::wstring lower = ToLowerW(text);
        if (lower.find(L"wy\u015blij do") != std::wstring::npos ||
            lower.find(L"send to") != std::wstring::npos) {
            return (UINT)i;
        }
    }
    return defaultPos;
}

using QueryContextMenu_t = HRESULT(STDMETHODCALLTYPE*)(
    IContextMenu* This, HMENU hmenu, UINT indexMenu, UINT idCmdFirst, UINT idCmdLast, UINT uFlags);
using InvokeCommand_t = HRESULT(STDMETHODCALLTYPE*)(
    IContextMenu* This, CMINVOKECOMMANDINFO* pici);
using GetCommandString_t = HRESULT(STDMETHODCALLTYPE*)(
    IContextMenu* This, UINT_PTR idCmd, UINT uType, UINT* pReserved, CHAR* pszName, UINT cchMax);

HRESULT Common_QueryContextMenu(
    QueryContextMenu_t origFn,
    IContextMenu* This,
    HMENU hmenu,
    UINT indexMenu,
    UINT idCmdFirst,
    UINT idCmdLast,
    UINT uFlags)
{
    HRESULT hr = origFn(This, hmenu, indexMenu, idCmdFirst, idCmdLast, uFlags);
    if (FAILED(hr) || !hmenu) return hr;
    if (uFlags & (CMF_DEFAULTONLY | CMF_VERBSONLY)) return hr;

    USHORT nextOffset = (USHORT)HRESULT_CODE(hr);
    UINT nextId = idCmdFirst + nextOffset;
    if (nextId >= idCmdLast) return hr;

    Settings settings = GetSettingsCopy();
    bool inserted = false;

    {
        std::lock_guard<std::mutex> lock(g_menuMapMutex);
        auto it = g_menuDataMap.find(This);
        if (it != g_menuDataMap.end() && !it->second.isBackground && !it->second.allPaths.empty()) {
            it->second.cmdOffsetSend = (UINT)-1;

            // Avoid duplicate insertion
            int count = GetMenuItemCount(hmenu);
            bool alreadyPresent = false;
            for (int i = 0; i < count; ++i) {
                MENUITEMINFOW chk = {};
                chk.cbSize = sizeof(chk);
                chk.fMask = MIIM_DATA;
                if (GetMenuItemInfoW(hmenu, i, TRUE, &chk) && chk.dwItemData == kWhSendMenuTag) {
                    alreadyPresent = true;
                    break;
                }
            }

            if (!alreadyPresent) {
                UINT insertPos = FindInsertPosition(hmenu, indexMenu);
                HBITMAP hbmp = GetMenuIconBitmap(settings);

                MENUITEMINFOW mii = {};
                mii.cbSize = sizeof(mii);
                mii.fMask = MIIM_ID | MIIM_STRING | MIIM_DATA | MIIM_STATE | (hbmp ? MIIM_BITMAP : 0);
                mii.wID = nextId;
                mii.dwTypeData = (LPWSTR)settings.menuText.c_str();
                mii.dwItemData = kWhSendMenuTag;
                mii.fState = MFS_ENABLED;
                mii.hbmpItem = hbmp;

                if (InsertMenuItemW(hmenu, insertPos, TRUE, &mii)) {
                    it->second.cmdOffsetSend = nextOffset;
                    nextOffset++;
                    inserted = true;
                }
            }
        }
    }

    return inserted ? MAKE_HRESULT(SEVERITY_SUCCESS, 0, nextOffset) : hr;
}

HRESULT Common_InvokeCommand(
    InvokeCommand_t origFn,
    IContextMenu* This,
    CMINVOKECOMMANDINFO* pici)
{
    if (pici && IS_INTRESOURCE(pici->lpVerb)) {
        UINT cmdOffset = (UINT)(ULONG_PTR)pici->lpVerb;
        MenuContextData dataCopy;
        bool matched = false;

        {
            std::lock_guard<std::mutex> lock(g_menuMapMutex);
            auto it = g_menuDataMap.find(This);
            if (it != g_menuDataMap.end() && it->second.cmdOffsetSend == cmdOffset) {
                dataCopy = it->second;
                matched = true;
            }
        }

        if (matched && !dataCopy.allPaths.empty()) {
            LaunchUploadDialogAsync(std::move(dataCopy.allPaths), GetSettingsCopy());
            return S_OK;
        }
    }

    return origFn(This, pici);
}

HRESULT Common_GetCommandString(
    GetCommandString_t origFn,
    IContextMenu* This,
    UINT_PTR idCmd,
    UINT uType,
    UINT* pReserved,
    CHAR* pszName,
    UINT cchMax)
{
    if (pszName && cchMax > 0) {
        bool matched = false;
        {
            std::lock_guard<std::mutex> lock(g_menuMapMutex);
            auto it = g_menuDataMap.find(This);
            if (it != g_menuDataMap.end() && it->second.cmdOffsetSend == idCmd) {
                matched = true;
            }
        }

        if (matched) {
            if (uType == GCS_VERBW || uType == GCS_HELPTEXTW) {
                lstrcpynW((LPWSTR)pszName, L"wh_ffsend_upload", (int)cchMax);
                return S_OK;
            }
            if (uType == GCS_VERBA || uType == GCS_HELPTEXTA) {
                lstrcpynA(pszName, "wh_ffsend_upload", (int)cchMax);
                return S_OK;
            }
            if (uType == GCS_VALIDATEW || uType == GCS_VALIDATEA) {
                return S_OK;
            }
        }
    }

    return origFn(This, idCmd, uType, pReserved, pszName, cchMax);
}

template <int Slot>
struct VtableHookSlot {
    inline static void* vtablePtr = nullptr;
    inline static QueryContextMenu_t origQuery = nullptr;
    inline static InvokeCommand_t origInvoke = nullptr;
    inline static GetCommandString_t origGetStr = nullptr;

    static HRESULT STDMETHODCALLTYPE HookQuery(
        IContextMenu* This, HMENU hmenu, UINT indexMenu, UINT idCmdFirst, UINT idCmdLast, UINT uFlags) {
        return Common_QueryContextMenu(origQuery, This, hmenu, indexMenu, idCmdFirst, idCmdLast, uFlags);
    }

    static HRESULT STDMETHODCALLTYPE HookInvoke(IContextMenu* This, CMINVOKECOMMANDINFO* pici) {
        return Common_InvokeCommand(origInvoke, This, pici);
    }

    static HRESULT STDMETHODCALLTYPE HookGetStr(
        IContextMenu* This, UINT_PTR idCmd, UINT uType, UINT* pReserved, CHAR* pszName, UINT cchMax) {
        return Common_GetCommandString(origGetStr, This, idCmd, uType, pReserved, pszName, cchMax);
    }

    static bool TryInstall(void** vtable) {
        if (vtablePtr != nullptr) {
            return vtablePtr == (void*)vtable;
        }
        vtablePtr = (void*)vtable;
        Wh_SetFunctionHook(vtable[3], (void*)HookQuery, (void**)&origQuery);
        Wh_SetFunctionHook(vtable[4], (void*)HookInvoke, (void**)&origInvoke);
        Wh_SetFunctionHook(vtable[5], (void*)HookGetStr, (void**)&origGetStr);
        Wh_ApplyHookOperations();
        return true;
    }
};

void EnsureVtableHooked(IUnknown* pUnk) {
    if (!pUnk) return;
    IContextMenu* pcm = nullptr;
    if (FAILED(pUnk->QueryInterface(IID_PPV_ARGS(&pcm))) || !pcm) return;
    void** vtable = *(void***)pcm;
    pcm->Release();

    std::lock_guard<std::mutex> lock(g_vtableHookMutex);
    if (VtableHookSlot<0>::TryInstall(vtable)) return;
    if (VtableHookSlot<1>::TryInstall(vtable)) return;
    if (VtableHookSlot<2>::TryInstall(vtable)) return;
    if (VtableHookSlot<3>::TryInstall(vtable)) return;
}

void RegisterMenuContext(
    IUnknown* pUnk,
    IShellFolder* psf,
    PCIDLIST_ABSOLUTE pidlFolder,
    UINT cidl,
    PCUITEMID_CHILD_ARRAY apidl)
{
    if (!pUnk) return;
    EnsureVtableHooked(pUnk);

    IContextMenu* pcm = nullptr;
    if (FAILED(pUnk->QueryInterface(IID_PPV_ARGS(&pcm))) || !pcm) return;

    MenuContextData data;
    ExtractPathsFromShell(psf, pidlFolder, cidl, apidl, data);

    {
        std::lock_guard<std::mutex> lock(g_menuMapMutex);
        if (g_menuDataMap.size() > 128) {
            g_menuDataMap.clear();
        }
        g_menuDataMap[pcm] = std::move(data);
    }
    pcm->Release();
}

using SHCreateDefaultContextMenu_t = HRESULT(WINAPI*)(const DEFCONTEXTMENU* pdcm, REFIID riid, void** ppv);
SHCreateDefaultContextMenu_t SHCreateDefaultContextMenu_Original = nullptr;
SHCreateDefaultContextMenu_t Storage_SHCreateDefaultContextMenu_Original = nullptr;

HRESULT WINAPI SHCreateDefaultContextMenu_Hook(const DEFCONTEXTMENU* pdcm, REFIID riid, void** ppv) {
    HRESULT hr = SHCreateDefaultContextMenu_Original(pdcm, riid, ppv);
    if (SUCCEEDED(hr) && ppv && *ppv && pdcm) {
        RegisterMenuContext((IUnknown*)*ppv, pdcm->psf, pdcm->pidlFolder, pdcm->cidl, pdcm->apidl);
    }
    return hr;
}

HRESULT WINAPI Storage_SHCreateDefaultContextMenu_Hook(const DEFCONTEXTMENU* pdcm, REFIID riid, void** ppv) {
    HRESULT hr = Storage_SHCreateDefaultContextMenu_Original(pdcm, riid, ppv);
    if (SUCCEEDED(hr) && ppv && *ppv && pdcm) {
        RegisterMenuContext((IUnknown*)*ppv, pdcm->psf, pdcm->pidlFolder, pdcm->cidl, pdcm->apidl);
    }
    return hr;
}

using CDefFolderMenu_Create2_t = HRESULT(WINAPI*)(
    PCIDLIST_ABSOLUTE pidlFolder, HWND hwnd, UINT cidl, PCUITEMID_CHILD_ARRAY apidl,
    IShellFolder* psf, LPFNDFMCALLBACK pfn, UINT nKeys, const HKEY* ahkeys, IContextMenu** ppcm);
CDefFolderMenu_Create2_t CDefFolderMenu_Create2_Original = nullptr;
CDefFolderMenu_Create2_t Storage_CDefFolderMenu_Create2_Original = nullptr;

HRESULT WINAPI CDefFolderMenu_Create2_Hook(
    PCIDLIST_ABSOLUTE pidlFolder, HWND hwnd, UINT cidl, PCUITEMID_CHILD_ARRAY apidl,
    IShellFolder* psf, LPFNDFMCALLBACK pfn, UINT nKeys, const HKEY* ahkeys, IContextMenu** ppcm)
{
    HRESULT hr = CDefFolderMenu_Create2_Original(pidlFolder, hwnd, cidl, apidl, psf, pfn, nKeys, ahkeys, ppcm);
    if (SUCCEEDED(hr) && ppcm && *ppcm) {
        RegisterMenuContext(*ppcm, psf, pidlFolder, cidl, apidl);
    }
    return hr;
}

HRESULT WINAPI Storage_CDefFolderMenu_Create2_Hook(
    PCIDLIST_ABSOLUTE pidlFolder, HWND hwnd, UINT cidl, PCUITEMID_CHILD_ARRAY apidl,
    IShellFolder* psf, LPFNDFMCALLBACK pfn, UINT nKeys, const HKEY* ahkeys, IContextMenu** ppcm)
{
    HRESULT hr = Storage_CDefFolderMenu_Create2_Original(pidlFolder, hwnd, cidl, apidl, psf, pfn, nKeys, ahkeys, ppcm);
    if (SUCCEEDED(hr) && ppcm && *ppcm) {
        RegisterMenuContext(*ppcm, psf, pidlFolder, cidl, apidl);
    }
    return hr;
}

// ============================================================================
// Windhawk Lifecycle
// ============================================================================

BOOL Wh_ModInit() {
    Wh_Log(L"Initializing ffsend-context-menu v0.1.0");
    LoadSettings();

    bool anyHooked = false;

    HMODULE hShell32 = LoadLibraryW(L"shell32.dll");
    if (hShell32) {
        void* pSHCreate = (void*)GetProcAddress(hShell32, "SHCreateDefaultContextMenu");
        if (pSHCreate) {
            Wh_SetFunctionHook(pSHCreate, (void*)SHCreateDefaultContextMenu_Hook, (void**)&SHCreateDefaultContextMenu_Original);
            anyHooked = true;
        }
        void* pDefMenu = (void*)GetProcAddress(hShell32, "CDefFolderMenu_Create2");
        if (pDefMenu) {
            Wh_SetFunctionHook(pDefMenu, (void*)CDefFolderMenu_Create2_Hook, (void**)&CDefFolderMenu_Create2_Original);
            anyHooked = true;
        }
    }

    HMODULE hStorage = GetModuleHandleW(L"windows.storage.dll");
    if (!hStorage) {
        hStorage = LoadLibraryW(L"windows.storage.dll");
    }
    if (hStorage) {
        WindhawkUtils::SYMBOL_HOOK storageHooks[] = {
            {
                {L"long __cdecl SHCreateDefaultContextMenu(struct DEFCONTEXTMENU const *,struct _GUID const &,void * *)"},
                &Storage_SHCreateDefaultContextMenu_Original,
                Storage_SHCreateDefaultContextMenu_Hook,
                true
            },
            {
                {L"long __cdecl CDefFolderMenu_Create2(struct _ITEMIDLIST_ABSOLUTE const *,struct HWND__ *,unsigned int,struct _ITEMIDLIST_RELATIVE const * const *,struct IShellFolder *,long (__cdecl *)(struct IShellFolder *,struct HWND__ *,struct IDataObject *,unsigned int,unsigned __int64,__int64),unsigned int,struct HKEY__ * const *,struct IContextMenu * *)"},
                &Storage_CDefFolderMenu_Create2_Original,
                Storage_CDefFolderMenu_Create2_Hook,
                true
            }
        };
        if (WindhawkUtils::HookSymbols(hStorage, storageHooks, ARRAYSIZE(storageHooks))) {
            anyHooked = true;
        }
    }

    return anyHooked ? TRUE : FALSE;
}

void Wh_ModUninit() {
    Wh_Log(L"Uninitializing ffsend-context-menu");
    {
        std::lock_guard<std::mutex> lock(g_menuMapMutex);
        g_menuDataMap.clear();
    }
    {
        std::lock_guard<std::mutex> lock(g_iconMutex);
        if (g_hbmpMenuIcon) {
            DeleteObject(g_hbmpMenuIcon);
            g_hbmpMenuIcon = nullptr;
        }
        g_iconsLoaded = false;
        g_loadedIconSource.clear();
    }
}

void Wh_ModSettingsChanged() {
    LoadSettings();
}
