using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Localization;

public sealed record TweakText(string Name, string Description, string TechnicalDetail);

/// <summary>
/// User-facing tweak texts (Vietnamese), kept out of the tweak logic so they can be translated
/// in one place (AI.md §8.5). Technical details state exactly what is changed.
/// </summary>
public static class TweakTexts
{
    private static readonly Dictionary<string, TweakText> Vi = new(StringComparer.Ordinal)
    {
        // ---- CPU & Scheduler -----------------------------------------------------------------

        ["cpu.powerplan"] = new(
            "Power Plan & Overlay hiệu năng cao",
            "Chuyển sang High/Ultimate Performance (hoặc Best Performance Overlay trên Win11 Modern Standby) để CPU giữ xung ổn định, cải thiện 1% Low FPS. Giữ Balanced cho Ryzen X3D 2-CCD (7900X3D/7950X3D/9900X3D/9950X3D/7945HX3D/9955HX3D) và Intel Hybrid.",
            "powrprof: PowerDuplicateScheme / PowerSetActiveScheme / PowerSetActiveOverlayScheme (Best Performance ded574b5-…). Laptop: chỉ khi cắm sạc. Intel Hybrid & Dual-CCD X3D giữ Balanced để Thread Director / 3D V-Cache hoạt động đúng. Khôi phục: kích hoạt lại plan/overlay cũ và xóa plan do app tạo."),

        ["cpu.coreparking"] = new(
            "Mở khóa Core Parking & CPU Boost (Desktop)",
            "Giữ 100% nhân CPU sẵn sàng (không ngủ giữa trận) và đặt Processor Boost ở mức Aggressive — cải thiện 1% Low FPS trên máy bàn CPU thường/single-CCD. Tự động bỏ qua trên Laptop pin, Intel Hybrid và Ryzen X3D 2-CCD.",
            "powrprof: PowerWriteACValueIndex trên plan hiện tại, SUB_PROCESSOR 54533251-… → CPMINCORES (0cc5b647-…) = 100%, PERFBOOSTMODE (be337238-…) = 2 (Aggressive). KHÔNG bao giờ tắt CPU Idle (tránh mất Turbo Boost và quá nhiệt). Khôi phục: ghi lại giá trị AC gốc."),

        ["cpu.laptopcool"] = new(
            "Tắt Turbo Boost CPU khi cắm sạc (chế độ Siêu mát)",
            "Thuộc chế độ Siêu mát; chọn Cân bằng / Esports sẽ tự bật lại Turbo Boost. Giữ CPU ở xung gốc (ví dụ Ryzen 7 6800H ~3.2 GHz thay vì tới ~4.7 GHz). Laptop dùng chung ống tản nhiệt cho CPU và GPU nên CPU mát hơn giúp GPU giữ xung ổn định hơn, quạt êm hơn. Đổi lại game nặng CPU sẽ giảm FPS — hãy đo: bấm \"Đo xung CPU khi tải\" để xác nhận Boost đã tắt, rồi so FPS/1% Low trong game. Chỉ áp dụng khi cắm sạc (không đổi chế độ pin).",
            @"powrprof: PowerWriteACValueIndex trên plan đang dùng, SUB_PROCESSOR 54533251-… → PERFBOOSTMODE (be337238-…) = 0 (Disabled). Không đụng giá trị DC (pin) và Maximum processor state. Khôi phục: ghi lại đúng giá trị AC gốc đã chụp. Nếu app khác (WinTuner, phần mềm hãng laptop) đổi lại thiết lập này, app sẽ báo trong mục cảnh báo nguồn."),

        ["cpu.powerthrottling"] = new(
            "Tắt Power Throttling toàn cục (Desktop AC)",
            "Ngăn Windows tự bóp xung các tiến trình nền phụ trợ (voice chat, overlay, launcher). Tự động bỏ qua trên Intel Hybrid (12th–15th Gen / Core Ultra) để không phá định tuyến P/E-core của Intel Thread Director.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling → PowerThrottlingOff = 1 (DWORD). Chỉ áp dụng trên CPU non-hybrid khi cắm sạc. Cần khởi động lại để có hiệu lực. Khôi phục: xóa giá trị gốc."),

        ["cpu.priority"] = new(
            "Kiểm tra ưu tiên tiến trình đang chơi (foreground)",
            "Đảm bảo bộ lập lịch dùng quantum ngắn, biến thiên và boost 3:1 cho cửa sổ đang chơi. Nếu máy đang ở mặc định Windows (0x2), app KHÔNG ghi gì vì mặc định đã tương đương — chỉ sửa khi bị chỉnh sai (như 0x18).",
            @"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl → Win32PrioritySeparation = 0x26 (short, variable, 3:1). Giá trị 0x2 mặc định trên Windows client tương đương nên được coi là đã tối ưu; không đặt 0x28 (có thể gây tụt 1% Low)."),

        ["cpu.gamemode"] = new(
            "Bật Game Mode",
            "Game Mode ưu tiên tài nguyên CPU/GPU cho game, chặn Windows Update chen ngang khi đang chơi và bắt buộc cho AMD Ryzen X3D 2-CCD đỗ đúng CCD 3D V-Cache.",
            @"HKCU\Software\Microsoft\GameBar → AutoGameModeEnabled = 1, AllowAutoGameMode = 1. Không có giá trị = Windows đang dùng mặc định (bật)."),

        ["cpu.globaltimer"] = new(
            "Timer Resolution toàn cục (Windows 11)",
            "Cho phép Windows xử lý yêu cầu độ phân giải timer trên toàn hệ thống. Giá trị timer thực tế được hiển thị trong bảng Trước / Sau.",
            @"GlobalTimerResolutionRequests = 1. Cần khởi động lại sau khi đổi."),

        ["cpu.mitigations"] = new(
            "Tắt CPU Mitigations (Spectre / Meltdown — Nâng cao)",
            "CẢNH BÁO BẢO MẬT: Tắt bản vá phần mềm Spectre/Meltdown có thể tăng +3–12% Avg & 1% Low FPS trên CPU Intel đời 6–11 hoặc AMD Zen 1–2 (CPU mới hơn chỉ ~0–2%), nhưng giảm lớp bảo vệ chống lỗ hổng thực thi suy đoán. An toàn với Anti-Cheat. Chỉ bật trong chế độ Tùy chỉnh.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management → FeatureSettingsOverride = 3, FeatureSettingsOverrideMask = 3 (DWORD). Cần khởi động lại. Khôi phục: trả về giá trị gốc."),

        ["cpu.dynamictick"] = new(
            "Tắt Dynamic Tick (Desktop cắm điện — Nâng cao)",
            "Ngăn Windows chuyển bộ định thời kernel sang chế độ nghỉ động khi đang chơi trên máy bàn — giúp DPC latency và frametime ổn định hơn (+1–2% 1% Low). Không áp dụng cho Laptop/pin vì tăng điện năng idle. An toàn với Anti-Cheat.",
            "bcdedit /set {current} disabledynamictick yes (chỉ áp dụng Desktop AC). Cần khởi động lại. Khôi phục: trả giá trị cũ hoặc bcdedit /deletevalue {current} disabledynamictick."),

        // ---- GPU & Graphics ------------------------------------------------------------------

        ["gpu.gamedvr"] = new(
            "Tắt GameDVR / ghi hình nền",
            "Tắt tính năng tự ghi lại gameplay chạy ngầm (Game DVR / Captures) — bớt tải encoder GPU và ghi đĩa nền. Giữ nguyên Xbox Game Bar (cần cho Ryzen X3D 2-CCD), không ảnh hưởng Microsoft Store hay đăng nhập Xbox. Cùng bộ khóa mà Win11Debloat / Atlas OS dùng.",
            @"HKCU\System\GameConfigStore → GameDVR_Enabled = 0; HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR → AppCaptureEnabled = 0, HistoricalCaptureEnabled = 0; HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR → AllowGameDVR = 0."),

        ["gpu.windowedopt"] = new(
            "Bật Tối ưu Game Cửa sổ (Win11 Flip Model)",
            "Bật 'Optimizations for windowed games' của Windows 11: game DX10/DX11 chạy Borderless/Windowed được chuyển từ blt-model sang flip-model — giảm độ trễ khung hình, mở khóa Auto HDR và VRR (tài liệu chính thức của Microsoft). Chỉ tác động game DX10/DX11; DX12 vốn đã dùng flip-model.",
            @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences → DirectXUserGlobalSettings: gộp cờ SwapEffectUpgradeEnable=1; (giữ nguyên các cờ hiện có). Khôi phục: ghi lại chuỗi gốc."),

        ["gpu.shadercache"] = new(
            "Mở rộng GPU Shader Cache (giảm giật biên dịch shader)",
            "Nâng giới hạn Shader Cache NVIDIA lên ≥10 GB (qua NVAPI) hoặc bật AMD Shader Cache Always On để cache không bị xóa bớt — giảm giật lúc biên dịch shader lần đầu / sau cập nhật game. KHÔNG tăng FPS trung bình (thử nghiệm chỉ chênh vài khung hình); có ích rõ ở game nặng shader (PC Gamer: Borderlands 4). Không đụng file game, an toàn với Anti-Cheat.",
            @"NVIDIA: NVAPI DRS Base Profile → PS_SHADERDISKCACHE_ID (0x00198FFF) = 1, PS_SHADERDISKCACHE_MAX_SIZE_ID (0x00AC8497) = 10240 MB (10 GB) hoặc Unlimited khi ổ đĩa còn ≥15 GB trống. AMD: HKLM\…\Class\{4d36e968-…}\<000x>\UMD → ShaderCache = 32 00 (Always On, cần khởi động lại). Khôi phục: trả về giá trị DRS / binary gốc."),

        ["gpu.nvpower"] = new(
            "Nguồn GPU NVIDIA: Hiệu năng tối đa (Desktop/AC)",
            "Đặt NVIDIA Power Management Mode sang Prefer Maximum Performance (qua NVAPI DRS) khi dùng máy bàn cắm sạc — tránh GPU tụt xung đột ngột gây micro-stutter. Lưu ý: tăng điện năng idle nhẹ.",
            "NVIDIA NVAPI DRS Base Profile → PREFERRED_PSTATE_ID (0x1057EB71) = 1 (Prefer Maximum Performance). Chỉ áp dụng máy bàn / AC. Khôi phục: trả về giá trị gốc (mặc định 0x5 Normal)."),

        ["gpu.nvgamefps"] = new(
            "NVIDIA · Giới hạn FPS theo game",
            "Áp giới hạn FPS đã chọn cho game trong hồ sơ NVIDIA khi dùng Siêu mát.",
            "NVAPI DRS → FRL_FPS_ID (0x10835002) trong hồ sơ ứng dụng. Mở lại game để áp dụng. Khôi phục trả lại giá trị hoặc bỏ ghi đè nếu hồ sơ đang kế thừa."),

        ["gpu.nvgamepower"] = new(
            "NVIDIA · Nguồn hiệu năng cao theo game",
            "Thử Prefer maximum performance cho game đã chọn khi dùng Esports và máy đang cắm sạc.",
            "NVAPI DRS → PREFERRED_PSTATE_ID (0x1057EB71) trong hồ sơ ứng dụng. Mở lại game và đo lại FPS/1% low để so sánh."),

        ["gpu.nvdrs.perf"] = new(
            "NVIDIA DRS · Tối ưu lọc texture, Low Latency & P0",
            "Cấu hình hồ sơ gốc NVIDIA qua NVAPI DRS: Texture Filtering Quality = High Performance (giảm chất lượng texture để đổi lấy hiệu năng), bật tối ưu Anisotropic/Trilinear & Threaded Optimization, Low Latency Mode On, tắt CUDA Force P2 State (giữ xung VRAM P0). Không đụng file game, an toàn với Anti-Cheat.",
            "NVAPI DRS Base Profile: QUALITY_ENHANCEMENTS_ID (0x00CE2691) = 0x14 (High Performance — giảm chất lượng texture), PS_TEXFILTER_ANISO_OPTS2_ID (0x00E73211) = 1, PS_TEXFILTER_BILINEAR_IN_ANISO_ID (0x0084CD70) = 1, PS_TEXFILTER_DISABLE_TRILIN_SLOPE_ID (0x002ECAF2) = 0 (Trilinear Optimization On), PS_TEXFILTER_NO_NEG_LODBIAS_ID (0x0019BB68) = 1, OGL_THREAD_CONTROL_ID (0x20C1221E) = 1, PRERENDERLIMIT_ID (0x007BA09E) = 1, CUDA_FORCE_P2_STATE (0x50166C5E) = 0. Khôi phục: trả đúng giá trị gốc hoặc RestoreBaseProfileDefault."),

        ["gpu.nvdrs.rbar"] = new(
            "NVIDIA DRS · Ép bật Resizable BAR theo game (Nâng cao)",
            "Bật ép Resizable BAR (1 GB) cho danh sách game đã chọn qua hồ sơ ứng dụng NVIDIA — có thể tăng +3–15% FPS ở game hỗ trợ tốt, nhưng một số game DX11 cũ có thể giảm FPS nên cần đo lại. Yêu cầu ReBAR đã bật trong BIOS. Không đụng file game, an toàn với Anti-Cheat.",
            "NVAPI DRS per-game profile: 0x000F00BA = 1, 0x000F00BB = 1, 0x000F00FF = 0x40000000 (1 GB). Khôi phục: trả lại giá trị gốc hoặc bỏ ghi đè theo từng game."),

        ["gpu.amdlargepage"] = new(
            "AMD · Bật KMD Internal Large Page",
            "Bật bộ nhớ trang lớn nội bộ cho driver GPU AMD — giảm nhẹ overhead ánh xạ bộ nhớ trên GPU rời AMD. Không đụng file game, an toàn với Anti-Cheat.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\<000x> → KMD_EnableInternalLargePage = 2 (DWORD). Cần khởi động lại. Khôi phục: trả giá trị gốc."),

        ["gpu.irqaffinity"] = new(
            "Ghim ngắt MSI-X GPU sang nhân riêng (tránh Core 0)",
            "Chuyển ngắt PCIe của GPU rời ra khỏi Core 0 (nơi nhiều game DX11/hệ thống chạy luồng chính) sang một nhân vật lý chuyên biệt trên CPU ≥6 nhân — giảm DPC latency và khựng 1% Low khi tải cao. Chỉ áp dụng khi GPU đã bật MSI Mode. Không đụng file game, an toàn với Anti-Cheat.",
            @"HKLM\SYSTEM\CurrentControlSet\Enum\<GPU PCI>\Device Parameters\Interrupt Management\Affinity Policy → DevicePolicy = 4 (IrqPolicySpecifiedProcessors), AssignmentSetOverride = REG_BINARY bitmask nhân mục tiêu. Cần khởi động lại. Khôi phục: trả giá trị gốc."),

        ["gpu.amdulps"] = new(
            "Tắt AMD ULPS (giảm tụt xung / giật khung hình)",
            "Tắt Ultra Low Power State trên GPU rời AMD (Desktop/AC) — khắc phục hiện tượng GPU hạ xung sâu khi chuyển cảnh gây tụt 1% Low FPS hoặc khựng hình.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\<000x> → EnableUlps = 0, EnableUlps_NA = 0 (chỉ trên adapter AMD rời). Cần khởi động lại. Khôi phục: trả về giá trị gốc."),

        ["gpu.gamepref"] = new(
            "Ép GPU rời Hiệu năng cao cho từng Game",
            "Gán cấu hình Windows DirectX 'High Performance' cho danh sách file .exe game bạn chọn — đặc biệt quan trọng trên Laptop Optimus hoặc máy có cả iGPU + GPU rời để game không bao giờ chạy nhầm iGPU.",
            @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences → <Đường dẫn đầy đủ Game.exe> = ""GpuPreference=2;"" (REG_SZ). Thiết lập chính thức của Windows, an toàn 100%. Khôi phục: xóa hoặc trả giá trị cũ."),

        ["gpu.hags"] = new(
            "Bật HAGS",
            "Thử Hardware-Accelerated GPU Scheduling. Đo frametime trong game sau khi khởi động lại để so với trạng thái trước.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers → HwSchMode = 2. Dành cho chế độ Tùy chỉnh trên GPU và phiên bản Windows phù hợp. Cần khởi động lại."),

        ["gpu.hags.off"] = new(
            "Tắt HAGS",
            "Thử tắt Hardware-Accelerated GPU Scheduling để so frametime hoặc chẩn đoán lỗi quay màn hình. Kiểm tra yêu cầu HAGS nếu dùng Frame Generation.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers → HwSchMode = 1. Dành cho chế độ Tùy chỉnh. Cần khởi động lại. Khôi phục trả về giá trị gốc."),

        ["gpu.pcieaspm"] = new(
            "Tắt tiết kiệm điện PCIe (khi cắm sạc)",
            "Tắt Link State Power Management của PCI Express ở chế độ cắm sạc — tránh độ trễ khi GPU / NVMe / card mạng 'thức dậy' từ trạng thái nghỉ. Chế độ pin giữ nguyên.",
            "powrprof: PowerWriteACValueIndex trên plan đang dùng, nhóm PCI Express 501a4d13-… / ASPM ee12f906-… → 0 (Off). Chỉ đổi giá trị AC. Khôi phục: ghi lại giá trị AC cũ."),

        ["gpu.mpo"] = new(
            "Tắt Multiplane Overlay (MPO) — Sửa nhấp nháy / giật",
            "Tùy chọn sửa lỗi nhấp nháy VRR, màn hình đen chớp hoặc stutter trên cấu hình đa màn hình / có overlay (theo khuyến nghị NVIDIA). Không tăng FPS trung bình — chỉ bật khi bạn gặp hiện tượng này.",
            @"HKLM\SOFTWARE\Microsoft\Windows\Dwm → OverlayTestMode = 5. Khôi phục: xóa giá trị. Cần khởi động lại."),

        ["gpu.msi"] = new(
            "Bật MSI Mode cho GPU / card mạng",
            "Chuyển ngắt từ kiểu line-based sang Message Signaled Interrupts — giảm DPC latency và ổn định 1% Low. Chỉ áp dụng khi driver đã khai báo hỗ trợ MSI; nhiều GPU hiện đại đã bật sẵn.",
            @"HKLM\SYSTEM\CurrentControlSet\Enum\<PCI instance>\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties → MSISupported = 1. Chỉ sửa khi khóa đã tồn tại, không tạo khóa mới, không sửa DevicePriority. Cần khởi động lại."),

        // ---- RAM & OS Latency ----------------------------------------------------------------

        ["mem.mmcss"] = new(
            "Tối ưu MMCSS cho game",
            "Đặt mức CPU bảo đảm cho tác vụ ưu tiên thấp là 10% và đặt lớp Games ở mức High cho các luồng đăng ký lớp này.",
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile → SystemResponsiveness = 10. Tasks\Games → Scheduling Category = High. Cần khởi động lại để MMCSS nạp lại."),

        ["mem.standby"] = new(
            "Dọn bộ nhớ Standby một lần",
            "Giải phóng bộ nhớ Standby (cache) thành RAM trống thật sự khi RAM trống thấp — giảm khựng giữa trận trên máy ≤16 GB RAM. Không đụng Pagefile, không ép working set ứng dụng.",
            "NtSetSystemInformation(SystemMemoryListInformation = 80, MemoryPurgeStandbyList = 4) với quyền SeProfileSingleProcessPrivilege. Chạy một lần khi bạn yêu cầu."),

        ["mem.compression"] = new(
            "Tắt nén bộ nhớ Windows (Chỉ máy ≥32 GB RAM)",
            "Tắt Memory Compression trên máy có từ 32 GB RAM trở lên — loại bỏ xung CPU nén/giải nén RAM ngầm, giúp 1% Low ổn định hơn khi tải nặng. Tự động khóa trên máy ≤16 GB RAM để tránh tràn sang Pagefile gây giật nặng. Không đụng file game, an toàn với Anti-Cheat.",
            "PowerShell: Disable-MMAgent -MemoryCompression (khôi phục: Enable-MMAgent -MemoryCompression). Yêu cầu ≥32 GB RAM và cần khởi động lại."),

        ["mem.largepages"] = new(
            "Cấp quyền Large Pages (Lock Pages in Memory)",
            "Cấp quyền SeLockMemoryPrivilege cho tài khoản hiện tại để các game/engine hỗ trợ MEM_LARGE_PAGES giảm TLB miss (có ích ở game hỗ trợ Large Pages, không tác động game thường). Không đụng file game, an toàn với Anti-Cheat.",
            "Win32 advapi32 LSA Policy (LsaAddAccountRights / LsaRemoveAccountRights): SeLockMemoryPrivilege cho user hiện tại. Cần đăng xuất hoặc khởi động lại để token có hiệu lực."),

        // ---- Storage & OS Background (FPS Impact) --------------------------------------------

        ["sys.nvme"] = new(
            "Tắt ngủ sâu NVMe (NOPPME & Idle Timeout — AC)",
            "Tắt chế độ tiết kiệm điện sâu của ổ NVMe khi cắm sạc — loại bỏ độ trễ 5–20 ms khi ổ NVMe thức dậy giữa trận (giảm khựng load map/texture ở game thế giới mở). Chỉ đổi giá trị AC, không ảnh hưởng pin.",
            "powrprof: PowerWriteACValueIndex trên plan đang dùng, SUB_DISK 0012ee47-… → NVMe NOPPME (fc7372b6-…) = 0, Primary NVMe Idle Timeout (d639518a-…) = 0. Khôi phục: ghi lại giá trị AC gốc."),

        ["sys.tasks"] = new(
            "Tắt tác vụ nền Telemetry & Bảo trì định kỳ",
            "Vô hiệu hóa các Scheduled Tasks hay bật bất ngờ giữa trận gây nghẽn 20–40% CPU/ổ đĩa (CompatTelRunner, CEIP, DiskDiagnostic). Không ảnh hưởng Windows Update hay Anti-Cheat.",
            @"schtasks /Change /TN <task> /DISABLE cho Application Experience\Microsoft Compatibility Appraiser, CEIP\Consolidator, CEIP\UsbCeip, DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector (chỉ các task đang tồn tại & bật). Khôi phục: /ENABLE lại từng task gốc."),

        ["sys.defender.exclusions"] = new(
            "Thêm ngoại lệ thư mục Game cho Windows Defender",
            "Thêm thư mục cài game đã chọn và thư mục Shader Cache vào danh sách ngoại lệ quét thời gian thực của Windows Defender — giảm giật MsMpEng.exe khi load map/biên dịch shader. VẪN GIỮ Windows Defender bật bảo vệ toàn máy. Không đụng file game, an toàn với Anti-Cheat.",
            "PowerShell: Add-MpPreference -ExclusionPath '<thư mục game / shader cache>'. Khôi phục: Remove-MpPreference -ExclusionPath đúng các thư mục do app thêm."),

        ["sys.services"] = new(
            "Tắt dịch vụ nền không cần thiết (Telemetry / SysMain)",
            "Chuyển các dịch vụ nền gây spike CPU/đĩa (DiagTrack, WerSvc, PcaSvc, MapsBroker, NvTelemetryContainer; chỉ tắt SysMain trên SSD ≥16 GB RAM, cấm trên HDD) sang Disabled/Manual. Lưu ý: tắt WerSvc sẽ mất báo cáo crash game. TUYỆT ĐỐI không chạm Anti-Cheat, Windows Update hay Xbox*.",
            "Win32 advapi32 Service Control Manager (ChangeServiceConfigW / ControlService): sao lưu StartType & trạng thái chạy gốc của từng dịch vụ (DiagTrack, WerSvc, PcaSvc, MapsBroker, NvTelemetryContainer, SysMain trên SSD ≥16 GB) và khôi phục nguyên trạng 100%."),

        ["sys.cfg.game"] = new(
            "Tắt Control Flow Guard (CFG) theo từng Game (DX12)",
            "Tắt kiểm tra CFG cho tên tệp .exe game bạn chọn (KHÔNG tắt toàn hệ thống; lưu ý Windows áp dụng cho mọi tiến trình cùng tên .exe) — khắc phục giật khung hình biên dịch pipeline DX12 trên một số game UE4/UE5. Giảm nhẹ lớp bảo vệ exploit cho tên .exe đó.",
            "PowerShell: Set-ProcessMitigation -Name '<game.exe>' -Disable CFG (khôi phục: -Remove -Disable CFG). Lưu ý: Windows IFEO áp dụng cho mọi tiến trình cùng tên .exe."),

        ["sys.vbs.off"] = new(
            "Tắt VBS / Core Isolation (HVCI — Nâng cao, Rủi ro Anti-Cheat)",
            "CẢNH BÁO ANTI-CHEAT & BẢO MẬT: Tắt VBS/HVCI có thể tăng +1–5% FPS (CPU mới) đến +6–20% FPS (CPU cũ), NHƯNG FACEIT AC BẮT BUỘC BẬT HVCI và Riot Vanguard có thể báo lỗi VAN: RESTRICTION! Chỉ dùng nếu bạn không chơi các game yêu cầu HVCI và chấp nhận giảm bảo mật kernel.",
            @"bcdedit /set {current} vsmlaunchtype off + HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard → EnableVirtualizationBasedSecurity = 0 + Scenarios\HypervisorEnforcedCodeIntegrity → Enabled = 0. Cần khởi động lại (một số máy khóa EFI cần tắt thêm trong Windows Security). Khôi phục: trả lại giá trị gốc + reboot."),

        ["sys.visualfx"] = new(
            "Giảm hiệu ứng hình ảnh & trong suốt DWM",
            "Tắt hiệu ứng trong suốt (Acrylic/Mica), hoạt ảnh cửa sổ/taskbar và Aero Peek, vẫn giữ mượt chữ (ClearType) — bớt việc vẽ cho DWM khi chơi Borderless/Windowed. Lợi ích FPS nhỏ, rõ nhất trên iGPU / GPU yếu. Cùng nhóm giá trị mà WinUtil (Chris Titus) và Atlas OS dùng.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize → EnableTransparency = 0; HKCU\Control Panel\Desktop\WindowMetrics → MinAnimate = ""0""; HKCU\...\Explorer\Advanced → TaskbarAnimations = 0; HKCU\Software\Microsoft\Windows\DWM → EnableAeroPeek = 0; HKCU\...\Explorer\VisualEffects → VisualFXSetting = 3 (Custom, để Windows không tự đặt lại). Gọi SystemParametersInfo (giữ FontSmoothing) & WM_SETTINGCHANGE áp dụng ngay. Khôi phục: trả về giá trị gốc."),

        ["sys.bgbloat"] = new(
            "Tắt Widgets, Search Highlights & Ứng dụng nền UWP",
            "Tắt ứng dụng UWP chạy nền, Search Highlights, gợi ý quảng cáo của Windows và Widgets (tiến trình WebView2 ngầm) — bớt RAM/CPU nền và giật bất chợt khi đang chơi. Không gỡ Microsoft Store hay Xbox.",
            @"HKCU\...\BackgroundAccessApplications → GlobalUserDisabled = 1; HKCU\...\SearchSettings → IsDynamicSearchBoxEnabled = 0; ContentDeliveryManager → SystemPaneSuggestionsEnabled / SoftLandingEnabled = 0. Widgets (tùy chọn, không quyết định trạng thái): chính sách HKLM\SOFTWARE\Policies\Microsoft\Dsh → AllowNewsAndInterests = 0 — nếu Windows chặn ghi trực tiếp thì đặt qua Local Group Policy + gpupdate (cách của Atlas OS; Windows Home không có GPO nên bỏ qua); HKCU\...\Explorer\Advanced → TaskbarDa = 0 — bị driver UCPD bảo vệ trên Windows 11 mới, nên chỉ thử ghi, bị chặn thì bỏ qua. Khôi phục: trả giá trị gốc (qua GPO nếu lúc áp dụng dùng GPO)."),

        ["sys.trim"] = new(
            "Đảm bảo TRIM cho SSD / NVMe",
            "Bật lại TRIM nếu đang bị tắt — giữ tốc độ đọc/ghi SSD ổn định, giảm khựng khi game stream map / texture.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem → DisableDeleteNotification = 0 (giống fsutil behavior set DisableDeleteNotify 0). Chỉ áp dụng khi máy có SSD."),

        ["sys.temp"] = new(
            "Dọn file tạm an toàn",
            "Xóa file tạm cũ hơn 24 giờ trong %TEMP% và Windows\\Temp. Bỏ qua file đang bị khóa và không đi theo liên kết junction / symlink.",
            "Duyệt đệ quy, bỏ qua reparse point, bỏ qua lỗi IO / quyền truy cập và ghi log. Tác vụ một lần."),

        ["sys.shader"] = new(
            "Xóa Shader Cache (chỉ dùng khi lỗi đồ họa)",
            "CẢNH BÁO: Xóa cache shader sẽ làm game PHẢI biên dịch lại shader từ đầu và bị giật tạm thời trong 1–2 trận đầu! Chỉ dùng để sửa lỗi hình ảnh / giật nặng sau khi nâng cấp driver GPU.",
            @"%LOCALAPPDATA%\D3DSCache, NVIDIA\DXCache, NVIDIA\GLCache, AMD\DxCache, AMD\DxcCache, AMD\VkCache, Intel\ShaderCache. Bỏ qua file đang khóa. Tác vụ một lần."),

        // ---- Network / Ping ONLY (0% FPS impact — clearly labeled!) --------------------------

        ["net.throttling"] = new(
            "[Mạng / Ping] Bỏ giới hạn Network Throttling",
            "Mạng / Ping (không tăng FPS): Gỡ giới hạn xử lý gói tin mà Windows áp khi có nhạc / voice chat chạy song song với game.",
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile → NetworkThrottlingIndex = 0xFFFFFFFF (mặc định 10). Cần khởi động lại. Không ảnh hưởng FPS."),

        ["net.tcpglobal"] = new(
            "[Mạng / Ping] Kiểm tra TCP Auto-Tuning & RSS",
            "Mạng / Ping (không tăng FPS): Đảm bảo TCP Auto-Tuning ở mức 'normal' và RSS đang bật để ổn định băng thông mạng. KHÔNG BAO GIỜ tắt Auto-Tuning.",
            "Đọc nhanh qua netsh int tcp show global. Ghi: netsh int tcp set global autotuninglevel=normal, rss=enabled — chỉ khi đang khác. Không ảnh hưởng FPS."),

        ["net.nagle"] = new(
            "[Mạng / Ping] Tắt Delayed ACK (Nagle) cho TCP",
            "Mạng / Ping (không tăng FPS): Gửi ACK TCP tức thì trên card mạng đang dùng — chỉ hữu ích cho game/launcher dùng TCP (game FPS bắn súng dùng UDP gần như không đổi).",
            @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{GUID card đang kết nối} → TcpAckFrequency = 1. Cần khởi động lại hoặc kết nối lại mạng. Không ảnh hưởng FPS."),

        ["net.nicpower"] = new(
            "[Mạng / Ping] Tắt tiết kiệm điện card Ethernet",
            "Mạng / Ping (không tăng FPS): Tắt Energy Efficient Ethernet / Green Ethernet để tránh rớt gói hoặc ping nhảy đột ngột.",
            @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-…}\<card> → PnPCapabilities = 24 (0x18); *EEE = 0 và các khóa tiết kiệm điện driver có sẵn. Cần khởi động lại hoặc tắt/bật card mạng. Không ảnh hưởng FPS."),

        ["net.wifipower"] = new(
            "[Mạng / Ping] Wi-Fi hiệu năng tối đa (khi cắm sạc)",
            "Mạng / Ping (không tăng FPS): Đặt Wi-Fi Power Saving Mode về Maximum Performance khi cắm sạc — giảm ping dao động do card Wi-Fi ngủ giữa các gói tin.",
            "powrprof: PowerWriteACValueIndex, nhóm Wireless Adapter 19cbb8fa-… / Power Saving Mode 12bbebe6-… → 0. Chỉ đổi giá trị AC. Không ảnh hưởng FPS."),

        ["net.dns"] = new(
            "[Mạng / Ping] DNS nhanh (Cloudflare / Google)",
            "Mạng / Ping (không tăng FPS): Đổi DNS IPv4 sang Cloudflare (1.1.1.1), Google (8.8.8.8) hoặc Tự động (DHCP). Giúp mở web / kết nối server nhanh hơn, không giảm ping trong trận.",
            "netsh interface ipv4 set/add dnsservers theo chỉ số interface. Sao lưu NameServer gốc; khôi phục về DNS tĩnh cũ hoặc DHCP. Không ảnh hưởng FPS."),

        ["net.flush"] = new(
            "[Mạng / Ping] Flush DNS & ARP",
            "Mạng / Ping (không tăng FPS): Xóa cache DNS và bảng ARP của card mạng đang dùng — sửa lỗi phân giải tên miền / IP cũ.",
            "dnsapi!DnsFlushResolverCache (dự phòng: ipconfig /flushdns) và iphlpapi!FlushIpNetTable(ifIndex). Tác vụ một lần. Không ảnh hưởng FPS."),
    };

    public static string RegistryState(string id, IReadOnlyList<RegValue?> values, int matched)
    {
        var number = values.FirstOrDefault()?.AsNumber;
        var allMatch = matched == values.Count;
        var progress = $"{matched}/{values.Count} thiết lập khớp";
        return id switch
        {
            "gpu.hags" or "gpu.hags.off" => number switch
            {
                1 => "HAGS tắt",
                2 => "HAGS bật",
                _ => "HAGS theo mặc định Windows",
            },
            "cpu.gamemode" => allMatch ? "Game Mode bật" : "Game Mode tắt",
            "gpu.gamedvr" => allMatch ? "Ghi hình nền tắt" : $"Ghi hình nền · {progress} với cấu hình tắt",
            "cpu.globaltimer" => allMatch ? "Yêu cầu timer toàn cục bật" : "Yêu cầu timer toàn cục chưa bật",
            "cpu.powerthrottling" => allMatch ? "Power Throttling tắt" : "Power Throttling theo Windows",
            "cpu.priority" => allMatch ? "Ưu tiên cửa sổ trước" : "Chưa xác nhận ưu tiên cửa sổ trước",
            "sys.trim" => allMatch ? "TRIM bật" : "TRIM tắt",
            "gpu.mpo" => allMatch ? "MPO được đặt tắt" : "MPO do Windows quản lý",
            "gpu.amdulps" when allMatch => "AMD ULPS tắt",
            "gpu.amdlargepage" when allMatch => "AMD Large Page bật",
            "gpu.irqaffinity" when allMatch => "Đã ghim ngắt MSI-X GPU",
            "gpu.msi" when allMatch => "MSI bật trên các thiết bị hỗ trợ",
            "cpu.mitigations" when allMatch => "CPU Mitigations đang tắt (Nâng cao)",
            "sys.vbs.off" when allMatch => "VBS/HVCI đã cấu hình tắt",
            "net.throttling" => allMatch ? "Giới hạn mạng tắt" : "Giới hạn mạng theo Windows",
            "net.nagle" => allMatch ? "ACK tức thì bật" : "ACK theo cấu hình mạng hiện tại",
            "sys.visualfx" when allMatch => "Đã giảm hiệu ứng giao diện",
            "mem.mmcss" when allMatch => "MMCSS · Games High · SystemResponsiveness 10%",
            _ => progress,
        };
    }

    public static TweakText Get(string id) =>
        Vi.TryGetValue(id, out var text) ? text : new TweakText(id, string.Empty, string.Empty);

    public static string CategoryName(TweakCategory category) => category switch
    {
        TweakCategory.Cpu => "CPU & Scheduler (FPS)",
        TweakCategory.Gpu => "GPU & Đồ họa (FPS)",
        TweakCategory.Memory => "RAM & Độ trễ (1% Low)",
        TweakCategory.Network => "Mạng / Ping (không tăng FPS)",
        _ => "Hệ thống & Nền (FPS)",
    };

    public static string RiskName(RiskLevel risk) => risk switch
    {
        RiskLevel.Safe => "An toàn",
        RiskLevel.Moderate => "Trung bình",
        _ => "Nâng cao",
    };

    public static string PresetName(UserPreset preset) => preset switch
    {
        UserPreset.Cool => "Siêu mát (Cool)",
        UserPreset.Balanced => "Cân bằng (Balanced)",
        UserPreset.Competitive => "Esports (Competitive)",
        _ => "Tùy chỉnh (Custom)",
    };
}
