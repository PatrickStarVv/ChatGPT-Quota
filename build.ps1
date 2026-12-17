param([switch]$Release)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Join-Path $PSScriptRoot 'src')
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $common = @('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Quota.cs','Display.cs','SetupArt.cs','Updates.cs','UpdatePackage.cs')
    $notes = @('ReleaseNotes.cs','/resource:..\.github\release-notes.md,release-notes.md')
    $common += $notes
    [void][System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'src\build'))
    if ($Release) {
        $pub = [Convert]::FromBase64String($env:UPDATE_PUBLIC_KEY)
        if ($pub.Length -ne 384) { throw 'Missing RSA-3072 public key' }
        [IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'src\build\update.pub'),$pub)
        $common += '/resource:build\update.pub,update.pub'
    }
    & $compiler /target:exe /out:build\Tests.exe @common ..\tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\build\Tests.exe build\preview.png
    if ($LASTEXITCODE) { throw 'Test failed' }
    & $compiler /nologo /target:exe /define:ARTBUILD /out:build\SetupArt.exe /r:System.Drawing.dll SetupArt.cs
    if ($LASTEXITCODE) {throw 'Icon tool build failed'}
    & .\build\SetupArt.exe
    if ($LASTEXITCODE) {throw 'Icon generation failed'}
    $output = 'build\ChatGPT-Quota.exe'
    & $compiler /target:winexe /win32icon:build\widget.ico /resource:..\LICENSE,LICENSE "/out:$output" @common Tray.cs
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    if ($Release) {
        $app=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $output).Path))
        $keyStream=$app.GetManifestResourceStream('update.pub')
        if (!$keyStream) { throw 'Widget public key missing' }
        try {
            if ((Get-FileHash -InputStream $keyStream).Hash -cne (Get-FileHash -LiteralPath .\build\update.pub).Hash) {
                throw 'Widget public key mismatch'
            }
        } finally { $keyStream.Dispose() }
    }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
    if ($LASTEXITCODE) {throw 'MSI build failed'}
    $common=@('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/win32icon:build\setup.ico','/resource:..\LICENSE,LICENSE','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Setup.cs','SetupArt.cs')
    $common += $notes
    & $compiler /target:exe /define:PREVIEW /out:build\SetupPreview.exe @common
    if ($LASTEXITCODE) {throw 'Preview build failed'}
    & .\build\SetupPreview.exe
    if ($LASTEXITCODE) {throw 'Preview failed'}
    $version = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath .\build\SetupPreview.exe).Path).Version.ToString(3)
    $appVersion = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $output).Path).Version.ToString(3)
    if ($version -ne $appVersion) { throw "Setup version $version differs from app version $appVersion" }
    $installer = if ($Release) {"..\ChatGPT-Quota-Setup-v$version.exe"} else {"build\ChatGPT-Quota-Setup-v$version-local.exe"}
    & $compiler /target:winexe /resource:build\ChatGPT-Quota.msi,ChatGPT-Quota.msi "/out:$installer" @common
    if ($LASTEXITCODE) {throw 'Setup build failed'}
    Get-Item -LiteralPath $installer | Select-Object FullName,Length
} finally { Pop-Location }

