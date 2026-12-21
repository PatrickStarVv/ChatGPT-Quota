param([switch]$TestPackage,[switch]$TestPreviousLayout)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest

function Invoke-InstallerMember($Object, [string]$Name, [object[]]$Parameters=@(), [string]$Kind='InvokeMethod') {
    for ($j=0;$j -lt $Parameters.Length;$j++) {
        if ($null -ne $Parameters[$j]) { $Parameters[$j]=$Parameters[$j].PSObject.BaseObject }
    }
    try { $Object.GetType().InvokeMember($Name,$Kind,$null,$Object,$Parameters) }
    catch { throw "Installer member $Name ($Parameters): $_" }
}
function Invoke-InstallerSql([string]$Sql, $Record=$null) {
    $view=Invoke-InstallerMember $database 'OpenView' @($Sql)
    try {
        if ($null -eq $Record) { Invoke-InstallerMember $view 'Execute' }
        else { Invoke-InstallerMember $view 'Execute' @($Record) }
    } catch { throw "SQL error $Sql $_" }
    finally { Invoke-InstallerMember $view 'Close' }
}
function Add-InstallerRow([string]$Table,[string]$Columns,[object[]]$Values) {
    $record=Invoke-InstallerMember $installer 'CreateRecord' @($Values.Length)
    $i=0
    foreach($value in $Values) {
        $i++
        if ($null -eq $value) {continue}
        if ($value -is [System.IO.FileInfo]) {
            Invoke-InstallerMember $record 'SetStream' @($i,$value.FullName)
        } elseif ($value -is [int]) {
            Invoke-InstallerMember $record 'IntegerData' @($i,$value) 'SetProperty'
        } else {
            Invoke-InstallerMember $record 'StringData' @($i,[string]$value) 'SetProperty'
        }
    }
    $params=('?,'*$Values.Length).TrimEnd(',')
    $fields=''+[char]96+$Columns.Replace(',',([string][char]96+','+[char]96))+[char]96
    Invoke-InstallerSql ('INSERT INTO '+[char]96+$Table+[char]96+' ('+$fields+') VALUES ('+$params+')') $record
}
function Add-InstallerProperty([string]$Name,[string]$Value) {
    Add-InstallerRow 'Property' 'Property,Value' @($Name,$Value)
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $build=Join-Path $PSScriptRoot 'build'
    $exe=Get-Item -LiteralPath (Join-Path $build 'ChatGPT-Quota.exe')
    $msi=Join-Path $build 'ChatGPT-Quota.msi'
    $product='{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}'
    $component='{401AFB17-18CD-4994-8F1F-FD7707907603}'
    $startup='{85642BB7-D344-4612-9D9D-B0959BC50CDC}'
    $desktop='{48C27EA7-FB37-4B29-AE99-523D8B96BA31}'
    $desktopFolder='DesktopFolder'
    $settings='Software\ChatGPT-Quota'
    $name='ChatGPT Quota'
    $runName='ChatGPT-Quota'
    if ($TestPackage) {
        $msi=Join-Path $build 'TestOnly.msi'
        $product='{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}'
        $component='{A1DF5EDB-2AE8-4753-96A6-C214B4FF405A}'
        $startup='{8C1459ED-C2E8-43EB-93EE-9FDABE304844}'
        $desktop='{8FD37A1E-CA6A-419A-899E-AF12C2302A40}'
        $desktopFolder='INSTALLDIR'
        $settings='Software\ChatGPTQuotaPackageTest'
        $name='ChatGPTQuotaPackageTest'
        $runName='ChatGPTQuotaTrayPackageTest'
    }
    $withUninstallLink = !($TestPackage -and $TestPreviousLayout)
    $cab=Join-Path $build 'payload.cab'
    # CAB members match MSI File identifiers, which cannot contain a hyphen.
    $member=Join-Path $build 'WidgetExe'
    Copy-Item -LiteralPath $exe.FullName -Destination $member
    try {
        & "$env:windir\System32\makecab.exe" /D CompressionType=MSZIP $member $cab | Out-Null
        if ($LASTEXITCODE) {throw 'Could not build the cabinet'}
    } finally { [IO.File]::Delete($member) }
    $installer=New-Object -ComObject WindowsInstaller.Installer
    $database=Invoke-InstallerMember $installer 'OpenDatabase' @($msi,3)
    # Keep the same MSI code page as the initial 1.6.0 builds.
    $codepageFile=Join-Path $build 'codepage.idt'
    [IO.File]::WriteAllText($codepageFile,"`r`n`r`n936`t_ForceCodepage`r`n",[Text.Encoding]::ASCII)
    try { Invoke-InstallerMember $database 'Import' @($build,'codepage.idt') }
    finally { [IO.File]::Delete($codepageFile) }
    $summary=Invoke-InstallerMember $database 'SummaryInformation' @(16) 'GetProperty'
    $properties=@{1=936;2='Installation Database';3=$name;4='ChatGPT Quota';7='Intel;1033';9=([guid]::NewGuid().ToString('B').ToUpperInvariant());14=300;15=10;18='ChatGPT Quota Builder';19=2}
    foreach ($id in $properties.Keys) { Invoke-InstallerMember $summary 'Property' @($id,$properties[$id]) 'SetProperty' }
    Invoke-InstallerMember $summary 'Persist'
    $tables=@'
CREATE TABLE ~Property~ (~Property~ CHAR(72) NOT NULL, ~Value~ CHAR(0) NOT NULL LOCALIZABLE PRIMARY KEY ~Property~)
CREATE TABLE ~Directory~ (~Directory~ CHAR(72) NOT NULL, ~Directory_Parent~ CHAR(72), ~DefaultDir~ CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY ~Directory~)
CREATE TABLE ~Feature~ (~Feature~ CHAR(38) NOT NULL, ~Feature_Parent~ CHAR(38), ~Title~ CHAR(64) LOCALIZABLE, ~Description~ CHAR(255) LOCALIZABLE, ~Display~ SHORT, ~Level~ SHORT NOT NULL, ~Directory_~ CHAR(72), ~Attributes~ SHORT NOT NULL PRIMARY KEY ~Feature~)
CREATE TABLE ~Component~ (~Component~ CHAR(72) NOT NULL, ~ComponentId~ CHAR(38), ~Directory_~ CHAR(72) NOT NULL, ~Attributes~ SHORT NOT NULL, ~Condition~ CHAR(255), ~KeyPath~ CHAR(72) PRIMARY KEY ~Component~)
CREATE TABLE ~FeatureComponents~ (~Feature_~ CHAR(38) NOT NULL, ~Component_~ CHAR(72) NOT NULL PRIMARY KEY ~Feature_~, ~Component_~)
CREATE TABLE ~File~ (~File~ CHAR(72) NOT NULL, ~Component_~ CHAR(72) NOT NULL, ~FileName~ CHAR(255) NOT NULL LOCALIZABLE, ~FileSize~ LONG NOT NULL, ~Version~ CHAR(72), ~Language~ CHAR(20), ~Attributes~ SHORT, ~Sequence~ SHORT NOT NULL PRIMARY KEY ~File~)
CREATE TABLE ~Media~ (~DiskId~ SHORT NOT NULL, ~LastSequence~ SHORT NOT NULL, ~DiskPrompt~ CHAR(64) LOCALIZABLE, ~Cabinet~ CHAR(255), ~VolumeLabel~ CHAR(32), ~Source~ CHAR(72) PRIMARY KEY ~DiskId~)
CREATE TABLE ~Registry~ (~Registry~ CHAR(72) NOT NULL, ~Root~ SHORT NOT NULL, ~Key~ CHAR(255) NOT NULL LOCALIZABLE, ~Name~ CHAR(255) LOCALIZABLE, ~Value~ CHAR(0) LOCALIZABLE, ~Component_~ CHAR(72) NOT NULL PRIMARY KEY ~Registry~)
CREATE TABLE ~InstallExecuteSequence~ (~Action~ CHAR(72) NOT NULL, ~Condition~ CHAR(255), ~Sequence~ SHORT PRIMARY KEY ~Action~)
CREATE TABLE ~Icon~ (~Name~ CHAR(72) NOT NULL, ~Data~ OBJECT NOT NULL PRIMARY KEY ~Name~)
CREATE TABLE ~Shortcut~ (~Shortcut~ CHAR(72) NOT NULL, ~Directory_~ CHAR(72) NOT NULL, ~Name~ CHAR(128) NOT NULL LOCALIZABLE, ~Component_~ CHAR(72) NOT NULL, ~Target~ CHAR(72) NOT NULL, ~Arguments~ CHAR(255), ~Description~ CHAR(255) LOCALIZABLE, ~Hotkey~ SHORT, ~Icon_~ CHAR(72), ~IconIndex~ SHORT, ~ShowCmd~ SHORT, ~WkDir~ CHAR(72) PRIMARY KEY ~Shortcut~)
'@
    foreach ($sql in $tables.Split([char]10)) { Invoke-InstallerSql ($sql.Trim().Replace([char]126,[char]96)) }
    Add-InstallerProperty 'ProductCode' $product
    Add-InstallerProperty 'ProductName' $name
    Add-InstallerProperty 'ProductLanguage' '1033'
    Add-InstallerProperty 'Manufacturer' 'ChatGPT Quota'
    Add-InstallerProperty 'ProductVersion' '1.7.2'
    Add-InstallerProperty 'ARPNOMODIFY' '1'
    Add-InstallerProperty 'ARPNOREPAIR' '1'
    Add-InstallerProperty 'ARPPRODUCTICON' 'Quota.ico'
    Add-InstallerProperty 'INSTALLLEVEL' '1'
    Add-InstallerProperty 'SecureCustomProperties' 'INSTALLDIR;AUTOSTART;DESKTOPSHORTCUT'
    Add-InstallerRow 'Directory' 'Directory,DefaultDir' @('TARGETDIR','SourceDir')
    Add-InstallerRow 'Directory' 'Directory,Directory_Parent,DefaultDir' @('LocalAppDataFolder','TARGETDIR','.')
    Add-InstallerRow 'Directory' 'Directory,Directory_Parent,DefaultDir' @('INSTALLDIR','LocalAppDataFolder','CHATGP~1|ChatGPT-Quota')
    if (!$TestPackage) { Add-InstallerRow 'Directory' 'Directory,Directory_Parent,DefaultDir' @('DesktopFolder','TARGETDIR','.') }
    Add-InstallerRow 'Feature' 'Feature,Title,Display,Level,Attributes' @('Main',$name,1,1,0)
    Add-InstallerRow 'Component' 'Component,ComponentId,Directory_,Attributes,KeyPath' @('App',$component,'INSTALLDIR',0,'WidgetExe')
    Add-InstallerRow 'Component' 'Component,ComponentId,Directory_,Attributes,Condition,KeyPath' @('Startup',$startup,'INSTALLDIR',4,'AUTOSTART = "1"','StartEntry')
    # Registry key path (4) + transitive (64) so upgrades can add or remove the shortcut.
    Add-InstallerRow 'Component' 'Component,ComponentId,Directory_,Attributes,Condition,KeyPath' @('DesktopLink',$desktop,'INSTALLDIR',68,'DESKTOPSHORTCUT = "1"','LinkSetting')
    Add-InstallerRow 'Registry' 'Registry,Root,Key,Name,Value,Component_' @('LinkSetting',1,$settings,'DesktopShortcut','#1','DesktopLink')
    Add-InstallerRow 'Shortcut' 'Shortcut,Directory_,Name,Component_,Target,WkDir' @('QuotaLink',$desktopFolder,'CHATGP~1|ChatGPT Quota','DesktopLink','[#WidgetExe]','INSTALLDIR')
    foreach ($part in 'App','Startup','DesktopLink') { Add-InstallerRow 'FeatureComponents' 'Feature_,Component_' @('Main',$part) }
    Add-InstallerRow 'File' 'File,Component_,FileName,FileSize,Attributes,Sequence' @('WidgetExe','App','CHATGP~1.EXE|ChatGPT-Quota.exe',[int]$exe.Length,16384,1)
    Add-InstallerRow 'Media' 'DiskId,LastSequence,Cabinet' @(1,1,'#payload.cab')
    $key='Software\Microsoft\Windows\CurrentVersion\Run'
    if ($TestPackage) { $key=$settings }
    Add-InstallerRow 'Registry' 'Registry,Root,Key,Name,Value,Component_' @('StartEntry',1,$key,$runName,'"[#WidgetExe]"','Startup')
    Add-InstallerRow '_Streams' 'Name,Data' @('payload.cab',(Get-Item -LiteralPath $cab))
    Add-InstallerRow 'Icon' 'Name,Data' @('Quota.ico',(Get-Item -LiteralPath (Join-Path $build 'program.ico')))
    $actions=@('CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','ProcessComponents','UnpublishFeatures','RemoveRegistryValues','RemoveShortcuts','RemoveFiles','RemoveFolders','InstallFiles','CreateShortcuts','WriteRegistryValues','RegisterUser','RegisterProduct','PublishFeatures','PublishProduct','InstallFinalize')
    $index=0
    foreach($action in $actions) {
        $index+=100
        if ($action -eq 'RemoveShortcuts') {
            Add-InstallerRow 'InstallExecuteSequence' 'Action,Condition,Sequence' @($action,'DESKTOPSHORTCUT <> "keep"',$index)
        } else {
            Add-InstallerRow 'InstallExecuteSequence' 'Action,Sequence' @($action,$index)
        }
    }
    if ($withUninstallLink) {
        # One visible per-user entry. MSI still owns the files and rollback data.
        Add-InstallerProperty 'ARPSYSTEMCOMPONENT' '1'
        $arpKey='Software\Microsoft\Windows\CurrentVersion\Uninstall\ChatGPT-Quota'
        if ($TestPackage) { $arpKey='Software\Microsoft\Windows\CurrentVersion\Uninstall\'+$name }
        $entry=@{
            DisplayName=$name; DisplayVersion='[ProductVersion]'; Publisher='ChatGPT Quota'
            DisplayIcon='"[#WidgetExe]",0'; InstallLocation='[INSTALLDIR]'
            UninstallString='"[#WidgetExe]" --uninstall'; NoModify='#1'; NoRepair='#1'
        }
        foreach ($field in $entry.Keys) {
            Add-InstallerRow 'Registry' 'Registry,Root,Key,Name,Value,Component_' @(('Arp'+$field),1,$arpKey,$field,$entry[$field],'App')
        }
        Add-InstallerRow 'Shortcut' 'Shortcut,Directory_,Name,Component_,Target,Arguments,WkDir' @('UninstallLink','INSTALLDIR','UNINST~1|Uninstall','App','[#WidgetExe]','--uninstall','SystemFolder')
    }
    Invoke-InstallerMember $database 'Commit'
    [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)
    [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
    Get-Item -LiteralPath $msi | Select-Object FullName,Length
} finally { Pop-Location }
