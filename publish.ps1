param(
    [switch]$FrameworkDependent,
    [string]$Runtime = "win-x64",
    [string]$OutputDir = "$PSScriptRoot\publish"
)

$ErrorActionPreference = "Stop"

$projectPath = Join-Path $PSScriptRoot "src\DeviceBatteryMonitor.App\DeviceBatteryMonitor.App.csproj"
$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnetExe = if ($dotnetCmd) { $dotnetCmd.Source } elseif (Test-Path "C:\Program Files\dotnet\dotnet.exe") { "C:\Program Files\dotnet\dotnet.exe" } else { throw "Не найден .NET SDK (dotnet.exe)." }

Write-Host "Публикация Device Battery Monitor ($Runtime, SelfContained=$selfContained)..." -ForegroundColor Cyan

& $dotnetExe publish $projectPath `
    -c Release `
    -r $Runtime `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    throw "Публикация завершилась с ошибкой (код $LASTEXITCODE)."
}

Write-Host "Готово! Файл собран в: $OutputDir\DeviceBatteryMonitor.exe" -ForegroundColor Green
