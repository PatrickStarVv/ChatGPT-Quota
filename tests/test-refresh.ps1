$ErrorActionPreference = 'Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
Push-Location -LiteralPath $src
try {
    [void][System.IO.Directory]::CreateDirectory((Join-Path $src 'build'))
    $test = (Get-Content -Raw -Encoding UTF8 -LiteralPath .\Tray.cs).Replace('tray.Visible=true;', 'tray.Visible=false;').Replace('TimeSpan.FromMinutes(card.Minutes)','TimeSpan.FromSeconds(2)')
    if (!$test.Contains('TimeSpan.FromSeconds(2)') -or $test.Contains('tray.Visible=true;')) { throw 'Check the test interval and tray visibility.' }
    Set-Content -LiteralPath .\build\TrayTest.cs -Value $test -Encoding UTF8
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /out:build\RefreshTest.exe /main:ChatGPTQuota.RefreshTest /codepage:65001 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /define:NO_UPDATE_CHECK,TRAY Maintenance.cs Quota.cs Display.cs Channels.cs NewYear.cs SetupArt.cs Updates.cs /resource:art\Friends.png,Friends.png build\TrayTest.cs ..\tests\RefreshTest.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\build\RefreshTest.exe
    if ($LASTEXITCODE) { throw 'Refresh check failed' }
} finally {
    Pop-Location
}

