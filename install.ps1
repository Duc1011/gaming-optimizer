# Cài 1-Click Gaming Optimizer để dùng hằng ngày:
#   - Chép dist\GameOptimizer.exe vào C:\Program Files\GameOptimizer
#     (thư mục chỉ Admin mới ghi được: app chạy quyền Admin nên không để exe ở nơi ai cũng sửa được)
#   - Tạo shortcut trên Desktop và Start Menu (kèm icon)
#
# Gỡ cài đặt:  install.bat -Uninstall
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'

# --- Tự xin quyền Administrator ---------------------------------------------------------------
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($Uninstall) { $argList += '-Uninstall' }
    Start-Process powershell -Verb RunAs -ArgumentList $argList
    exit
}

$appName    = '1-Click Gaming Optimizer'
$installDir = Join-Path $env:ProgramFiles 'GameOptimizer'
$exeTarget  = Join-Path $installDir 'GameOptimizer.exe'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) "$appName.lnk"
$startLnk   = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) "$appName.lnk"
$baseline   = Join-Path $env:ProgramData 'GameOptimizer\backups\baseline.json'

function Stop-App {
    Get-Process -Name GameOptimizer -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "Đang đóng GameOptimizer đang chạy (PID $($_.Id))..."
        $_ | Stop-Process -Force
        Start-Sleep -Milliseconds 500
    }
}

try {
    if ($Uninstall) {
        if (Test-Path $baseline) {
            Write-Host ''
            Write-Host '[!] Máy đang ở trạng thái ĐÃ TỐI ƯU (còn bản sao lưu).' -ForegroundColor Yellow
            Write-Host '    Nên mở app và bấm "Khôi phục mặc định" trước khi gỡ.' -ForegroundColor Yellow
            $answer = Read-Host '    Vẫn gỡ app? (y/N)'
            if ($answer -notmatch '^[yY]') { Write-Host 'Đã hủy.'; return }
        }

        Stop-App
        Remove-Item $desktopLnk, $startLnk -Force -ErrorAction SilentlyContinue
        if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
        Write-Host ''
        Write-Host "Đã gỡ $appName." -ForegroundColor Green
        Write-Host "Log và bản sao lưu vẫn được giữ tại $env:ProgramData\GameOptimizer"
        return
    }

    $source = Join-Path $PSScriptRoot 'dist\GameOptimizer.exe'
    if (-not (Test-Path $source)) {
        throw "Không thấy $source. Hãy chạy build.bat trước."
    }

    Stop-App
    New-Item -ItemType Directory -Path $installDir -Force | Out-Null
    Copy-Item $source $exeTarget -Force
    Write-Host "Đã cài vào: $exeTarget"

    $shell = New-Object -ComObject WScript.Shell
    foreach ($lnk in @($desktopLnk, $startLnk)) {
        $shortcut = $shell.CreateShortcut($lnk)
        $shortcut.TargetPath       = $exeTarget
        $shortcut.WorkingDirectory = $installDir
        $shortcut.IconLocation     = "$exeTarget,0"
        $shortcut.Description      = 'Tối ưu Windows cho game chỉ với 1 chạm'
        $shortcut.Save()
        Write-Host "Đã tạo shortcut: $lnk"
    }

    Write-Host ''
    Write-Host 'Xong! Mở app từ icon trên Desktop hoặc gõ "Gaming Optimizer" trong Start Menu.' -ForegroundColor Green
    Write-Host 'Muốn ghim vào taskbar: mở app, chuột phải icon dưới taskbar > Pin to taskbar.'
}
catch {
    Write-Host ''
    Write-Host "[X] Lỗi: $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    Write-Host ''
    Read-Host 'Nhấn Enter để đóng'
}
