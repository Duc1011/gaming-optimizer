# AI.md — Project Constitution & Engineering Guide

> **Mục đích file này:** Cung cấp ngữ cảnh, quy tắc kiến trúc, tiêu chuẩn an toàn hệ thống và quy trình làm việc chuẩn mực để AI (đơn lẻ hoặc đa tác nhân Swarm) phát triển **1-Click Gaming Optimizer** ổn định, sạch, chuyên sâu và **tuyệt đối an toàn cho Windows**.

---

## 1. Tầm nhìn & Triết lý Sản phẩm

Xây dựng một công cụ Windows **tối ưu chơi game 1 chạm** (phong cách gọn nhẹ, trực quan như các tool *Wi-Fi Fix 1-Click*):
- **1-Click Simplicity:** Người dùng phổ thông chỉ cần mở app, bấm 1 nút để tối ưu toàn diện, và bấm 1 nút để khôi phục nguyên trạng.
- **Deep & Real Optimizations:** Tập trung vào tối ưu thực chất ở cấp hệ điều hành, CPU, GPU, RAM, Storage và Network (tối ưu **1% Low FPS**, giảm **stutter/micro-stutter**, giảm **DPC Latency** và **input lag**, ổn định **ping**).
- **Zero Snake-Oil (Không tweak ảo):** Mọi tweak đều phải có cơ sở kỹ thuật Windows Internals rõ ràng, đo đạc được hoặc có tác động thực tế. Cấm các registry "truyền miệng" vô tác dụng.
- **100% Reversible & Safe:** Không bao giờ phá hệ điều hành, không làm hỏng Anti-Cheat, không mất dữ liệu, luôn sao lưu trước khi thay đổi.

---

## 2. Quy tắc An toàn Bất di Bất dịch (Non-Negotiable Safety Rules)

AI **BẮT BUỘC** tuân thủ các nguyên tắc sau trong mọi dòng code:

1. **Snapshot Trước Khi Chạm Hệ Thống:**
   - Trước khi áp dụng bất kỳ thay đổi nào (Registry, Power Plan, Service, NIC config, DNS), hệ thống phải tạo **Snapshot JSON cục bộ** lưu chính xác giá trị gốc (bao gồm cả trạng thái *key/value chưa tồn tại* để khi revert sẽ xóa sạch thay vì gán giá trị rác).
   - Hỗ trợ tùy chọn tạo **Windows System Restore Point** trước lần tối ưu đầu tiên.
2. **Đối xứng Apply ↔ Revert 100%:**
   - Mọi module tối ưu **bắt buộc** triển khai song song `Apply()` và `Revert(snapshot)` được kiểm chứng. Không được phép viết tweak "một chiều" (trừ hành động dọn cache tạm như Flush DNS / Purge Standby List, và phải đánh dấu rõ là stateless).
3. **Hardware-Aware (Nhận diện phần cứng trước khi tối ưu):**
   - Bắt buộc quét `HardwareProfile` (CPU vendor/architecture: Intel Hybrid P/E-core vs AMD Ryzen/X3D; GPU vendor: NVIDIA/AMD/Intel; RAM size; SSD/NVMe vs HDD; Desktop vs Laptop/Battery; Windows 10/11 build) trước khi đề xuất hoặc áp dụng tweak.
   - Ví dụ:
     - **Laptop dùng pin:** Không ép tắt hoàn toàn trạng thái nghỉ CPU hoặc ép công suất tối đa khi không cắm sạc.
     - **AMD X3D / Intel Hybrid (12th–14th+ Gen):** Không can thiệp thô bạo vào Core Parking / Thread Director gây tụt hiệu năng.
     - **HDD:** Không tắt `SysMain` hoặc tối ưu kiểu SSD.
