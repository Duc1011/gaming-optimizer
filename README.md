# 1-Click Gaming Optimizer

Ứng dụng Windows 10/11 tối ưu máy để chơi game **chỉ với 1 chạm**, và **khôi phục nguyên trạng 100%** cũng chỉ với 1 chạm.
Mọi thay đổi đều có cơ sở kỹ thuật, có bản sao lưu trước khi ghi, có chế độ **Xem trước (Dry-Run)** và không đụng tới
Defender / Firewall / Core Isolation / TPM / Secure Boot / Pagefile / dịch vụ Anti-Cheat.

> Quy tắc kỹ thuật & an toàn của dự án nằm trong [`AI.md`](AI.md).

---

## Cách dùng

1. Mở `GameOptimizer.exe` (Windows sẽ hỏi quyền Administrator).
2. App tự nhận diện CPU (Intel Hybrid / Ryzen X3D…), GPU, RAM, SSD/HDD, Desktop/Laptop (cắm sạc hay pin), Windows và card mạng đang dùng.
3. Chọn chế độ **Siêu mát**, **Cân bằng**, **Esports** hoặc **Tùy chỉnh**.
4. Bấm **Xem trước** để xem chính xác từng giá trị sẽ đổi (cũ → mới), chưa ghi gì vào máy.
5. Bấm **TỐI ƯU 1 CHẠM**. Bảng **Trước / Sau** và **Nhật ký thời gian thực** cho thấy tool vừa làm gì.
6. Muốn trả máy về như cũ: bấm **Khôi phục mặc định**.

**Công cụ nhanh:** Gaming Boost (điều phối CPU theo tải trong phiên chơi), Dọn RAM Standby,
Flush DNS/ARP, đổi DNS nhanh (Cloudflare / Google / Tự động).

---

## 4 chế độ

Siêu mát, Cân bằng và Esports là **một bậc thang thống nhất**: dù đi từ chế độ nào tới, máy luôn về **đúng một trạng thái** của chế độ đó. Test kiểm điều này với mọi đường chuyển trên 6 cấu hình phần cứng.

| Chế độ | Mục tiêu | Chạy gì | Khi chuyển sang chế độ này, tự gỡ |
|---|---|---|---|
| **Siêu mát** | Máy mát, quạt êm nhất | Cân bằng (bỏ mục làm nóng máy) + tắt Turbo Boost CPU khi cắm sạc (laptop) | Mọi mục chỉ dành cho Esports |
| **Cân bằng** | FPS ổn định, an toàn | Các mục an toàn (cột Cân bằng bên dưới) | Mọi mục chỉ dành cho Esports + Turbo Boost được bật lại |
| **Esports** | FPS cao nhất | Cân bằng + các mục cột Esports | Turbo Boost được bật lại |
| **Tùy chỉnh** | Tự chọn từng mục | Đúng các mục bạn tick | Không tự gỡ gì |

Mục nào chỉ dành cho Esports thì **tùy phần cứng**, nên app tính theo máy của bạn chứ không dùng danh sách cố định. Ví dụ:
- Power Plan là mục của Cân bằng trên desktop, nhưng là mục Esports trên laptop.
- Shader Cache của card AMD chỉ có ở Esports.
- HAGS bật hoặc tắt theo lựa chọn trong Tùy chỉnh. Nếu bản cũ đã đổi HAGS trong Esports, dùng **Khôi phục mặc định** để trả lại giá trị trong bản sao lưu.

Khi đổi preset, app dọn bản sao power plan mà nó đã ghi GUID trong bản sao lưu. Power plan do người dùng tạo và bản sao từ các phiên bản chưa lưu GUID được giữ lại.

