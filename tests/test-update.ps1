$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
Push-Location -LiteralPath $src
try {
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $client=New-Object -ComObject WindowsInstaller.Installer
    $testId='{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}'
    if ($client.GetType().InvokeMember('ProductState','GetProperty',$null,$client,@($testId)) -ne -1 -or
        (Test-Path -LiteralPath 'HKCU:\Software\CodexQuotaPackageTest')) { throw 'Test package already exists' }
    $fixture=Join-Path $src 'build\update-test'
    $bin=Join-Path $fixture 'build'
    [void][IO.Directory]::CreateDirectory($bin)
    Copy-Item -LiteralPath .\build\program.ico -Destination $bin
    $pkg=Get-Content -Raw -Encoding UTF8 -LiteralPath .\package.ps1
    $compilerArgs=@('/nologo','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
    $exe=Join-Path $bin 'CodexQuota.exe'
    $testPackage=Join-Path $fixture 'package.ps1'
    $source=Join-Path $fixture 'Tray.cs'
    $msi=Join-Path $bin 'TestOnly.msi'
    $oldDir=Join-Path $fixture 'old'
    [void][IO.Directory]::CreateDirectory($oldDir)
    $oldMsi=Join-Path $oldDir 'TestOnly.msi'
    Set-Content -LiteralPath $source -Encoding UTF8 -Value 'class Legacy {static void Main(){System.Threading.Thread.Sleep(90000);}}'
    & $compiler /target:winexe "/out:$exe" @compilerArgs $source
    if ($LASTEXITCODE) { throw 'Legacy build failed' }
    $legacyPkg=$pkg -replace "'ProductVersion' '[0-9.]+'","'ProductVersion' '1.3.0'"
    if ($legacyPkg -eq $pkg) {throw 'Expected a different legacy MSI version'}
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $legacyPkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'Legacy MSI failed' }
    Copy-Item -LiteralPath $msi -Destination $oldMsi -Force
    $tray=(Get-Content -Raw -Encoding UTF8 -LiteralPath .\Tray.cs).Replace('Local\CodexQuotaTray.v1','Local\CodexQuotaTray.UpdateTest').Replace('tray.Visible=true;', 'tray.Visible=false;').Replace('Query.Read(token)', 'new Snapshot { Error="Test" }')
    if($tray.Contains('Query.Read(') -or !$tray.Contains('new Snapshot { Error="Test" }') -or $tray.Contains('tray.Visible=true;') -or !$tray.Contains('Local\CodexQuotaTray.UpdateTest')) {throw 'Test isolation failure'}
    Set-Content -LiteralPath $source -Encoding UTF8 -Value $tray
    & $compiler /target:winexe /win32icon:build\widget.ico "/out:$exe" @compilerArgs $source /define:NO_UPDATE_CHECK Quota.cs Display.cs Updates.cs
    if ($LASTEXITCODE) { throw 'Tray build failed' }
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $pkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'New MSI failed' }
    $check=Join-Path $fixture 'UpdateTests.exe'
    & $compiler /target:exe "/out:$check" /main:CodexQuotaSetup.UpdateTests @compilerArgs Setup.cs SetupArt.cs ..\tests\UpdateTests.cs
    if ($LASTEXITCODE) { throw 'Test harness failed' }
    & $check $oldMsi $msi
    if ($LASTEXITCODE) { throw 'Update test failed' }
} finally { Pop-Location }

