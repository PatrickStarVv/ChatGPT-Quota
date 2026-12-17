$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
Push-Location -LiteralPath $src
try {
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $client=New-Object -ComObject WindowsInstaller.Installer
    $testId='{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}'
    # Give each run private test keys, including the same-version Preview 8 fixture.
    $runId=[Guid]::NewGuid().ToString('N')
    $settings='Software\ChatGPTQuotaPackageTest'+$runId
    $oldSettings='Software\CodexQuotaPackageTest'+$runId
    if ($client.GetType().InvokeMember('ProductState','GetProperty',$null,$client,@($testId)) -ne -1 -or
        (Test-Path -LiteralPath "HKCU:\$settings") -or
        (Test-Path -LiteralPath "HKCU:\$oldSettings")) { throw 'Test package already exists' }
    $fixture=Join-Path $src 'build\migration-test'
    $bin=Join-Path $fixture 'build'
    [void][IO.Directory]::CreateDirectory($bin)
    Copy-Item -LiteralPath .\build\program.ico -Destination $bin
    $pkg=(Get-Content -Raw -Encoding UTF8 -LiteralPath .\package.ps1).Replace('Software\ChatGPTQuotaPackageTest',$settings)
    if (!$pkg.Contains($settings)) {throw 'Test registry isolation failed'}
    $compilerArgs=@('/nologo','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','ReleaseNotes.cs','/resource:..\.github\release-notes.md,release-notes.md')
    $exe=Join-Path $bin 'ChatGPT-Quota.exe'
    $legacyExe=Join-Path $bin 'CodexQuota.exe'
    $testPackage=Join-Path $fixture 'package.ps1'
    $source=Join-Path $fixture 'Tray.cs'
    $msi=Join-Path $bin 'TestOnly.msi'
    $oldDir=Join-Path $fixture 'old'
    [void][IO.Directory]::CreateDirectory($oldDir)
    $oldMsi=Join-Path $oldDir 'TestOnly.msi'
    Set-Content -LiteralPath $source -Encoding UTF8 -Value 'class Legacy {static void Main(){System.Threading.Thread.Sleep(90000);}}'
    & $compiler /target:winexe "/out:$legacyExe" @compilerArgs $source
    if ($LASTEXITCODE) { throw 'Legacy build failed' }
    $legacyPkg=$pkg -replace "'ProductVersion' '[0-9.]+'","'ProductVersion' '1.5.1'"
    $legacyPkg=$legacyPkg -replace "'CHATGP~1\|ChatGPT [^']+'","'CODEXQ~1|CodexQuota'"
    $legacyPkg=$legacyPkg.Replace('ChatGPT-Quota','CodexQuota').Replace('ChatGPTQuota','CodexQuota').Replace('CHATGP~1','CODEXQ~1')
    $legacyPkg=$legacyPkg.Replace('A1DF5EDB-2AE8-4753-96A6-C214B4FF405A','209F7A2A-9972-46C7-9638-5FFB973ACC70')
    $legacyPkg=$legacyPkg.Replace('8C1459ED-C2E8-43EB-93EE-9FDABE304844','4CCBD0B0-44F2-430E-8390-35585CC64601')
    $legacyPkg=$legacyPkg.Replace('8FD37A1E-CA6A-419A-899E-AF12C2302A40','3FB61E44-826B-4589-ABCE-CD67E0B7FBB5')
    if (!$legacyPkg.Contains($oldSettings) -or !$legacyPkg.Contains("'ProductVersion' '1.5.1'") -or !$legacyPkg.Contains('CodexQuota.exe') -or
        !$legacyPkg.Contains('209F7A2A-9972-46C7-9638-5FFB973ACC70')) {throw 'Expected the old MSI and shortcut name'}
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $legacyPkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'Legacy MSI failed' }
    Copy-Item -LiteralPath $msi -Destination $oldMsi -Force
    $tray=(Get-Content -Raw -Encoding UTF8 -LiteralPath .\Tray.cs).Replace('Local\ChatGPTQuotaTray.v1','Local\ChatGPTQuotaTray.UpdateTest').Replace('tray.Visible=true;', 'tray.Visible=false;').Replace('Query.Read(token)', 'new Snapshot { Error="Test" }').Replace('Software\ChatGPT-Quota',$settings)
    $tray=$tray.Replace('int cleanupAttempts=3;', 'int cleanupAttempts=0;')
    if(!$tray.Contains($settings) -or $tray.Contains('Query.Read(') -or !$tray.Contains('new Snapshot { Error="Test" }') -or $tray.Contains('tray.Visible=true;') -or !$tray.Contains('Local\ChatGPTQuotaTray.UpdateTest') -or !$tray.Contains('int cleanupAttempts=0;')) {throw 'Test isolation failure'}
    Set-Content -LiteralPath $source -Encoding UTF8 -Value $tray
    & $compiler /target:winexe /win32icon:build\widget.ico "/out:$exe" @compilerArgs $source /define:NO_UPDATE_CHECK Quota.cs Display.cs SetupArt.cs Updates.cs UpdatePackage.cs
    if ($LASTEXITCODE) { throw 'Tray build failed' }
    # Keep the same product, version, component IDs and executable. Only the shortcut name changes.
    $previewPkg=$pkg.Replace('CHATGP~1|ChatGPT Quota','CHATGP~1|ChatGPT 额度')
    if ($previewPkg -ceq $pkg -or !$previewPkg.Contains($settings)) {throw 'Preview shortcut fixture missing'}
    $previewDir=Join-Path $fixture 'preview'
    [void][IO.Directory]::CreateDirectory($previewDir)
    $previewMsi=Join-Path $previewDir 'TestOnly.msi'
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $previewPkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'Preview MSI failed' }
    Copy-Item -LiteralPath $msi -Destination $previewMsi -Force
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $pkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'New MSI failed' }
    $check=Join-Path $fixture 'UpdateTests.exe'
    & $compiler /target:exe "/out:$check" /main:ChatGPTQuotaSetup.UpdateTests @compilerArgs Setup.cs SetupArt.cs ..\tests\UpdateTests.cs
    if ($LASTEXITCODE) { throw 'Test harness failed' }
    & $check $oldMsi $msi $runId $previewMsi
    if ($LASTEXITCODE) { throw 'Update test failed' }
    if ((Test-Path -LiteralPath "HKCU:\$settings") -or (Test-Path -LiteralPath "HKCU:\$oldSettings")) { throw 'Test registry cleanup failed' }
} finally { Pop-Location }

