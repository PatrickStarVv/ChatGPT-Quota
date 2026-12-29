$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
Push-Location -LiteralPath $src
try {
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $client=New-Object -ComObject WindowsInstaller.Installer
    $testId='{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}'
    # Give each run private test keys.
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
    $compilerArgs=@('/nologo','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
    $exe=Join-Path $bin 'ChatGPT-Quota.exe'
    $legacyExe=Join-Path $bin 'CodexQuota.exe'
    $testPackage=Join-Path $fixture 'package.ps1'
    $source=Join-Path $fixture 'Tray.cs'
    $msi=Join-Path $bin 'TestOnly.msi'
    $oldDir=Join-Path $fixture 'old'
    [void][IO.Directory]::CreateDirectory($oldDir)
    $oldMsi=Join-Path $oldDir 'TestOnly.msi'
    Set-Content -LiteralPath $source -Encoding UTF8 -Value @'
using System.Diagnostics;
using System.Threading;
class Legacy {
    static void Main(string[] args) {
        using(var self=Process.GetCurrentProcess())
        using(var stop=new EventWaitHandle(false,EventResetMode.AutoReset,
                  args.Length==0 ? @"Local\CodexQuota.Exit."+self.Id : args[0]))
            stop.WaitOne(90000);
    }
}
'@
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
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage -TestPreviousLayout
    if ($LASTEXITCODE) { throw 'Legacy MSI failed' }
    Copy-Item -LiteralPath $msi -Destination $oldMsi -Force
    $tray=(Get-Content -Raw -Encoding UTF8 -LiteralPath .\Tray.cs).Replace('Local\ChatGPTQuotaTray.v1','Local\ChatGPTQuotaTray.UpdateTest').Replace('tray.Visible=true;', 'tray.Visible=false;').Replace('Query.Read(token)', 'new Snapshot { Error="Test" }').Replace('Software\ChatGPT-Quota',$settings)
    $tray=$tray.Replace('Software\Microsoft\Windows\CurrentVersion\Run',$settings).Replace('const string StartupName = "ChatGPT-Quota";','const string StartupName = "ChatGPTQuotaTrayPackageTest";')
    if($tray.Contains('\CurrentVersion\Run') -or $tray.Contains('Software\ChatGPT-Quota')) {throw 'Tray registry isolation failed'}
    if(!$tray.Contains($settings) -or $tray.Contains('Query.Read(') -or !$tray.Contains('new Snapshot { Error="Test" }') -or $tray.Contains('tray.Visible=true;') -or !$tray.Contains('Local\ChatGPTQuotaTray.UpdateTest')) {throw 'Test isolation failure'}
    Set-Content -LiteralPath $source -Encoding UTF8 -Value $tray
    # Only the isolated tray accepts automated choices. The production dialog always requires a real click.
    $uiSource=Join-Path $fixture 'TestDialog.cs'
    $maintenance=(Get-Content -Raw -Encoding UTF8 -LiteralPath .\Maintenance.cs).Replace('{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}',$testId).Replace('{401AFB17-18CD-4994-8F1F-FD7707907603}','{A1DF5EDB-2AE8-4753-96A6-C214B4FF405A}').Replace('Local\ChatGPTQuota.Setup','Local\ChatGPTQuota.UpdateTest.Setup').Replace('Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)','Path.GetDirectoryName(exe)')
    $maintenance=$maintenance.Replace('Software\Microsoft\Windows\CurrentVersion\Run',$settings).Replace('const string StartupName = "ChatGPT-Quota";','const string StartupName = "ChatGPTQuotaTrayPackageTest";').Replace('Software\ChatGPT-Quota',$settings).Replace('@"Software\"+LegacySetting','@"'+$oldSettings+'"')
    if($maintenance.Contains('\CurrentVersion\Run') -or $maintenance.Contains('Software\ChatGPT-Quota') -or !$maintenance.Contains($oldSettings) -or !$maintenance.Contains('ChatGPTQuotaTrayPackageTest')) {throw 'Maintenance registry isolation failed'}
    $click=@'
                        dialog.Opacity=0;
                        dialog.ShowInTaskbar=false;
                        string choice=Environment.GetEnvironmentVariable("QUOTA_TEST_CHOICE");
                        string receipt=Environment.GetEnvironmentVariable("QUOTA_TEST_RECEIPT");
                        int attempts=0;
                        var originalSize=dialog.ClientSize;
                        dialog.ControlAdded+=delegate(object sender,ControlEventArgs args) {
                            if(args.Control.Name!="Result") return;
                            dialog.BeginInvoke((Action)delegate {
                                var page=args.Control;
                                var primary=(Button)page.Controls["Primary"];
                                bool failed=choice=="fail";
                                if(dialog.ClientSize!=originalSize || !page.Visible ||
                                   page.Controls["Heading"].Text!=(failed ? "卸载失败" : "卸载完成") ||
                                   primary.Text!=(failed ? "重试" : "完成")) Environment.Exit(11);
                                if(failed && ++attempts==1) {primary.PerformClick();return;}
                                if(failed) {
                                    ((Button)page.Controls["Back"]).PerformClick();
                                    if(!confirm.Visible || !confirm.Enabled || !clear.Checked) Environment.Exit(12);
                                    cancel.PerformClick();
                                } else {
                                    if(page.Controls["Message"].Text!=(choice=="keep" ? "小组件设置已保留。" : "小组件设置已清除。"))
                                        Environment.Exit(13);
                                    primary.PerformClick();
                                }
                                File.WriteAllText(receipt+".result",choice);
                            });
                        };
                        dialog.Shown+=delegate {
                            if(!clear.Checked || dialog.CancelButton==null) Environment.Exit(10);
                            File.WriteAllText(receipt+".tmp",Application.ExecutablePath);
                            File.Move(receipt+".tmp",receipt);
                            if(choice=="keep") clear.Checked=false;
                            if(choice!="keep" && choice!="remove" && choice!="fail") { ((Button)dialog.CancelButton).PerformClick(); return; }
                            confirm.PerformClick();
                        };
                        dialog.ShowDialog();
'@
    $maintenance=$maintenance.Replace('dialog.ShowDialog();',$click).Replace('MessageBox.Show(e.Message,DisplayName,MessageBoxButtons.OK,MessageBoxIcon.Warning);','Console.Error.WriteLine(e.Message);')
    $maintenance=$maintenance.Replace('()=>RemoveProduct(links.Options(true,false))','()=>Environment.GetEnvironmentVariable("QUOTA_TEST_CHOICE")=="fail" ? 1603 : RemoveProduct(links.Options(true,false))')
    if (!$maintenance.Contains(' ? 1603 : RemoveProduct') -or !$maintenance.Contains($testId) -or !$maintenance.Contains('QUOTA_TEST_CHOICE') -or $maintenance.Contains('15657FE8') -or $maintenance.Contains('SpecialFolder.DesktopDirectory')) {throw 'Wrong uninstall fixture'}
    Set-Content -LiteralPath $uiSource -Encoding UTF8 -Value $maintenance
    & $compiler /target:winexe /win32icon:build\widget.ico "/out:$exe" @compilerArgs $source $uiSource /define:NO_UPDATE_CHECK,TRAY Quota.cs Display.cs Channels.cs NewYear.cs SetupArt.cs Updates.cs /resource:art\Friends.png,Friends.png
    if ($LASTEXITCODE) { throw 'Tray build failed' }
    # v1.7.1 introduced the Uninstall link and the per-user Apps entry.
    $previous=@{}
    foreach ($version in '1.6.0','1.7.0','1.7.2') {
        $versionDir=Join-Path $fixture $version
        [void][IO.Directory]::CreateDirectory($versionDir)
        $previous[$version]=Join-Path $versionDir 'TestOnly.msi'
        $priorPkg=$pkg -replace "'ProductVersion' '[0-9.]+'","'ProductVersion' '$version'"
        if (!$priorPkg.Contains("'ProductVersion' '$version'")) { throw "Failed to set version $version" }
        Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $priorPkg
        $options=if([version]$version -lt [version]'1.7.1') { '-TestPreviousLayout' }
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage $options
        if ($LASTEXITCODE) { throw "v$version MSI failed" }
        Copy-Item -LiteralPath $msi -Destination $previous[$version] -Force
    }
    Set-Content -LiteralPath $testPackage -Encoding UTF8 -Value $pkg
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $testPackage -TestPackage
    if ($LASTEXITCODE) { throw 'New MSI failed' }
    $check=Join-Path $fixture 'UpdateTests.exe'
    & $compiler /target:exe "/out:$check" /main:ChatGPTQuotaSetup.UpdateTests @compilerArgs Setup.cs Maintenance.cs SetupArt.cs NewYear.cs /resource:art\Cover.jpg,Cover.jpg /resource:art\Treasure.jpg,Treasure.jpg ..\tests\UpdateTests.cs
    if ($LASTEXITCODE) { throw 'Test harness failed' }
    & $check $oldMsi $msi $runId $previous['1.6.0'] $previous['1.7.0'] $previous['1.7.2']
    if ($LASTEXITCODE) { throw 'Update test failed' }
    if ((Test-Path -LiteralPath "HKCU:\$settings") -or (Test-Path -LiteralPath "HKCU:\$oldSettings")) { throw 'Test registry cleanup failed' }
} finally { Pop-Location }

