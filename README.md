# 1-Click Gaming Optimizer

[![Latest Release](https://img.shields.io/github/v/release/Duc1011/gaming-optimizer?label=Release&color=16a34a)](https://github.com/Duc1011/gaming-optimizer/releases/latest)
[![CI](https://github.com/Duc1011/gaming-optimizer/actions/workflows/ci.yml/badge.svg)](https://github.com/Duc1011/gaming-optimizer/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078d4)
![.NET](https://img.shields.io/badge/.NET-8.0-512bd4)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

Ứng dụng Windows 10/11 tối ưu hệ thống để đạt **FPS trung bình, 1% Low và độ mượt frametime tối đa chỉ với 1 chạm**, kèm cơ chế **Xem trước (Dry-Run)** và **Khôi phục mặc định 100%** về đúng nguyên trạng ban đầu.

Mọi thay đổi đều dựa trên Windows Internals, kiểm tra phần cứng tự động trước khi chạy, ghi nhận bản sao lưu trước khi chỉnh sửa và kiểm toán tĩnh bởi `BlacklistAuditTests`.

> Quy tắc kỹ thuật & an toàn của dự án nằm trong [`AI.md`](AI.md).

---

## Tải về (Download)

Tải phiên bản mới nhất tại **[GitHub Releases](https://github.com/Duc1011/gaming-optimizer/releases/latest)** *(đã tích hợp sẵn .NET 8, không cần cài thêm runtime)*:

| Gói tải về | Dành cho | Ghi chú |
|---|---|---|
| **`GameOptimizer-Setup-vX.Y.Z.exe`** *(khuyên dùng)* | Đa số người dùng | Tự cài vào `Program Files`, tạo shortcut Desktop & Start Menu, gỡ cài đặt chuẩn trong *Settings → Apps* (giữ nguyên bản sao lưu). |
| **`GameOptimizer-vX.Y.Z-win-x64-portable.zip`** | Thích dùng ngay | Giải nén và chạy thẳng `GameOptimizer.exe`, không cần cài đặt. |
| **`SHA256SUMS.txt`** | Kiểm tra toàn vẹn | Dùng `Get-FileHash <file> -Algorithm SHA256` để đối chiếu. |

> **Lưu ý về Windows SmartScreen:** Ứng dụng là mã nguồn mở và chưa có chứng chỉ ký số (Code Signing), nên lần đầu mở file Windows có thể hiển thị *"Windows protected your PC"*. Bạn có thể bấm **More info → Run anyway** — mọi bản phát hành đều được build và chạy test công khai 100% trên GitHub Actions từ mã nguồn trong repo này.

---

## Cách dùng nhanh

1. Mở `GameOptimizer.exe` (chạy bằng quyền Administrator).
2. App tự động quét **CPU** (Intel Hybrid P/E-Core, AMD Ryzen X3D 2-CCD, thế hệ CPU), **GPU + VRAM thực tế (64-bit)**, **RAM** (tốc độ MT/s, Dual-Channel vs 1 thanh), **SSD/NVMe/HDD**, **tần số quét màn hình**, **trạng thái VBS/HVCI** và **Desktop / Laptop (cắm sạc hay pin)**.
3. Xem thẻ **Cảnh báo cấu hình phần cứng / BIOS** & **Ứng dụng nền (RAM + VRAM)** ở đầu màn hình.
4. Chọn 1 trong 4 chế độ: **Siêu mát**, **Cân bằng**, **Esports**, hoặc **Tùy chỉnh**.
5. Bấm **Xem trước (Dry-Run)** nếu muốn kiểm tra chính xác từng khóa Registry/API sẽ thay đổi (không ghi vào máy).
6. Bấm **TỐI ƯU FPS · 1 CHẠM**. Nếu có mục cần khởi động lại, app tự theo dõi lần restart kế tiếp và tự xóa cảnh báo sau khi bạn khởi động lại xong.
7. Trước khi vào game, bật **Gaming Boost (Runtime)** (hoặc bật *Tự bật Gaming Boost mỗi khi mở app* / chạy ngầm dưới khay hệ thống).
8. Muốn hoàn tác toàn bộ về nguyên trạng: bấm **Khôi phục mặc định (hoàn tác 1 chạm)**.

---

## 4 Chế độ tối ưu

| Chế độ | Mục đích | Phạm vi chính |
|---|---|---|
| **Siêu mát** | Giảm nhiệt & tiếng ồn laptop | Cân bằng + tắt Turbo Boost CPU khi cắm sạc (`cpu.laptopcool`); tự hoàn tác các mục nặng của Esports. |
| **Cân bằng** | Tối ưu FPS & 1% Low an toàn tuyệt đối | Power Plan/Overlay chuẩn kiến trúc CPU, `Win32PrioritySeparation`, Game Mode, tắt GameDVR (giữ Game Bar), Win11 Windowed Optimizations (Flip Model), MMCSS, tắt hiệu ứng trong suốt/animation DWM, tắt bloat nền (Widgets/Search/UWP), TRIM & dọn file tạm. |
| **Esports** | Đẩy hiệu năng tối đa theo phần cứng | Toàn bộ **Cân bằng** + mở khóa Core Parking & Boost (Desktop không phải Hybrid/X3D 2-CCD), tắt Power Throttling (Desktop non-Hybrid), Global Timer Resolution (Win11), Shader Cache tối ưu (AMD), tắt AMD ULPS (Desktop AC) và tắt PCIe ASPM (khi cắm sạc). |
| **Tùy chỉnh** | Chọn chi tiết từng mục (46 hạng mục) | Bao gồm thêm **NVAPI DRS** (Texture Filtering / Low Latency / CUDA P2 / Resizable BAR theo game), **Ép GPU rời theo `.exe`**, **HAGS Bật/Tắt** (kèm cảnh báo VRAM & DLSS FG), **MPO**, **MSI Mode**, **Mạng/Ping (0% FPS)** và các mục **⚠ Chuyên sâu** opt-in (`sys.vbs.off`, `cpu.mitigations`, `cpu.dynamictick`, `gpu.irqaffinity`, `sys.defender.exclusions`, `sys.services`, `sys.cfg.game`, `sys.tasks`, `mem.compression`, `mem.largepages`, `sys.nvme`, `gpu.amdlargepage`). |

---

## Danh mục đầy đủ 46 hạng mục tối ưu

### CPU & Scheduler (9 mục)
- `cpu.powerplan` — Power Plan & Overlay hiệu năng cao (tự giữ **Balanced** cho Intel Hybrid & AMD X3D 2-CCD gồm `7900X3D/7950X3D/9900X3D/9950X3D/7945HX3D/9955HX3D`; dùng `OverlayBestPerformance` trên Modern Standby).
- `cpu.coreparking` — Mở khóa Core Parking & Aggressive Boost (chỉ Desktop cắm sạc, không phải Hybrid/X3D 2-CCD).
- `cpu.laptopcool` — Chế độ Siêu mát: tắt Turbo Boost trên laptop khi cắm sạc (`Cool` only).
- `cpu.powerthrottling` — Tắt Power Throttling / EcoQoS hệ thống (Desktop non-Hybrid, cần reboot).
- `cpu.priority` — `Win32PrioritySeparation = 0x26` tối ưu cửa sổ trước.
- `cpu.gamemode` — Bật Windows Game Mode (`AutoGameModeEnabled=1`, `AllowAutoGameMode=1`).
- `cpu.globaltimer` — Bật `GlobalTimerResolutionRequests = 1` trên Win11 22H2+ (cần reboot).
- `cpu.mitigations` *(⚠ Chuyên sâu · Tùy chỉnh)* — Tắt Spectre/Meltdown trên CPU đời cũ (Intel ≤ Gen 11 & AMD Zen 1/+/2; tự chặn trên CPU mới như Ryzen 7 6800H trở lên).
- `cpu.dynamictick` *(⚠ Chuyên sâu · Tùy chỉnh)* — `bcdedit /set disabledynamictick yes` (Desktop AC; tự kiểm tra & tạm dừng BitLocker trước khi ghi BCD).

### GPU & Đồ họa (15 mục)
- `gpu.gamedvr` — Tắt quay nền GameDVR (`GameDVR_Enabled=0`, `AppCaptureEnabled=0`, policy `AllowGameDVR=0` qua registry/Local GPO; giữ nguyên Xbox Game Bar cho CPU X3D).
- `gpu.windowedopt` — Bật Win11 Optimizations for Windowed Games (`SwapEffectUpgradeEnable=1` Flip Model).
- `gpu.shadercache` — Mở rộng Shader Cache (NVIDIA qua NVAPI DRS 10 GB / Unlimited; AMD `ShaderCache = 32 00`).
- `gpu.nvpower` — NVIDIA Prefer Maximum Performance qua NVAPI DRS (Desktop AC).
- `gpu.amdulps` — Tắt AMD ULPS (`EnableUlps=0`, Desktop AC, cần reboot).
- `gpu.amdlargepage` *(Tùy chỉnh)* — Bật AMD `KMD_EnableInternalLargePage = 2` (Desktop AC).
- `gpu.gamepref` — Ép GPU rời Hiệu năng cao (`GpuPreference=2;`) cho từng file `.exe` game (tự động lọc bỏ `launcher.exe`, `setup*`, `update*`, `unins*` và app nền).
- `gpu.nvdrs.perf` *(Tùy chỉnh)* — NVIDIA DRS Base Profile: Texture Filtering High Performance (giảm chất lượng texture để tăng FPS), Anisotropic/Trilinear Optimization (`0x0084CD70=1`, `0x002ECAF2=0`), Threaded Opt, Low Latency On, tắt CUDA Force P2 State.
- `gpu.nvdrs.rbar` *(Tùy chỉnh)* — Ép bật Resizable BAR (1 GB) theo từng game qua NVAPI DRS.
- `gpu.hags` / `gpu.hags.off` *(Tùy chỉnh, loại trừ lẫn nhau)* — Bật hoặc Tắt HAGS (`HwSchMode = 2/1`), kèm cảnh báo rõ VRAM ≤ 8 GB, OBS và yêu cầu DLSS 3/4 Frame Generation.
- `gpu.pcieaspm` — Tắt PCIe Link State Power Management (ASPM) khi cắm sạc.
- `gpu.mpo` *(Tùy chỉnh)* — Tắt Multi-Plane Overlay (`OverlayTestMode=5`) khi gặp lỗi nhấp nháy/giật cửa sổ.
- `gpu.msi` *(⚠ Chuyên sâu · Tùy chỉnh)* — Bật MSI Mode (`MSISupported=1`) cho thiết bị PCI đã hỗ trợ.
- `gpu.irqaffinity` *(⚠ Chuyên sâu · Tùy chỉnh)* — Tách ngắt MSI-X của GPU khỏi Core 0 sang nhân chuyên biệt (Desktop ≥ 6 nhân, đã bật MSI Mode).

### RAM & Bộ nhớ (4 mục)
- `mem.mmcss` — MMCSS `SystemResponsiveness = 10` & `Scheduling Category = High` cho lớp `Games`.
- `mem.standby` *(Tùy chỉnh, tác vụ một lần)* — Dọn Standby Memory tức thì (`NtSetSystemInformation`).
- `mem.compression` *(Tùy chỉnh)* — Tắt Memory Compression (khóa cứng chỉ cho máy ≥ 32 GB RAM).
- `mem.largepages` *(Tùy chỉnh)* — Cấp quyền `SeLockMemoryPrivilege` cho Large Pages (≥ 16 GB RAM).

### Hệ thống, Bảo mật & Lưu trữ (11 mục)
- `sys.visualfx` — Tắt độ trong suốt (Transparency), Aero Peek và hiệu ứng animation cửa sổ/taskbar (vẫn giữ mượt chữ ClearType).
- `sys.bgbloat` — Tắt UWP nền (`GlobalUserDisabled`), Widgets (`TaskbarDa` + policy fallback qua Local GPO), Search Highlights & Content Delivery suggestions.
- `sys.trim` — Đảm bảo TRIM bật cho SSD/NVMe.
- `sys.temp` *(tác vụ một lần)* — Dọn file tạm > 24 giờ an toàn (bỏ qua file đang khóa).
- `sys.shader` *(Tùy chỉnh, tác vụ một lần)* — Xóa shader cache để xử lý lỗi biên dịch.
- `sys.nvme` *(Tùy chỉnh)* — Tắt NVMe NOPPME & Idle Timeout khi cắm sạc.
- `sys.tasks` *(Tùy chỉnh)* — Tắt các Scheduled Task Telemetry định kỳ (`CompatTelRunner`, `Consolidator`, `UsbCeip`, `DiskDiagnosticDataCollector`).
- `sys.defender.exclusions` *(⚠ Chuyên sâu · Tùy chỉnh)* — Thêm ngoại lệ thư mục game & shader cache cho Windows Defender (chặn chặt `%SystemRoot%`, thư mục gốc hệ thống & `Downloads` thực tế qua `SHGetKnownFolderPath`; fail-safe nếu đọc danh sách lỗi).
- `sys.services` *(⚠ Chuyên sâu · Tùy chỉnh)* — Tắt an toàn dịch vụ nền (`DiagTrack`, `WerSvc`, `PcaSvc`, `MapsBroker`, `NvTelemetryContainer`, và `SysMain` chỉ trên SSD ≥ 16 GB RAM; không đụng `WSearch`, `DusmSvc`, Anti-Cheat, Windows Update hay Xbox).
- `sys.cfg.game` *(⚠ Chuyên sâu · Tùy chỉnh)* — Tắt Control Flow Guard (CFG) theo tên file `.exe` game (lọc launcher/installer, ghi rõ phạm vi mọi tiến trình cùng tên).
- `sys.vbs.off` *(⚠ Chuyên sâu · Tùy chỉnh)* — Tắt VBS/HVCI (kiểm tra Riot Vanguard `vgc`/`vgk` & FACEIT AC, chặn nếu bị Group Policy quản lý, tạm dừng BitLocker trước khi ghi BCD).

### Mạng / Ping — Chỉ mạng · 0% FPS (7 mục, toàn bộ `CustomOnly`)
- Tách riêng hoàn toàn khỏi các chế độ tối ưu FPS 1 chạm để không xung đột với tool tối ưu mạng riêng (như **WiFiFix**): `net.throttling`, `net.tcpglobal`, `net.nagle` (chỉ `TcpAckFrequency=1`), `net.nicpower`, `net.wifipower`, `net.dns`, `net.flush`.

---

## Gaming Boost (Runtime) & Công cụ đi kèm

- **Tối ưu tiến trình theo trận (100% không inject DLL, bảo vệ tiến trình hệ thống & Anti-Cheat):**
  - Đẩy game ở cửa sổ trước lên `Above Normal` (tùy chọn, khi cắm sạc) và bỏ EcoQoS.
  - **CPU Sets Pinning:** ghim game lên P-Core (Intel Hybrid) hoặc CCD 3D V-Cache (AMD 2-CCD X3D), đẩy ứng dụng nền sang E-Core / CCD phụ.
  - **Hạ ưu tiên ứng dụng nền có đo CPU thực tế** (gồm trình duyệt, RGB suite, Adobe, Wallpaper Engine…) kèm I/O + Page Priority thấp; riêng **Voice Apps** (`Discord`, `Telegram`, `Slack`) tối đa chỉ `BELOW_NORMAL` (không EcoQoS, không hạ I/O/Page để giữ voice chat sạch, bỏ hẳn `nvbroadcast`).
  - **8 giây Grace Period** khi alt-tab hoặc bấm sang màn hình phụ.
  - **Tùy chọn runtime:** Timer Resolution `0.5 ms` (AC-only, tự khóa trên Win11 nếu chưa bật Global Timer), tự dọn Standby RAM khi RAM trống < 1 GB, tạm dừng `WSearch` trong trận (lưu cờ `WSearchPausedByApp` để tự bật lại nếu app tắt đột ngột), và **tự chuyển Profile MSI Afterburner** khi vào/thoát game.
- **Chẩn đoán & So sánh hiệu năng:**
  - Cảnh báo cổ chai phần cứng/BIOS (RAM 1 thanh/chưa bật XMP, màn hình kẹt 60Hz, tụt làn PCIe khi có tải, GPU bị bóp xung do nhiệt/điện).
  - Thẻ **Nhiệt độ & Bóp xung (CPU / GPU)** cập nhật thụ động theo thời gian thực ngay trong giao diện app (ghi nhận đỉnh nhiệt độ, không bật popup làm phiền khi chơi game).
  - Đo **VRAM riêng bị ứng dụng nền chiếm** qua PDH (`\GPU Process Memory(*)\Dedicated Usage`).
  - **Bộ so sánh PresentMon CSV (A/B)** tích hợp sẵn: nạp file CSV Trước (A) & Sau (B) để tính Avg FPS, 1% Low, 0.1% Low và nhận diện nghẽn CPU hay GPU.
  - Tích hợp kiểm tra xung CPU khi tải 2 giây, theo dõi sai lệch Power Plan ngoài app (`PowerDrift`), và chạy ngầm khay hệ thống (`--tray`).

---

## An toàn & Khôi phục

- **Snapshot JSON trước khi sửa:** Lưu nguyên trạng mọi giá trị gốc (Registry, Power Plan/AC/Overlay, NVAPI Base & Per-Game, BCD chuẩn hóa, Services, Scheduled Tasks, Defender exclusions, LSA privileges, Local GPO) vào `%ProgramData%\GameOptimizer\backups\baseline.json` (có `TopUpSnapshot` khi bổ sung mục mới).
- **Quản lý cấu hình bền vững:** Lưu tại `%ProgramData%\GameOptimizer\state.json` tách biệt với bản sao lưu hệ thống.
- **BitLocker & Local GPO Guard:** Tự kiểm tra & tạm dừng BitLocker 1 lần khởi động lại trước mọi thao tác ghi BCD (fail-closed nếu không xác định được); fallback Local GPO an toàn khi khóa policy bị OS khóa quyền ghi trực tiếp.
- **Kiểm toán tĩnh & Unit Tests:** **204 unit tests** tự viết (không cần NuGet, chạy với hệ thống giả lập), gồm `BlacklistAuditTests` khóa cứng danh sách cấm vĩnh viễn (`useplatformclock`, `tscsyncpolicy`, tắt Defender/Firewall, xóa Pagefile, `WinRing0`, inject tiến trình, key placebo) và giữ toàn bộ mục nhạy cảm trong `CustomOnly`.
- **Log:** `%ProgramData%\GameOptimizer\logs\app-YYYYMMDD.log`.

---

## Build & Cài đặt

Yêu cầu **.NET 8 SDK** trên Windows 10/11 x64:

```bat
build.bat          :: chạy toàn bộ 204 unit tests → build Release → đóng gói dist\GameOptimizer.exe
build.bat lite     :: đóng gói bản nhẹ (~2 MB) tại dist\lite\GameOptimizer.exe (cần .NET 8 Desktop Runtime)
```

Cài đặt vào `C:\Program Files\GameOptimizer` và tạo shortcut Desktop / Start Menu:

```bat
install.bat              :: cài đặt / cập nhật bản mới
install.bat -Uninstall   :: gỡ cài đặt (giữ lại log và backups trong %ProgramData%\GameOptimizer)
```

---

## Phát hành bản mới (GitHub Release tự động)

Repo đã cấu hình sẵn GitHub Actions CI ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) và Release ([`.github/workflows/release.yml`](.github/workflows/release.yml)). Để phát hành phiên bản mới:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Workflow sẽ tự động build `Release`, chạy toàn bộ **204 unit tests**, đóng gói `GameOptimizer-Setup-v1.0.0.exe` (Inno Setup) + `GameOptimizer-v1.0.0-win-x64-portable.zip` + `SHA256SUMS.txt` và đăng lên mục **Releases** trên GitHub. Bạn cũng có thể chạy thủ công từ tab **Actions → Release → Run workflow**.

---

## Giấy phép (License)

Phát hành theo giấy phép [MIT License](LICENSE).
