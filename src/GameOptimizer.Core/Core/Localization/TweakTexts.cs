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

        // ---- Storage & OS Background (FPS Impact) --------------------------------------------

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
            "gpu.msi" when allMatch => "MSI bật trên các thiết bị hỗ trợ",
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
