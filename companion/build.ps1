$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $scriptDir "src"
$binDir = Join-Path $scriptDir "bin"
$outExe = Join-Path $binDir "ExilePulse.exe"

if (-not (Test-Path $binDir)) {
    New-Item -ItemType Directory -Path $binDir | Out-Null
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Built-in .NET Framework 4.x csc.exe not found at $csc"
}

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$netDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

$sources = Get-ChildItem -Path $srcDir -Filter "*.cs" | ForEach-Object { $_.FullName }
$iconPath = Join-Path $scriptDir "assets\exilepulse.ico"

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:x64",
    "/codepage:65001",
    "/utf8output",
    "/out:$outExe",
    "/r:$wpfDir\PresentationFramework.dll",
    "/r:$wpfDir\PresentationCore.dll",
    "/r:$wpfDir\WindowsBase.dll",
    "/r:$netDir\System.Xaml.dll",
    "/r:$netDir\System.Windows.Forms.dll",
    "/r:$netDir\System.Drawing.dll",
    "/r:$netDir\System.Web.Extensions.dll",
    "/r:$netDir\System.Core.dll"
)
if (Test-Path $iconPath) {
    $argsList += "/win32icon:$iconPath"
}
$argsList += $sources

Write-Host "Building ExilePulse.exe..." -ForegroundColor Cyan
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

# Also build a console test runner binary or keep winexe + self-test
$exeInfo = Get-Item $outExe
Write-Host ("Build succeeded: {0} ({1:N1} KB)" -f $exeInfo.FullName, ($exeInfo.Length / 1024.0)) -ForegroundColor Green
