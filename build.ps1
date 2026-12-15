$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Join-Path $PSScriptRoot 'src')
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $common = @('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Quota.cs','Display.cs','Updates.cs')
    [void][System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'src\build'))
    & $compiler /target:exe /out:build\Tests.exe @common ..\tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\build\Tests.exe build\preview.png build\tray.ico
    if ($LASTEXITCODE) { throw 'Test failed' }
    $output = 'build\CodexQuota.exe'
    & $compiler /target:winexe /win32icon:build\tray.ico /resource:..\LICENSE,LICENSE "/out:$output" @common Tray.cs
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    & $compiler /nologo /target:exe /define:ARTBUILD /out:build\SetupArt.exe /r:System.Drawing.dll SetupArt.cs
    if ($LASTEXITCODE) {throw 'Icon tool build failed'}
    & .\build\SetupArt.exe
    if ($LASTEXITCODE) {throw 'Icon generation failed'}
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
    if ($LASTEXITCODE) {throw 'MSI build failed'}
    $common=@('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/win32icon:build\setup.ico','/resource:..\LICENSE,LICENSE','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Setup.cs','SetupArt.cs')
    & $compiler /target:exe /define:PREVIEW /out:build\SetupPreview.exe @common
    if ($LASTEXITCODE) {throw 'Preview build failed'}
    & .\build\SetupPreview.exe
    if ($LASTEXITCODE) {throw 'Preview failed'}
    $version = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath .\build\SetupPreview.exe).Path).Version.ToString(3)
    $appVersion = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $output).Path).Version.ToString(3)
    if ($version -ne $appVersion) { throw "Setup version $version differs from app version $appVersion" }
    $installer = "..\CodexQuota-Setup-v$version.exe"
    & $compiler /target:winexe /resource:build\CodexQuota.msi,CodexQuota.msi "/out:$installer" @common
    if ($LASTEXITCODE) {throw 'Setup build failed'}
    Get-Item -LiteralPath $installer | Select-Object FullName,Length
} finally { Pop-Location }

