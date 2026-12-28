$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$buildScript = Join-Path $repoRoot "companion\build.ps1"
$exePath = Join-Path $repoRoot "companion\bin\ExilePulse.exe"
$distDir = Join-Path $repoRoot "dist"
$stageDir = Join-Path $distDir "ExilePulse_Windows"
$zipPath = Join-Path $distDir "ExilePulse_Windows.zip"

Write-Host "1) Building ExilePulse.exe..." -ForegroundColor Cyan
& powershell -ExecutionPolicy Bypass -File $buildScript
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

Write-Host "2) Running --self-test verification..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $exePath -ArgumentList "--self-test" -Wait -PassThru
if ($proc.ExitCode -ne 0) {
    $logFile = Join-Path (Split-Path $exePath) "selftest.log"
    if (Test-Path $logFile) { Get-Content $logFile }
    throw "Self-test failed with exit code $($proc.ExitCode)"
}
Write-Host "   Self-test PASSED (EXIT=0)" -ForegroundColor Green

Write-Host "3) Staging portable Windows release folder..." -ForegroundColor Cyan
if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item -Path $exePath -Destination (Join-Path $stageDir "ExilePulse.exe")

# Copy clean data/ (exclude local user prefs/notes/history)
$stageData = Join-Path $stageDir "data"
New-Item -ItemType Directory -Path $stageData -Force | Out-Null
$excludeData = @("user_prefs.json", "user_notes.json", "stash_history.json", "stash_snapshots.json", "gpt_snapshots.json")
Get-ChildItem -Path (Join-Path $repoRoot "data") -File | ForEach-Object {
    if (($excludeData -notcontains $_.Name) -and ($_.Extension -notin ".bak", ".tmp")) {
        Copy-Item -Path $_.FullName -Destination (Join-Path $stageData $_.Name)
    }
}

# Copy web/ for offline fallback
$stageWeb = Join-Path $stageDir "web"
Copy-Item -Path (Join-Path $repoRoot "web") -Destination $stageWeb -Recurse -Force

# Add quick launcher .bat and Korean README
$batContent = "@echo off`r`nstart `"`" `"%~dp0ExilePulse.exe`"`r`n"
[IO.File]::WriteAllText((Join-Path $stageDir "ExilePulse 실행.bat"), $batContent, [Text.Encoding]::Default)

$readmeKo = @"
============================================================
  ExilePulse v2.0.0 — Path of Exile 2 초경량 인게임 오버레이
============================================================

[실행 방법]
1. 이 폴더의 압축을 원하는 위치에 모두 풀어주세요.
2. 'ExilePulse.exe' (또는 'ExilePulse 실행.bat')를 실행합니다.
   - 처음 실행 시 Windows 보호(SmartScreen) 창이 뜨면
     [추가 정보] -> [실행]을 1회 눌러주세요.
   - 1회 실행 후에는 웹사이트(https://sinja15995478-bot.github.io/mapoe2/)에서
     [⚡ 앱 실행] 버튼 한 번으로 바로 켤 수 있습니다.
3. PoE2 게임 설정 -> 그래픽 -> 디스플레이 모드를
   반드시 '창 모드 전체화면(Windowed Fullscreen)'으로 설정하세요.

[주요 인게임 단축키 (PoE2 창 활성 시)]
- Ctrl + D / Alt + E : 실시간 한국 공식 거래소 시세 · 경로석 위험도 체크
- Alt + Q            : 빠른 아이템 티어 · 접두/접미 빈 슬롯 인스펙트
- Alt + Shift + F    : 창고 정규식(Regex) 빠른 검색 입력
- Alt + Shift + Q    : 인게임 빠른 명령어 팔레트
- F5 / F6            : 즉시 /hideout (은신처) · /remaining (남은 몬스터)
- Shift + Space      : 인게임 스티커 메모 (자동 저장)
- F9                 : ExilePulse 웹 대시보드 열기

[전역 HUD 토글 단축키]
- Ctrl + Shift + Space : 상단 통합 미니 툴바 숨김/표시
- Ctrl + Shift + G     : 액트 1~6 가이드 HUD (클릭 통과 잠금 지원)
- Ctrl + Shift + T     : 거래 귓속말 도우미 + 보관함 위치 하이라이트
- Ctrl + Shift + S     : 파밍 세션 · 맵 타이머 HUD
- Ctrl + Shift + C     : 글로벌 유배자 수다방 HUD
- Ctrl + Shift + H     : PoE2 전직/룬/영구보너스 치트시트 HUD
- Ctrl + Shift + N     : 스티커 메모 토글

* GGG 규정(ToS) 100% 준수: 메모리 읽기·DLL 인젝션·매크로 없음.
"@
[IO.File]::WriteAllText((Join-Path $stageDir "사용방법.txt"), $readmeKo, [Text.Encoding]::UTF8)

Write-Host "4) Creating $zipPath..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -CompressionLevel Optimal

$zipInfo = Get-Item $zipPath
Write-Host ("Release package ready: {0} ({1:N1} KB)" -f $zipInfo.FullName, ($zipInfo.Length / 1024.0)) -ForegroundColor Green