4. **Danh sách Cấm Tuyệt Đối (Hard Blacklist) & Phạm vi Nâng cao Opt-In:**
   - **CẤM TUYỆT ĐỐI (không bao giờ được phép):**
     - **KHÔNG** tắt hoàn toàn Windows Defender (`DisableRealtimeMonitoring`, `DisableAntiSpyware`) hoặc Windows Firewall (`advfirewall`).
     - **KHÔNG** tắt hoặc can thiệp dịch vụ Anti-Cheat (Riot Vanguard `vgc`/`vgk`, FACEIT, EasyAntiCheat, BattlEye, Ricochet).
     - **KHÔNG** tắt Pagefile (Virtual Memory) — dễ gây crash game AAA.
     - **KHÔNG** xóa/gỡ Xbox Identity, Microsoft Store, Windows Update cốt lõi (`wuauserv`).
     - **KHÔNG** ép `bcdedit /set useplatformclock true` (HPET làm tụt FPS), `useplatformtick`, `tscsyncpolicy`.
     - **KHÔNG** đóng gói driver kernel rủi ro như `WinRing0x64.sys` (bị Vanguard/FACEIT/Defender chặn).
     - **KHÔNG** inject DLL vào tiến trình game (`CreateRemoteThread`, `WriteProcessMemory`, `VirtualAllocEx`, `SetWindowsHookEx`), sửa tệp thực thi hoặc tài nguyên game, hay can thiệp bộ nhớ game. Chỉ tự động đổi cấu hình người dùng qua cơ chế được nhà phát hành hoặc hãng driver công bố, có phạm vi theo game, xem trước và khôi phục chính xác.
     - **KHÔNG** thêm tweak placebo/vô nghĩa (`SecondLevelDataCache`, `IOPageLockLimit`, `AlwaysUnloadDLL`, v.v.).
   - **CHO PHÉP DẠNG OPT-IN (`CustomOnly` + `RiskLevel.Advanced` / cảnh báo rõ ràng, tuyệt đối KHÔNG tự bật trong 1-Click Preset, bắt buộc Snapshot ↔ Revert 100%):**
     - **Ngoại lệ thư mục game Windows Defender (`Add-MpPreference -ExclusionPath`):** Chỉ thêm/gỡ thư mục game & shader cache do người dùng chỉ định, luôn giữ Defender bảo vệ toàn hệ thống.
     - **Tắt VBS / HVCI (Core Isolation):** Chỉ opt-in thủ công với cảnh báo rõ rủi ro **Anti-Cheat** (FACEIT AC bắt buộc HVCI, Riot Vanguard có thể báo `VAN: RESTRICTION`) và đánh đổi bảo mật.
     - **Tắt CPU Mitigations (Spectre/Meltdown):** Chỉ opt-in trên CPU đời cũ với cảnh báo bảo mật rõ ràng.
     - **`bcdedit /set disabledynamictick yes`:** Chỉ opt-in trên Desktop AC (cấm trên Laptop/pin).
     - **Per-Game CFG (`Set-ProcessMitigation`), Memory Compression (`>=32 GB RAM`), Large Pages (`SeLockMemoryPrivilege`), tắt dịch vụ/tác vụ nền an toàn** (không chạm Anti-Cheat, Windows Update, hay `Xbox*` trên X3D).

---

## 3. Kiến trúc Phần mềm (Recommended Architecture)

### 3.1. Tech Stack Khuyến nghị
- **Ưu tiên #1:** **C# / .NET 8 (WPF hoặc WinUI 3)** — Biên dịch gọn (Single-File `.exe`), gọi trực tiếp Win32 API / P/Invoke / Registry 64-bit / WMI / CIM, quản lý UAC Manifest (`requireAdministrator`) chuẩn, ít bị Windows Defender nhận nhầm hơn Python/AutoIt.
- **Ưu tiên #2 (nếu cần UI web hiện đại):** **Tauri (Rust Backend + React/TypeScript Frontend)** — Nhẹ, backend Rust gọi Win32 crate trực tiếp, giao diện mượt.
- *(Nếu dự án đã khởi tạo bằng stack khác, AI phải tuân thủ stack hiện có trong repo, không tự ý đổi stack.)*

### 3.2. Phân tầng Module (Clean Modularity)
```text
src/
├── Core/
│   ├── Models/            # HardwareProfile, TweakResult, BackupSnapshot, PresetLevel
│   ├── Contracts/         # ITweak, IHardwareDetector, IBackupService, IDiagnosticService
│   ├── Engine/            # TweakOrchestrator (Dry-Run, Apply, Revert, Verify, Progress)
│   └── Safety/            # BackupManager, RestorePointService, AdminGuard, Logger
├── Hardware/              # CPU/GPU/RAM/Disk/NIC/Battery/OS detection (WMI/Win32)
├── Tweaks/
│   ├── Cpu/               # Power Plan, Win32PrioritySeparation, PowerThrottling, TimerRes
│   ├── Gpu/               # HAGS, GameDVR, MSI Mode (safe), MPO toggle, Vendor checks
│   ├── Memory/            # Standby List Cleaner, MMCSS Games Profile
│   ├── Network/           # Nagle/TCPNoDelay, NetworkThrottlingIndex, NIC Power, DNS, Flush
│   └── System/            # Game Mode, Background Apps, Storage TRIM/Indexing (safe)
├── Diagnostics/           # Before/After telemetry (Ping, DPC/Latency hints, Power state, RAM)
└── UI/                    # 1-Click Dashboard, Presets, Detailed Toggle View, Live Log, Restore
```