**Khi nào phải khởi động lại**
- **Hạ chế độ** (Esports → Cân bằng / Siêu mát): **không bao giờ** yêu cầu khởi động lại.
  - Mục cần khởi động lại (Timer 0.5 ms, Power Throttling, ULPS…) được trả giá trị gốc ngay, và tự hết hiệu lực ở lần khởi động lại máy tự nhiên kế tiếp.
  - Nếu bạn lên rồi xuống lại trước khi khởi động lại, mục đó chưa từng có hiệu lực, nên cũng không còn gì phải chờ.
- **Lên Esports**: chỉ yêu cầu khởi động lại cho những mục **chưa có hiệu lực**.
  - Nếu vừa hạ xuống rồi quay lại Esports trong cùng phiên, các mục đó vẫn đang chạy nên không cần khởi động lại.
  - Sau một lần khởi động lại, lên Esports sẽ cần khởi động lại như bình thường.
- **Khôi phục mặc định**: yêu cầu khởi động lại cho cả những mục đã gỡ khi hạ chế độ mà chưa khởi động lại, vì chúng vẫn đang chạy. Như vậy mới về gốc 100%.

Mọi thao tác gỡ khi đổi chế độ đều dùng đúng bản sao lưu, nên giá trị trả về là giá trị gốc của máy, không phải giá trị đoán. Xem trước (Dry-Run) cũng liệt kê các mục sẽ được gỡ. Khi một chế độ còn mục cần gỡ, chip trạng thái hiện "Cần hoàn tác N mục" thay vì "Đã tối ưu". Game nặng CPU có thể giảm FPS ở chế độ Siêu mát.

## Các hạng mục tối ưu

| Nhóm | Hạng mục | Cân bằng | Esports | Tùy chỉnh | Khởi động lại |
|---|---|:-:|:-:|:-:|:-:|
| CPU | Power Plan + overlay "Best performance" (Balanced cho Intel Hybrid / Ryzen X3D 2 CCD) | ✓ | ✓ | ✓ |  |
| CPU | Mở khóa Core Parking & CPU Boost (chỉ Desktop, không Hybrid/X3D) |  | ✓ | ✓ |  |
| CPU | Tắt Power Throttling toàn cục (chỉ Desktop, không Hybrid) |  | ✓ | ✓ | ✓ |
| CPU | Win32PrioritySeparation = 0x26 (giá trị mặc định "Programs", giống Atlas OS) | ✓ | ✓ | ✓ |  |
| CPU | Bật Game Mode (giá trị giống WinUtil) | ✓ | ✓ | ✓ |  |
| CPU | Timer Resolution toàn cục (Win11 22621+, không chạy pin) |  | ✓ | ✓ | ✓ |
| GPU | Tắt GameDVR / ghi hình nền (bộ khóa giống Win11Debloat / Atlas) | ✓ | ✓ | ✓ |  |
| GPU | Optimizations for windowed games (flip-model, Microsoft) | ✓ | ✓ | ✓ |  |
| GPU | Mở rộng Shader Cache AMD |  | ✓ | ✓ | ✓ |
| GPU | Shader Cache và chế độ nguồn NVIDIA |  |  | ✓ |  |
| GPU | Chọn GPU rời cho từng game qua Windows |  |  | ✓ |  |
| GPU | Tắt AMD ULPS (Desktop) |  | ✓ | ✓ | ✓ |
| GPU | Bật hoặc tắt HAGS để đo A/B và kiểm tra tương thích |  |  | ✓ | ✓ |
| GPU | Tắt PCIe ASPM khi cắm sạc |  | ✓ | ✓ |  |
| GPU | Tắt MPO (OverlayTestMode = 5, giống WinUtil) / MSI Mode |  |  | ✓ | ✓ |
| RAM | MMCSS: `SystemResponsiveness = 10`, lớp `Games` ở mức `High` | ✓ | ✓ | ✓ | ✓ |
| RAM | Dọn Standby Memory theo yêu cầu |  |  | ✓ |  |
| Hệ thống | Giảm hiệu ứng: trong suốt, hoạt ảnh cửa sổ/taskbar, Aero Peek (giữ ClearType) | ✓ | ✓ | ✓ |  |
| Hệ thống | Tắt app nền UWP, Search Highlights, gợi ý, Widgets | ✓ | ✓ | ✓ |  |
| Hệ thống | Đảm bảo TRIM / Dọn file tạm > 24 giờ | ✓ | ✓ | ✓ |  |
| Hệ thống | Xóa Shader Cache (chỉ khi lỗi đồ họa) |  |  | ✓ |  |
| Mạng | Network Throttling, TCP Auto-Tuning/RSS, Nagle, nguồn NIC/Wi-Fi, DNS, Flush — **chỉ ảnh hưởng ping, 0% FPS** |  |  | ✓ | một số |

