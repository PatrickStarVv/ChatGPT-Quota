param([switch]$Publish, [string]$Notes, [string]$ReleaseName)
$ErrorActionPreference = 'Stop'

if ($Publish -and [string]::IsNullOrWhiteSpace($Notes)) { throw 'Supply release notes with -Publish -Notes "..."' }
if (!$Publish -and ($PSBoundParameters.ContainsKey('Notes') -or $PSBoundParameters.ContainsKey('ReleaseName'))) {
    throw '-Notes and -ReleaseName require -Publish.'
}

function Get-ReleaseCommit {
    $branch = git -C $PSScriptRoot branch --show-current
    if ($LASTEXITCODE -or $branch -cne 'main') { throw 'Publish from main only.' }
    $status = git -C $PSScriptRoot status --porcelain
    if ($LASTEXITCODE -or $status) { throw 'Commit the intended changes before publishing.' }
    $commit = git -C $PSScriptRoot rev-parse HEAD
    if ($LASTEXITCODE -or !$commit) { throw 'Missing source commit.' }
    return $commit
}

if ($Publish) {
    $commit = Get-ReleaseCommit
    $repo = 'PatrickStarVv/ChatGPT-Quota'
    $remote = git -C $PSScriptRoot remote get-url --push --all origin
    if ($LASTEXITCODE -or @($remote).Count -ne 1 -or $remote -notin @("https://github.com/$repo.git","git@github.com:$repo.git")) {
        throw 'Check the origin push destination.'
    }
    $gh = (Get-Command gh.exe -ErrorAction SilentlyContinue).Source
    if (!$gh) { $gh = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe' }
    $latest = & $gh release view -R $repo --json tagName --jq .tagName
    if ($LASTEXITCODE -or $latest -notmatch '^v\d+\.\d+\.\d+$') { throw 'Check gh login and the current release.' }
}

Push-Location -LiteralPath (Join-Path $PSScriptRoot 'src')
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $common = @('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Quota.cs','Display.cs','Channels.cs','SetupArt.cs','NewYear.cs','Updates.cs',
        '/resource:art\Friends.png,Friends.png','/resource:art\Props.png,Props.png')
    foreach($image in Get-ChildItem -LiteralPath .\art -Filter '0*.jpg' -File) {
        $common+="/resource:art\$($image.Name),$($image.Name)"
    }
    [void][System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'src\build'))
    & $compiler /target:exe /out:build\Tests.exe @common ..\tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\build\Tests.exe build\preview.png
    if ($LASTEXITCODE) { throw 'Test failed' }
    & $compiler /nologo /target:exe /define:ARTBUILD /out:build\SetupArt.exe /r:System.Drawing.dll /codepage:65001 SetupArt.cs NewYear.cs
    if ($LASTEXITCODE) {throw 'Icon tool build failed'}
    & .\build\SetupArt.exe
    if ($LASTEXITCODE) {throw 'Icon generation failed'}
    $output = 'build\ChatGPT-Quota.exe'
    & $compiler /target:winexe /win32icon:build\widget.ico /resource:..\LICENSE,LICENSE "/out:$output" @common /define:TRAY Tray.cs Maintenance.cs
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
    if ($LASTEXITCODE) {throw 'MSI build failed'}
    $common=@('/nologo','/optimize+','/codepage:65001','/win32manifest:app.manifest','/win32icon:build\setup.ico','/resource:..\LICENSE,LICENSE','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','Setup.cs','Maintenance.cs','SetupArt.cs','NewYear.cs','/resource:art\Cover.jpg,Cover.jpg','/resource:art\Treasure.jpg,Treasure.jpg')
    & $compiler /target:exe /define:PREVIEW /out:build\SetupPreview.exe @common
    if ($LASTEXITCODE) {throw 'Preview build failed'}
    & .\build\SetupPreview.exe
    if ($LASTEXITCODE) {throw 'Preview failed'}
    $version = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath .\build\SetupPreview.exe).Path).Version.ToString(3)
    $appVersion = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $output).Path).Version.ToString(3)
    if ($version -ne $appVersion) { throw "Setup version $version differs from app version $appVersion" }
    if (!(Select-String -LiteralPath .\package.ps1 -SimpleMatch "'ProductVersion' '$version'") -or
        ([xml](Get-Content -LiteralPath .\app.manifest -Raw)).assembly.assemblyIdentity.version -ne "$version.0") {
        throw 'MSI or manifest version differs from setup'
    }
    $installer = Join-Path $PSScriptRoot "ChatGPT-Quota-Setup-v$version.exe"
    & $compiler /target:winexe /resource:build\ChatGPT-Quota.msi,ChatGPT-Quota.msi "/out:$installer" @common
    if ($LASTEXITCODE) {throw 'Setup build failed'}
    Get-Item -LiteralPath $installer | Select-Object FullName,Length
} finally { Pop-Location }

if (!$Publish) { return }

$tag = "v$version"
if ([version]$version -le [version]$latest.Substring(1)) { throw "Version must be newer than $latest." }
$ref = git -C $PSScriptRoot ls-remote origin "refs/tags/$tag"
if ($LASTEXITCODE -or $ref) { throw "Cannot confirm that $tag is unused." }
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tests\test-update.ps1')
if ($LASTEXITCODE) { throw 'Installer tests failed.' }
if ((Get-ReleaseCommit) -ne $commit) { throw 'Source changed during the build.' }
$digest = (Get-FileHash -Algorithm SHA256 -LiteralPath $installer).Hash
git -C $PSScriptRoot -c push.followTags=false push origin "$($commit):refs/heads/main"
if ($LASTEXITCODE) { throw 'Source push failed.' }
$head = & $gh api "repos/$repo/commits/main" --jq .sha
if ($LASTEXITCODE -or $head -ne $commit) { throw 'Remote main differs from the tested commit.' }
# Preserve Chinese text, quotes and Markdown when piping notes from Windows PowerShell.
$OutputEncoding = [Text.UTF8Encoding]::new($false)
$title = "ChatGPT Quota $tag"
if (![string]::IsNullOrWhiteSpace($ReleaseName)) { $title += " $([char]0xB7) $($ReleaseName.Trim())" }
$Notes.Trim() | & $gh release create $tag $installer -R $repo --target $commit --title $title --notes-file - --latest
if ($LASTEXITCODE) { throw "Check GitHub for an incomplete $tag release." }
$asset = & $gh api "repos/$repo/releases/latest" --jq '[.tag_name,.assets[0].name,.assets[0].digest] | @tsv'
if ($LASTEXITCODE -or $asset -ne "$tag`t$([IO.Path]::GetFileName($installer))`tsha256:$digest") {
    throw "Release created, but the published installer could not be verified. Check $tag."
}
Write-Output "Verified $tag ($commit), SHA-256 $digest"