### 3.3. Hợp đồng Bắt buộc cho Mọi Tweak (`ITweak`)
Mọi tính năng tối ưu phải cài đặt cùng một interface chuẩn:
- `Id`, `Name`, `Category` (`CPU` | `GPU` | `Memory` | `Network` | `System`)
- `RiskLevel` (`Safe` | `Moderate` | `Advanced`)
- `MinPreset` (`Balanced` | `Competitive` | `CustomOnly`)
- `RequiresReboot` (`bool`)
- `Description` & `TechnicalDetail` (hiển thị minh bạch cho người dùng biết tool sẽ sửa gì)
- `IsSupported(HardwareProfile profile)` → `(bool supported, string reason)`
- `GetCurrentState()` → đọc trạng thái hiện tại
- `CaptureSnapshot()` → lưu nguyên trạng để rollback
- `Apply(bool dryRun)` → thực thi hoặc mô phỏng (Dry-Run)
- `Revert(TweakSnapshot snapshot)` → khôi phục chính xác trạng thái gốc
- `Verify()` → xác nhận thay đổi đã có hiệu lực

---

## 4. Phạm vi Tối ưu Chuẩn Kỹ thuật (Verified Tweak Scope)

Các mục dưới đây là ví dụ. Có thể bổ sung hồ sơ Windows hoặc GPU theo tệp `.exe` qua giao diện được hãng công bố. Thử riêng từng thay đổi và đo trong game trước khi đưa vào preset một chạm.

FPS và hồ sơ NVIDIA theo game được quản lý trong game hoặc công cụ của hãng. Các preset tự động của Gaming Optimizer giữ các thiết lập này của người dùng.

| Nhóm | Ví dụ hạng mục | Lưu ý kỹ thuật |
| :--- | :--- | :--- |
| **CPU** | Ultimate/High Performance Power Plan, `PowerThrottlingOff` cho gaming, `Win32PrioritySeparation` (tối ưu foreground responsiveness), Game Mode ON, Timer Resolution (chỉ giữ khi bật Boost/Game, tự nhả khi tắt) | Kiểm tra Laptop cắm sạc (AC) hay dùng pin (DC); tôn trọng kiến trúc Hybrid/X3D |
| **GPU** | Tắt GameDVR / Background Capture, bật Game Mode, HAGS (theo OS & GPU), MSI Mode (`MSISupported = 1` cho GPU/NIC nếu thiết bị hỗ trợ), tùy chọn bật/tắt MPO (fix stutter trên một số cấu hình), tối ưu cấu hình nguồn GPU an toàn | Luôn kiểm tra tồn tại đường dẫn PCI device trước khi bật MSI Mode; không sửa cứng `DevicePriority` nguy hiểm |
| **RAM & OS** | MMCSS (`SystemResponsiveness = 10`, `Tasks\Games\Scheduling Category = High`), dọn Standby Memory (`NtSetSystemInformation`) | `SystemResponsiveness = 0` được xử lý thành `20`. MMCSS chỉ áp dụng lớp `Games` cho luồng đã đăng ký lớp này. [Tài liệu MMCSS](https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service) |
| **Network** | `NetworkThrottlingIndex = 0xffffffff`, tắt Nagle (`TcpAckFrequency = 1`, `TCPNoDelay = 1`) trên đúng NIC đang hoạt động, tắt NIC Power Saving / EEE (khi cắm điện), DNS nhanh (Cloudflare/Google/Auto), Flush DNS/ARP, kiểm tra RSS & TCP Auto-Tuning (`normal`) | Không tắt TCP Auto-Tuning (làm giảm tốc độ mạng); nhận diện đúng GUID của card mạng đang kết nối |
| **Storage** | Kiểm tra TRIM cho SSD/NVMe, dọn file tạm an toàn (`%TEMP%`, Shader Cache tùy chọn có cảnh báo) | Không xóa file đang bị lock; bỏ qua lỗi nhẹ và ghi log rõ |

---

## 5. Tiêu chuẩn Thiết kế UI/UX (Phong cách "Wi-Fi Fix 1 Chạm")

- **Tối giản, Hiện đại, Đáng tin cậy:** Dark mode sạch sẽ, chữ dễ đọc, phân cấp thị giác rõ ràng (không làm giao diện "hacker màu mè" rối mắt).
- **Màn hình chính (1-Click Hub):**
  - Thanh trạng thái phần cứng gọn ở trên (CPU, GPU, RAM, Mạng, Trạng thái tối ưu).
  - Chọn nhanh Preset: **An toàn (Balanced)** / **Esports (Competitive)** / **Tùy chỉnh (Custom)**.
  - **1 nút hành động chính nổi bật:** `TỐI ƯU NGAY (1 CHẠM)` + nút phụ `Khôi phục mặc định` & toggle `Chế độ Xem trước (Dry-Run)`.
  - Bảng so sánh **Trước / Sau** (RAM trống, Power Plan, Ping DNS/Server, Trạng thái các nhóm tối ưu).
  - Khu vực **Log thời gian thực** (có thể thu gọn/mở rộng) giúp người dùng minh bạch 100% những gì tool vừa chạy.
