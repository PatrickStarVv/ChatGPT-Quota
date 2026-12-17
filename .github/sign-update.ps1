param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$OutputFile
)
$ErrorActionPreference='Stop'
$encoded=$env:UPDATE_PRIVATE_KEY
$env:UPDATE_PRIVATE_KEY=$null
if (!$encoded -or !$env:UPDATE_PUBLIC_KEY) {throw 'Missing release signing keys'}
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {throw 'Invalid release tag'}
$version=$Tag.Substring(1)
$asset=Get-Item -LiteralPath $Installer
if ($asset.Name -cne "ChatGPT-Quota-Setup-$Tag.exe" -or $asset.Length -gt 8MB -or
    [Reflection.AssemblyName]::GetAssemblyName($asset.FullName).Version.ToString(3) -cne $version) {
    throw 'Installer does not match tag'
}
$private=[Convert]::FromBase64String($encoded)
$encoded=$null
try {
    $key=[Security.Cryptography.CngKey]::Import($private,[Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
    $rsa=[Security.Cryptography.RSACng]::new($key)
    if ($rsa.KeySize -ne 3072 -or [Convert]::ToBase64String($rsa.ExportParameters($false).Modulus) -cne $env:UPDATE_PUBLIC_KEY -or
        [Convert]::ToBase64String($rsa.ExportParameters($false).Exponent) -cne 'AQAB') {throw 'Signing key mismatch'}
    $sha=[Security.Cryptography.SHA256]::Create()
    $file=[IO.File]::OpenRead($asset.FullName)
    $digest=[Convert]::ToBase64String($sha.ComputeHash($file))
    $message=[Text.Encoding]::ASCII.GetBytes("ChatGPTQuota/v1`n$version`n$($file.Length)`n$digest")
    $alg=[Security.Cryptography.HashAlgorithmName]::SHA256
    $pad=[Security.Cryptography.RSASignaturePadding]::Pkcs1
    $signature=$rsa.SignData($message,$alg,$pad)
    if (!$rsa.VerifyData($message,$signature,$alg,$pad)) {throw 'Self-check failed'}
    $notes=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'release-notes.md')).Trim()
    if (!$notes -or $notes.Contains('ChatGPTQuota-RSA-v1') -or $notes.Length -gt 8000) { throw 'Invalid notes' }
    $body=$notes+"`n`n<!-- ChatGPTQuota-RSA-v1 "+[Convert]::ToBase64String($signature)+" -->`n"
    [IO.File]::WriteAllText($OutputFile,$body,[Text.UTF8Encoding]::new($false))
} finally {
    [Array]::Clear($private,0,$private.Length)
    foreach($obj in @($file,$sha,$rsa,$key)) {if($null -ne $obj){$obj.Dispose()}}
}