Nhiều mục còn bị giới hạn theo phần cứng (Desktop/Laptop, đang cắm sạc, hãng GPU, bản build Windows): app tự ẩn mục không áp dụng.

**Nhận diện phần cứng ảnh hưởng tới lựa chọn (có nguồn kiểm chứng):**
- Intel Hybrid (P/E-core) giữ **Balanced**: chỉ ở Balanced Windows mới đẩy cửa sổ đang chơi lên P-core (AnandTech).
- Ryzen X3D hai CCD giữ **Balanced** + Game Bar: AMD khuyến nghị, High Performance làm core parking không hoạt động.
- Đo HAGS theo game và khởi động lại sau mỗi lần đổi. Xem yêu cầu của công nghệ Frame Generation đang dùng. [Microsoft DirectX](https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/)
- Thẻ VBS / Memory Integrity hiển thị trạng thái bảo mật của Windows.

Rê chuột lên từng hạng mục trong app để xem chính xác registry key / API mà nó sửa.

## Đo Where Winds Meet

1. Duy trì cùng hồ sơ NVIDIA, độ phân giải và cấu hình trong game cho cả hai lượt. Gaming Boost nhận `wwm.exe` cả ở chế độ cửa sổ hoặc không viền. Khi cắm sạc, công cụ có thể nâng game từ `Normal` lên `Above Normal`. Tùy chọn giảm ưu tiên nền chỉ tác động tiến trình đã đo dùng ít nhất một phần tư công suất của một CPU logic trong khoảng lấy mẫu. Hai tùy chọn có thể thử riêng. [Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/procthread/scheduling-priorities)
2. Dùng CapFrameX hoặc PresentMon, lọc `wwm.exe` và ghi các cặp A/B trên cùng đường đi sau khi tải xong shader và ổn định nhiệt. So FPS trung bình và 1% low giữa các lượt cùng chế độ hiển thị. Theo dõi cả frametime và GPU Busy để chọn mục cần thử. [PresentMon](https://github.com/GameTechDev/PresentMon/blob/main/README-CaptureApplication.md)

---

## An toàn & khôi phục

- **Snapshot JSON trước khi ghi:** ngay trước mỗi hạng mục, giá trị gốc (kể cả trạng thái *chưa tồn tại*) được ghi xuống
  `%ProgramData%\GameOptimizer\backups\baseline.json` trước khi chạm vào hệ thống. Khi khôi phục, giá trị cũ được ghi lại,
  còn giá trị/khóa do app tạo thì bị xóa sạch.
- **Baseline giữ giá trị gốc đầu tiên:** tối ưu nhiều lần (đổi preset) vẫn khôi phục về đúng trạng thái *trước lần tối ưu đầu tiên*.
- **System Restore Point** (tùy chọn) trước lần tối ưu đầu tiên.
- **Dry-Run 2 lớp:** tweak tự mô phỏng, và mọi service hệ thống được bọc read-only — bất kỳ lệnh ghi nào cũng bị chặn.
- **Cô lập lỗi:** một hạng mục lỗi chỉ được ghi log, các hạng mục khác vẫn chạy. Nếu file sao lưu bị hỏng, app từ chối tối ưu.
- **Danh sách cấm** (được kiểm tra tự động bằng unit test): không `bcdedit`, không tắt Defender/Firewall/HVCI, không đụng Pagefile,
  không đụng dịch vụ, không gỡ app Store/Xbox, không inject tiến trình, không tweak placebo.
- **Log:** `%ProgramData%\GameOptimizer\logs\app-YYYYMMDD.log` (timestamp, TweakId, giá trị cũ, giá trị mới, kết quả).
- **Khóa bị Windows bảo vệ:** Windows 11 mới có thể từ chối app ghi một số khóa ngay cả khi chạy Admin
  (`Explorer\Advanced\TaskbarDa` do driver UCPD bảo vệ; `Policies\Microsoft\Dsh` bị từ chối trên một số bản build).
  Những khóa này chỉ là *tùy chọn*: bị chặn thì bỏ qua, không làm hỏng các mục khác và không quyết định trạng thái "Đã tối ưu".
- **Local Group Policy fallback:** riêng giá trị chính sách `HKLM\SOFTWARE\Policies\…` (DWORD) bị từ chối, app ghi vào
  Local Group Policy (API `IGroupPolicyObject`, cùng nơi gpedit.msc sửa) rồi chạy `gpupdate /target:computer /force` và đọc lại
  để kiểm chứng — cách Atlas OS dùng. Không áp được thì hoàn tác mục GPO và không thử lại mỗi lần. Khôi phục cũng đi qua GPO
  (đặt lại "Not configured"), để lần làm mới chính sách sau không ghi lại giá trị tối ưu. Windows Home không có GPO → bỏ qua.
- **Bản sao lưu tự bổ sung:** nếu phiên bản mới thêm giá trị cho một hạng mục đã có bản sao lưu, app chụp thêm giá trị gốc
  của các khóa mới *trước khi ghi*, nên khôi phục vẫn đối xứng 100%.

---

### Chạy ngầm dưới khay & khởi động cùng Windows

Hai công tắc nằm trong thẻ Công cụ, ngay dưới Gaming Boost:

- **Bấm X: thu xuống khay** (mặc định bật).
  - Bấm X chỉ ẩn cửa sổ. App vẫn chạy dưới khay hệ thống nên **Gaming Boost tiếp tục hoạt động**.
  - Bấm vào icon để mở lại cửa sổ. Chuột phải vào icon để mở menu: *Mở*, *Gaming Boost* (bật/tắt nhanh), *Thoát hẳn*. Chọn **Thoát hẳn** thì Boost dừng.
  - Mở app lần thứ hai chỉ đưa cửa sổ đang chạy lên trước, không tạo bản thứ hai. Nhờ vậy không có hai Boost giành nhau ưu tiên tiến trình.
- **Khởi động cùng Windows** (mặc định tắt, bạn tự bật).
  - App tạo một tác vụ trong Task Scheduler. Khoảng 15 giây sau khi đăng nhập, app tự chạy ngầm dưới khay với quyền admin mà không hiện UAC. Tác vụ chạy cả khi laptop dùng pin, ưu tiên tiến trình bình thường.
  - Muốn Boost chạy ngay khi app tự khởi động thì bật thêm *Tự bật Gaming Boost*.
  - Tắt công tắc thì tác vụ bị xoá, không để lại gì. Nếu bạn cài app sang chỗ khác, tác vụ tự trỏ sang bản đang chạy.

### Chung sống với WiFiFix

WiFiFix (Wi-Fi Game Optimizer) giữ **Wi-Fi Max Perf + PCIe ASPM Off** trong mỗi phiên game. Đây là 2 thiết lập power plan trùng với `gpu.pcieaspm` (Esports) và `net.wifipower` (Tùy chỉnh). Từ WiFiFix v1.2:
- Nếu app đổi plan hoặc đổi ASPM giữa phiên (Siêu mát, Khôi phục…), WiFiFix giữ lại Wi-Fi tối ưu trên plan đang dùng tới hết phiên, rồi trả về đúng giá trị app vừa đặt.
- WiFiFix không bao giờ tự bật lại plan cũ.

Khi áp dụng hoặc khôi phục trong lúc WiFiFix đang có phiên, log ghi một dòng giải thích. App không cần làm gì thêm.

## Build

Cần **.NET 8 SDK** trên Windows 10/11.

```bat
build.bat          :: chạy test → build → dist\GameOptimizer.exe (self-contained, không cần cài .NET)
build.bat lite     :: dist\lite\GameOptimizer.exe (~2 MB, cần .NET 8 Desktop Runtime)
```

Hoặc từng bước:

```bat
dotnet run --project tests\GameOptimizer.Tests -c Release
dotnet publish src\GameOptimizer.App -c Release -r win-x64 -o dist
```

### Công cụ đo & tiện ích (thêm sau khi đối chiếu WinTuner)

- **Tắt Turbo Boost CPU (`cpu.laptopcool`, thuộc chế độ Siêu mát, chỉ Laptop):** đặt *Processor performance boost mode*
  = Tắt cho chế độ cắm sạc của power plan đang dùng, nên CPU chạy ở xung gốc. Laptop dùng chung tản nhiệt cho CPU và GPU nên GPU giữ xung
  ổn định hơn và quạt êm hơn; đổi lại game nặng CPU sẽ giảm FPS. Khác WinTuner ở chỗ giá trị gốc được chụp và khôi phục
  chính xác (WinTuner ghi cố định "mặc định hãng"), và chế độ pin không bị đụng.
- **Xung CPU thực tế** trong bảng Trước/Sau, đo bằng bộ đếm `% Processor Performance` (nguồn mà Task Manager dùng) nhân
  với xung gốc. Nút **"Đo xung CPU khi tải (2 giây)"** cho mọi nhân chạy hết công suất rồi báo xung cao nhất: vượt xung gốc
  là Turbo Boost đang bật, xấp xỉ xung gốc là chế độ Siêu mát đã có hiệu lực.
- **GPU NVIDIA (°C · MHz · W)** đo bằng `nvidia-smi` của driver. Laptop đang chạy pin thì không đo, vì `nvidia-smi` sẽ
  đánh thức GPU rời.
- **Cảnh báo cài đặt nguồn bị đổi:** sau mỗi lần áp dụng các mục nguồn (Power Plan, Core Parking/Boost, Tắt Turbo Boost), app
  ghi lại plan, overlay, chế độ Boost và giới hạn xung. Nếu sau đó chương trình khác đổi chúng (WinTuner, ThrottleStop,
  phần mềm của hãng laptop…), một banner vàng nêu rõ thay đổi nào và tool nào đang chạy. Overlay chỉ được so khi cùng
  nguồn điện, vì Windows giữ overlay riêng cho chế độ cắm sạc và chế độ pin.
- **Công tắc MSI Afterburner:** BẬT mở `MSIAfterburner.exe` (Afterburner tự chạy RTSS để hiện FPS và nhiệt độ trong game);
  TẮT đóng Afterburner rồi RTSS. App tìm Afterburner theo thứ tự: đường dẫn bạn chọn → tiến trình đang chạy → registry
  của MSI → App Paths → thư mục cài mặc định; không quét cả ổ đĩa. App chỉ mở và đóng chương trình bạn đã cài, không
  chỉnh xung GPU và không can thiệp vào game. Undervolt/OC GPU kiểu "+120 MHz an toàn cho mọi card" của WinTuner **không**
  được đưa vào, vì mức an toàn khác nhau ở từng con chip.

### Trạng thái lưu bền (`state.json`)

`%ProgramData%\GameOptimizer\state.json` giữ những gì cần còn nguyên sau khi tắt app hoặc khởi động lại máy:

- **Danh sách game `.exe` do bạn thêm** dùng cho mục ép GPU rời và nhận diện game trong Gaming Boost. Tùy chọn ưu tiên CPU mặc định tắt. Khi bật, app chỉ thử đổi từ `Normal` sang `Above Normal` nếu game ở cửa sổ trước và máy cắm sạc. Windows có thể từ chối thao tác với một số game.
  Khi mở app, các `.exe` đã có `GpuPreference=2;` trong `HKCU\Software\Microsoft\DirectX\UserGpuPreferences` cũng được
  hiển thị, nhưng chỉ để xem, không được Boost. Việc đọc registry và kiểm tra file tồn tại chạy nền, không làm khựng giao diện.
- **Danh sách loại trừ:** bấm × trên một chip thì đường dẫn được ghi vào `ExcludedGameExecutablePaths`, nên chip không tự
  hiện lại khi mở app. Thêm lại bằng tay sẽ gỡ khỏi danh sách loại trừ. `state.json` từ bản cũ được chuyển đổi tự động.
- **Preset áp dụng gần nhất** và thời điểm áp dụng: app mở lại đúng preset đó, nên bộ đếm X/Y khớp với lần tối ưu.
  Lần bấm tối ưu không thay đổi gì (0 mục mới) sẽ không ghi đè preset đang có hiệu lực.
- **Cờ chờ khởi động lại:** app so thời điểm khởi động máy (`UtcNow − TickCount64`) với lúc tối ưu. Đã Restart thì
  banner vàng tự đổi thành *"Đã áp dụng đầy đủ sau khi khởi động lại"*. "Shut down" khi bật Fast Startup không tính là
  khởi động lại, vì nó cũng không áp dụng các thay đổi cần reboot.
- **Tự bật Gaming Boost** khi mở app (tùy chọn).
- **Khóa registry bị Windows khóa quyền ghi** và dấu đánh dấu Local Group Policy (`#viagpo`, `#gpo`). Khôi phục dùng
  chính bộ dấu này của phiên đang chạy, nên mục GPO luôn được dọn sạch và không còn dấu thừa trong `state.json`.

### Cài để dùng hằng ngày

```bat
install.bat              :: chép exe vào C:\Program Files\GameOptimizer + shortcut Desktop & Start Menu
install.bat -Uninstall   :: gỡ app (log và bản sao lưu trong %ProgramData%\GameOptimizer vẫn được giữ)
```

Exe được đặt trong Program Files (chỉ Admin ghi được) vì app chạy với quyền Admin. Sau khi build bản mới, chạy lại
`install.bat` để cập nhật. Icon được tạo bằng `tools/make_icon.py` (Python + Pillow).

---

## Kiến trúc

```text
src/
├── GameOptimizer.Core/              (net8.0, không dùng NuGet)
│   ├── Core/
│   │   ├── Models/                  HardwareProfile, TweakResult, TweakSnapshot, BackupDocument, Preset…
│   │   ├── Contracts/               ITweak, IRegistryAccess, IPowerService, INetworkService, INativeSystem, TweakContext
│   │   ├── Engine/                  TweakOrchestrator, TweakBase/RegistryTweakBase, TweakCatalog, GamingBoostService
│   │   ├── Safety/                  JsonBackupStore, RestorePointService, AdminGuard, DryRun guards, Logger
│   │   ├── Platform/                Windows: Registry64, powrprof, netsh/iphlpapi/dnsapi, ntdll
│   │   ├── Constants/               Registry paths, power GUIDs, native constants (có nguồn)
│   │   └── Localization/            Văn bản tiếng Việt cho từng hạng mục
│   ├── Hardware/                    WindowsHardwareDetector, HardwareRules, CIM reader
│   ├── Tweaks/{Cpu,Gpu,Memory,Network,System}/
│   └── Diagnostics/                 Trước/Sau: RAM, Standby, Power Plan, Ping/Jitter, Timer, số hạng mục
├── GameOptimizer.App/               (WPF, UI) Dashboard 1 chạm, Preset, danh sách hạng mục, Live Log
tests/
└── GameOptimizer.Tests/             Runner tự viết (không cần NuGet), dùng registry/power/network giả lập
```

Mỗi hạng mục cài đặt `ITweak`: `Id`, `Name`, `Category`, `RiskLevel`, `MinPreset`, `RequiresReboot`, `Description`,
`TechnicalDetail`, `IsSupported(profile)`, `GetCurrentState`, `CaptureSnapshot`, `Apply(dryRun)`, `Revert(snapshot)`, `Verify`.
Các phương thức nhận `TweakContext` (service hệ thống + phần cứng + preset + log) để tweak không giữ trạng thái và test được bằng fake.

**Unit tests** bao gồm: chọn tweak theo phần cứng (Laptop pin/AC, Desktop, X3D, Hybrid, HDD/SSD, Wi-Fi/Ethernet,
NVIDIA/AMD/iGPU, Windows build), Dry-Run không ghi gì (kể cả khi tweak cố tình ghi), Apply → Restore trả registry/power/network
về **đúng từng byte** như ban đầu, tối ưu nhiều lần vẫn khôi phục đúng, snapshot được ghi xuống đĩa trước khi sửa, file sao lưu hỏng
thì từ chối chạy, và quét mã nguồn theo danh sách cấm.

---

## Đối chiếu với công cụ nổi tiếng

Giá trị registry đã được so với mã nguồn của WinUtil (Chris Titus, `config/tweaks.json`), Win11Debloat (Raphire, `Regfiles/`)
và Atlas OS (`AtlasModules/Scripts/Tweaks`):

| Hạng mục | App này | WinUtil / Win11Debloat / Atlas |
|---|---|---|
| Game Mode | `AutoGameModeEnabled`/`AllowAutoGameMode` = 1 | WinUtil: giống |
| GameDVR | `AppCaptureEnabled`=0, `GameDVR_Enabled`=0, policy `AllowGameDVR`=0 | Win11Debloat + Atlas: giống |
| MMCSS | `SystemResponsiveness` = 10 | Atlas: 10 (thấp hơn Windows tự đặt về 20) |
| Priority separation | 0x26 | Atlas: 0x26 |
| MPO | `OverlayTestMode` = 5 | WinUtil: giống mức "Disabled (Compatibility)" |
| Hiệu ứng | Transparency, MinAnimate, TaskbarAnimations, AeroPeek, `VisualFXSetting`=3 | WinUtil "Visual Effects": MinAnimate, TaskbarAnimations, AeroPeek, VisualFXSetting=3; Win11Debloat: Transparency (app giữ ClearType) |
| Widgets | Policy `Dsh` (fallback GPO), `TaskbarDa` best-effort | Atlas: policy qua GPO, bỏ ghi `TaskbarDa`; WinUtil/Win11Debloat: gỡ app (app này không gỡ) |
| Timer toàn cục | `GlobalTimerResolutionRequests` = 1, không khi chạy pin | Atlas: toggle riêng, cảnh báo tốn điện |

App **không** làm những việc các tool kia có làm nhưng vi phạm AI.md: gỡ app hệ thống, tắt dịch vụ, tắt Defender/VBS, `bcdedit`.

## Giới hạn cần biết

- Đây là tối ưu cấu hình hệ điều hành: tác dụng rõ nhất ở máy đang để thiết lập tiết kiệm điện hoặc từng bị chỉnh sai;
  máy vốn đã chuẩn sẽ thấy nhiều mục báo "đã tối ưu" và app không ghi gì thêm.
- Các mục trong HKCU (Game Mode, GameDVR) áp dụng cho tài khoản đang dùng để chạy app.
- Một số bản Windows 11 mới có thể bỏ qua giá trị tắt MPO (`OverlayTestMode`).
- Khôi phục dùng file sao lưu cục bộ: đừng xóa thư mục `%ProgramData%\GameOptimizer\backups` khi máy đang ở trạng thái đã tối ưu.