- **Không bao giờ treo UI:** Toàn bộ tác vụ quét phần cứng, áp dụng tweak, benchmark mạng chạy bất đồng bộ (`async/await` / background thread) có `IProgress<T>` và `CancellationToken`.

---

## 6. Tiêu chuẩn Code & Bảo trì

1. **Registry 64-bit chuẩn xác:** Luôn mở Registry bằng `RegistryView.Registry64` trên hệ điều hành 64-bit để tránh lỗi WOW6432Node redirection.
2. **Ưu tiên Native API hơn Shell Command:** Ưu tiên Win32 API / Registry API / WMI. Chỉ gọi `powercfg` hoặc `netsh` khi cần thiết, luôn bắt `stdout`/`stderr`, đặt timeout, và không hiện cửa sổ CMD nhấp nháy (`CreateNoWindow = true`).
3. **Fault Isolation:** Nếu 1 tweak thất bại (ví dụ thiếu quyền hoặc phần cứng không hỗ trợ), ghi log cảnh báo và tiếp tục các tweak khác — tuyệt đối không crash cả ứng dụng.
4. **Structured Logging:** Ghi log đầy đủ vào `logs/app-YYYYMMDD.log` với timestamp, TweakId, oldValue, newValue, kết quả.
5. **No Magic Strings:** Mọi Registry path, GUID Power Plan, hằng số Win32 phải tập trung trong các file constants có chú thích rõ nguồn gốc.

---

## 7. Quy trình Kiểm thử & Xác minh (Verification Protocol)

Trước khi đánh dấu bất kỳ tính năng nào là "Hoàn thành", AI phải kiểm tra:
- [ ] **Build sạch** không lỗi biên dịch, không warning nghiêm trọng.
- [ ] **Unit Tests** cho:
  - `HardwareProfile` → chọn đúng tập tweak cho Laptop vs Desktop, NVIDIA vs AMD, SSD vs HDD.
  - `BackupManager` → serialize/deserialize snapshot và revert đúng cả giá trị sửa đổi lẫn giá trị tạo mới.
  - `TweakOrchestrator` → chạy **Dry-Run** hoàn toàn không ghi vào Registry/hệ thống thật.
- [ ] **Kiểm tra đối xứng:** Mọi tweak mới đều có `Apply`, `Revert`, `Verify` và giải thích kỹ thuật rõ ràng.
- [ ] **An toàn:** Không có lệnh nào nằm trong Danh sách Cấm ở Mục 2.
- [ ] **Kiểm chứng FPS:** Đo FPS trung bình và 1% low bằng frametime của đúng tiến trình game. So nhiều lượt A/B trong cùng cảnh, giữ nguyên độ phân giải, cấu hình, nguồn điện và nhiệt độ ban đầu. Chỉ thay đổi mục đang thử. Công bố kết quả gắn với phần cứng và phiên bản game đã đo.

---

## 8. Quy tắc Làm việc cho AI & Swarm (Multi-Agent Collaboration)

Khi nhiều AI (hoặc Swarm) cùng làm việc trên dự án này:
1. **Đọc `AI.md` đầu tiên** trước khi thiết kế hoặc viết code.
2. **Phân chia ranh giới sở hữu file rõ ràng** (tránh 2 agent cùng sửa 1 file):
   - *Architect / Core Agent:* Sở hữu `Core/`, `Contracts/`, `Engine/`, `Safety/`.
   - *Hardware & Diagnostics Agent:* Sở hữu `Hardware/`, `Diagnostics/`.
   - *Tweak Specialists (CPU / GPU / Network / Memory):* Mỗi agent chỉ sở hữu thư mục con tương ứng trong `Tweaks/`.
   - *UI/UX Agent:* Sở hữu `UI/`, bind qua `Core/Contracts/` (có thể dùng mock service để dev song song).
   - *QA / Safety Auditor Agent:* Viết unit tests, kiểm tra blacklist, kiểm tra tính đối xứng Apply/Revert và Dry-Run.
3. **Không bịa API / Registry Key:** Nếu không chắc chắn về một Registry key, GUID hoặc Win32 struct, phải xác minh trước khi viết code.
4. **Commit / Bàn giao rõ ràng:** Mỗi khi hoàn tất một module, báo cáo ngắn gọn: file đã tạo/sửa, cách kiểm chứng đã chạy, và các rủi ro/giới hạn (nếu có).
5. **Ngôn ngữ:** Code, tên biến, comment kỹ thuật viết bằng **tiếng Anh chuẩn**; nội dung UI và tài liệu người dùng hỗ trợ **tiếng Việt tự nhiên** (tách chuỗi ra resource để dễ đa ngôn ngữ Việt/Anh).
