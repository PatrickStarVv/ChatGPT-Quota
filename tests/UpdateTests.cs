using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace ChatGPTQuotaSetup
{
    // Run only against the isolated MSI test product created by test-update.ps1.
    internal static class UpdateTests
    {
        const string Product="{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}";
        const string Legacy="1.5.1";
        static readonly string Dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Update Test");
        static readonly string OldDir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Old Test");
        static readonly string NewLink=Path.Combine(Dir,"ChatGPT Quota.lnk");
        static readonly string UninstallLink=Path.Combine(Dir,"Uninstall.lnk");
        static readonly string OldLink=Path.Combine(Dir,"CodexQuota.lnk");
        static readonly string FileName=Path.Combine(Dir,"ChatGPT-Quota.exe");
        static readonly string OldName=Path.Combine(Dir,"CodexQuota.exe");

        static int Msi(string options)
        {
            using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),
                    options+" /qn /norestart") {UseShellExecute=false,CreateNoWindow=true})) {
                p.WaitForExit();
                if(p.ExitCode!=0) Console.Error.WriteLine("Test MSI returned "+p.ExitCode);
                return p.ExitCode;
            }
        }
        static int Find(string target=null)
        {
            if(target==null) target=FileName;
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target))) {
                using(p) {
                    try {
                        if (!p.HasExited && String.Equals(p.MainModule.FileName,target,StringComparison.OrdinalIgnoreCase)) return p.Id;
                    } catch(InvalidOperationException) {}
                }
            }
            return 0;
        }
        static void Check(bool ok,string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("OK  "+label);
        }
        static void CheckSettings(string oldKey,string newKey)
        {
            using(var key=Registry.CurrentUser.CreateSubKey(newKey)) key.SetValue("Other","keep");
            using(var old=Registry.CurrentUser.CreateSubKey(oldKey)) {
                old.SetValue("UpdateCheckDays",7);
                old.SetValue("Other","keep");
            }
            using(var key=Registry.CurrentUser.CreateSubKey(newKey)) {
                key.SetValue("RefreshMinutes",2);
                key.SetValue("TrayWindowMinutes",300);
                key.SetValue("UpdateCheckDays",0);
                key.SetValue("LastUpdateCheck",1L);
                key.SetValue("UpdateRetryAt",2L,RegistryValueKind.QWord);
                key.SetValue("LatestVersion","1.6.0");
                key.SetValue("LatestNotes","1.6.0\nTest release notes");
                key.SetValue(NewYear.Setting,4,RegistryValueKind.DWord);
            }
            Setup.FinishSettings(oldKey,newKey,false);
            using(var key=Registry.CurrentUser.OpenSubKey(newKey))
                Check(Object.Equals(key.GetValue(NewYear.Setting),4),"reinstall keeps the selected New Year episode");
            using(var key=Registry.CurrentUser.OpenSubKey(newKey))
                Check(key.GetValue("UpdateCheckDays")==null && key.GetValue("LatestNotes")==null &&
                      Object.Equals(key.GetValue("TrayWindowMinutes"),300) &&
                      Object.Equals(key.GetValue("UpdateRetryAt"),2L) && key.GetValue("LastUpdateCheck")!=null,
                      "normal upgrade drops the obsolete interval and preserves timing and quota choice");
            Setup.ClearSettings(oldKey);
            Setup.ClearSettings(newKey);
            foreach(string name in new[]{oldKey,newKey}) {
                using(var key=Registry.CurrentUser.OpenSubKey(name))
                    Check(key!=null && key.ValueCount==1 && (string)key.GetValue("Other")=="keep",
                          "checked uninstall clears only known widget settings in "+(name==oldKey?"legacy":"current")+" key");
            }
        }
        static void CheckMissingChannel(string exe)
        {
            // The installer cannot see this private test channel. The fixture can still exit cleanly.
            string name=@"Local\QuotaTest.Stop."+Guid.NewGuid().ToString("N");
            using(var stop=new EventWaitHandle(false,EventResetMode.AutoReset,name))
            using(var old=Process.Start(new ProcessStartInfo(exe,name){UseShellExecute=false,CreateNoWindow=true})) {
                try {
                    bool blocked=false;
                    try {
                        Setup.ApplyChange(Dir,exe,false,false,delegate {
                            throw new InvalidOperationException("MSI must not run while the previous app is still open");
                        });
                    } catch(IOException e) { blocked=e.Message=="请退出小组件后重试。"; }
                    Check(blocked && !old.HasExited,"no exit channel prompts manual exit without killing the legacy app");
                } finally {
                    stop.Set();
                    Check(old.WaitForExit(5000),"legacy fixture exited on its own test signal");
                }
            }
        }
        const string UninstallRoot=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
        const string Entry=UninstallRoot+"ChatGPTQuotaPackageTest";
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiQueryProductState(string product);
        static void TestDialog(string command,string choice)
        {
            var info=new ProcessStartInfo(FileName,command) { UseShellExecute=false,CreateNoWindow=true,
                WorkingDirectory=Environment.SystemDirectory };
            info.EnvironmentVariables["QUOTA_TEST_CHOICE"]=choice;
            string receipt=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N")+".txt");
            info.EnvironmentVariables["QUOTA_TEST_RECEIPT"]=receipt;
            using(var p=Process.Start(info)) {
                Check(p.WaitForExit(15000) && p.ExitCode==0,"dialog completed: "+choice);
            }
            Check(SpinWait.SpinUntil(()=>File.Exists(receipt),8000),"confirmation shown: "+choice);
            string worker=File.ReadAllText(receipt);
            File.Delete(receipt);
            Check(Path.GetFileName(worker).StartsWith("ChatGPTQuota-Uninstall-") &&
                SpinWait.SpinUntil(()=>!File.Exists(worker),25000),"temporary uninstall worker removed: "+choice);
            if(choice!="cancel") {
                Check(File.Exists(receipt+".result") && File.ReadAllText(receipt+".result")==choice,
                      "inline result, buttons and setting choice: "+choice);
                File.Delete(receipt+".result");
            }
            if(choice=="cancel" || choice=="fail") return;
            Check(MsiQueryProductState(Product)==-1 && !File.Exists(FileName),"MSI completed and removed the executable");
            Check(Registry.CurrentUser.OpenSubKey(Entry)==null,"Apps entry removed");
        }
        static string CheckUninstallLink()
        {
            Check(File.Exists(UninstallLink),"Uninstall.lnk installed independently of the desktop link");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(UninstallLink);
            string target=link.TargetPath;
            string args=link.Arguments;
            Check(String.Equals(target,FileName,StringComparison.OrdinalIgnoreCase) && args=="--uninstall",
                  "shortcut points to installed app in uninstall mode");
            using(var key=Registry.CurrentUser.OpenSubKey(Entry))
                Check(key!=null && Object.Equals(key.GetValue("UninstallString"),"\""+FileName+"\" --uninstall") &&
                      Object.Equals(key.GetValue("DisplayVersion"),typeof(Setup).Assembly.GetName().Version.ToString(3)),"Windows settings runs the same command");
            using(var key=Registry.CurrentUser.OpenSubKey(UninstallRoot+Product))
                Check(key==null || Object.Equals(key.GetValue("SystemComponent"),1),"no duplicate MSI item");
            Console.WriteLine("Link size: "+new FileInfo(UninstallLink).Length+" bytes");
            return args;
        }
        static void CheckShortcut(bool expected)
        {
            // The test MSI redirects shortcuts into its private install directory.
            string path=NewLink;
            Check(File.Exists(path)==expected,"shortcut "+(expected?"present":"absent"));
            if(!expected) return;
            Check(Setup.TargetsWidget(path,FileName) && !Setup.TargetsWidget(path,OldName),
                  "detect existing widget shortcut and reject other targets");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(path);
            Check(String.Equals((string)link.TargetPath,FileName,StringComparison.OrdinalIgnoreCase)
                && String.IsNullOrEmpty((string)link.Arguments),"shortcut opens the installed widget");
            string icon=link.IconLocation;
            Check(String.IsNullOrEmpty(icon) || icon==",0" || icon==FileName+",0","shortcut uses the executable icon");
            using(var appIcon=System.Drawing.Icon.ExtractAssociatedIcon(FileName))
            using(var bitmap=appIcon.ToBitmap()) {
                var color=bitmap.GetPixel(bitmap.Width/2,bitmap.Height*3/4);
                using(var referenceIcon=SetupArt.Draw(bitmap.Width,false)) {
                    var sample=referenceIcon.GetPixel(bitmap.Width/2,bitmap.Height*3/4);
                    Check(color.A>200 && color.B>color.R+40 && Math.Abs(sample.R-color.R)<12 &&
                        Math.Abs(sample.G-color.G)<12 && Math.Abs(sample.B-color.B)<12,"installed New Year gauge matches the embedded artwork");
                }
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            try {
                Guid runId;
                if (args.Length!=6 || !Guid.TryParseExact(args[2],"N",out runId) || Directory.Exists(Dir) || Directory.Exists(OldDir))
                    throw new Exception("Expected five test packages, a run ID and fresh test directories");
                string OldSettings=@"Software\CodexQuotaPackageTest"+runId.ToString("N");
                string Settings=@"Software\ChatGPTQuotaPackageTest"+runId.ToString("N");
                Check(Setup.IsLegacy("1.5.1") && !Setup.IsLegacy("1.6.0") && !Setup.IsLegacy(null),"old filenames only before 1.6");
                Check(!Setup.IsLegacy("1.6.5") && !Setup.IsLegacy("1.7.0"),"same product updates in place from 1.6");
                string opt="INSTALLDIR=\""+Dir+"\" AUTOSTART=1";
                string withLink=opt+" DESKTOPSHORTCUT=1";
                string withoutLink=opt+" DESKTOPSHORTCUT=0";
                string previous=Path.Combine(OldDir,"CodexQuota.exe");
                string previousLink=Path.Combine(OldDir,"CodexQuota.lnk");
                string untouched=Path.Combine(OldDir,"keep.txt");
                Check(Msi("/i \""+args[0]+"\" "+withLink.Replace(Dir,OldDir))==0,"install legacy test package with old shortcut");
                bool installed=true;
                try {
                    CheckShortcut(false);
                    File.WriteAllText(untouched,"keep");
                    using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(OldSettings)) {
                        key.SetValue("RefreshMinutes",2);
                        key.SetValue("UpdateCheckDays",0);
                        key.SetValue("LastUpdateCheck",1L);
                        key.SetValue("UpdateRetryAt",2L,RegistryValueKind.QWord);
                        key.SetValue("LatestVersion","1.5.1");
                        key.SetValue("Other","keep");
                    }
                    Check(Setup.StartupEnabled(OldSettings,"CodexQuotaTrayPackageTest",previous) &&
                          !Setup.StartupEnabled(OldSettings,"CodexQuotaTrayPackageTest",FileName),
                          "startup must target the installed legacy executable");
                    var migration=new Setup.DesktopLinks(OldDir,previous);
                    Check(Setup.TargetsWidget(previousLink,previous) && migration.Selected && !migration.Conflict,
                          "upgrade detects old shortcut and executable");
                    CheckMissingChannel(previous);
                    using(var old=Process.Start(new ProcessStartInfo(previous){UseShellExecute=false,CreateNoWindow=true})) {
                        Check(SpinWait.SpinUntil(delegate {
                            EventWaitHandle signal;
                            if(!EventWaitHandle.TryOpenExisting(@"Local\CodexQuota.Exit."+old.Id,out signal)) return false;
                            signal.Dispose();
                            return true;
                        },5000),"legacy test process listening for normal exit");
                        bool rejected=false;
                        try {
                            Setup.ApplyChange(Dir,previous,false,true,delegate {
                                return Setup.InstallPackage(Product,args[1]+".missing",withLink,Legacy);
                            },delegate { Setup.FinishSettings(OldSettings,Settings,true); });
                        } catch(IOException) { rejected=true; }
                        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(OldSettings)) {
                            Check(rejected && old.HasExited && Find(previous)!=0 && File.Exists(previousLink)
                                && (int)key.GetValue("RefreshMinutes")==2 && (int)key.GetValue("UpdateCheckDays")==0,
                                "failed migration restores old app and keeps settings");
                        }
                        Setup.ApplyChange(Dir,previous,false,true,delegate {
                            Check(Find(previous)==0,"previous instance exited before MSI");
                            return Setup.InstallPackage(Product,args[1],opt+migration.Options(false,true),Legacy);
                        },delegate {
                            Setup.FinishSettings(OldSettings,Settings,true);
                            migration.Finish(false,true);
                        });
                    }
                    Check(!File.Exists(previousLink) && !File.Exists(previous) && File.ReadAllText(untouched)=="keep",
                          "migration removes old app and link but leaves unrelated files");
                    File.Delete(untouched);
                    Directory.Delete(OldDir,false);
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(OldSettings,true)) {
                        Check(key.ValueCount==1 && (string)key.GetValue("Other")=="keep","only widget settings removed");
                        key.DeleteValue("Other");
                    }
                    Setup.ClearSettings(OldSettings);
                    using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings)) {
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),2) && key.GetValue("UpdateCheckDays")==null,
                              "legacy refresh interval migrates without obsolete update frequency");
                        Check(key.GetValue("LastUpdateCheck")==null && key.GetValue("LatestVersion")==null &&
                              Object.Equals(key.GetValue("DesktopShortcut"),1),"migration discards update cache but keeps shortcut choice");
                        Check((string)key.GetValue("ChatGPTQuotaTrayPackageTest")=="\""+FileName+"\"","new app startup target");
                        key.SetValue("RefreshMinutes",10);
                        key.SetValue("TrayWindowMinutes",10080);
                    }
                    int fresh=Find();
                    Check(fresh!=0,"widget restarted after upgrade");
                    CheckShortcut(true);
                    using(var signal=EventWaitHandle.OpenExisting(@"Local\ChatGPTQuota.Exit."+fresh)) {
                        Check(signal!=null,"new version listening for exit");
                    }
                    bool failed=false;
                    try {
                        Setup.ApplyChange(Dir,FileName,false,true,delegate {
                            Check(Find()==0,"new instance exited before transaction");
                            return 1603;
                        });
                    } catch(IOException) { failed=true; }
                    Check(failed && Find()!=0 && Find()!=fresh,"simulated MSI failure restores the widget");
                    string sentinel=Path.Combine(Dir,"keep.txt");
                    File.WriteAllText(sentinel,"keep");
                    bool rolledBack=false;
                    try {
                        Setup.ApplyChange(Dir,FileName,false,true,delegate {
                            return Setup.ReplaceProduct(Product,args[1]+".missing",opt);
                        });
                    } catch(IOException) {rolledBack=true;}
                    Check(rolledBack && File.Exists(FileName) && Find()!=0,"missing update rejected before removal");
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return Setup.InstallPackage(Product,args[1],withoutLink,"1.7.0");});
                    CheckShortcut(false);
                    CheckUninstallLink();
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return Setup.ReplaceProduct(Product,args[1],withLink);});
                    CheckShortcut(true);
                    using(var testKey=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings)) {
                        Check((int)testKey.GetValue("RefreshMinutes")==10 && Object.Equals(testKey.GetValue("TrayWindowMinutes"),10080),
                              "post-migration maintenance keeps refresh and tray preferences");
                        Setup.SyncStartup(Settings,"ChatGPTQuotaTrayPackageTest",FileName,true);
                        Check((string)testKey.GetValue("ChatGPTQuotaTrayPackageTest")=="\""+FileName+"\"","startup setting preserved");
                        testKey.SetValue("ChatGPTQuotaTrayPackageTest",FileName);
                        Check(Setup.StartupEnabled(Settings,"ChatGPTQuotaTrayPackageTest",FileName),"unquoted startup target is recognized");
                        Setup.SyncStartup(Settings,"ChatGPTQuotaTrayPackageTest",FileName,false);
                        Check(testKey.GetValue("ChatGPTQuotaTrayPackageTest")==null &&
                              !Setup.StartupEnabled(Settings,"ChatGPTQuotaTrayPackageTest",FileName),"startup can be disabled");
                    }
                    Check(Find()!=0 && File.ReadAllText(sentinel)=="keep","clean update restarts and preserves unrelated files");
                    File.Delete(sentinel);
                    Setup.ApplyChange(Dir,FileName,false,false,delegate {return 0;});
                    Check(Find()==0,"unchecked launch option respected");
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return 0;});
                    Setup.ApplyChange(Dir,FileName,true,true,delegate {return Msi("/x "+Product);});
                    installed=false;
                    Check(Find()==0 && !Directory.Exists(Dir),"uninstall removes test widget and never relaunches");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(key!=null && Object.Equals(key.GetValue("RefreshMinutes"),10) &&
                              Object.Equals(key.GetValue("TrayWindowMinutes"),10080) &&
                              key.GetValue("UpdateCheckDays")==null,"unchecked uninstall keeps user preferences");
                    CheckShortcut(false);
                    Check(Setup.InstallPackage(Product,args[1],withLink,null)==0,"fresh install with desktop shortcut");
                    installed=true;
                    CheckShortcut(true);
                    string replaced=NewLink;
                    File.WriteAllText(replaced,"unrelated");
                    var conflict=new Setup.DesktopLinks(Dir,FileName);
                    Check(!Setup.TargetsWidget(replaced,FileName) && conflict.Conflict && !conflict.Selected,"unrelated link detected");
                    Check(Msi("/x "+Product+conflict.Options(true,false))==0,"remove product with replaced shortcut");
                    conflict.Finish(true,false);
                    installed=false;
                    Check(File.ReadAllText(replaced)=="unrelated" && !File.Exists(UninstallLink),"preserve other shortcut but remove Uninstall.lnk");
                    File.Delete(replaced);
                    Directory.Delete(Dir,false);

                    Check(Msi("/i \""+args[0]+"\" "+withLink)==0,"old shortcut before conflict");
                    installed=true;
                    File.WriteAllText(NewLink,"unrelated");
                    var occupied=new Setup.DesktopLinks(Dir,OldName);
                    Check(occupied.Conflict && occupied.Selected,"occupied new name disables migration");
                    Check(Setup.ReplaceProduct(Product,args[1],opt+occupied.Options(false,true))==0,"fallback with occupied name");
                    occupied.Finish(false,true);
                    Check(File.ReadAllText(NewLink)=="unrelated" && !File.Exists(OldLink),
                          "preserve unrelated file and remove obsolete widget link");
                    var remove=new Setup.DesktopLinks(Dir,FileName);
                    Check(Msi("/x "+Product+remove.Options(true,false))==0,"uninstall with occupied new name");
                    installed=false;
                    remove.Finish(true,false);
                    Check(!File.Exists(OldLink) && File.ReadAllText(NewLink)=="unrelated","uninstall removes only the widget link");
                    File.Delete(NewLink);
                    Directory.Delete(Dir,false);

                    Check(Msi("/i \""+args[0]+"\" "+withLink)==0,"old shortcut before user replacement");
                    installed=true;
                    var before=new Setup.DesktopLinks(Dir,OldName);
                    File.WriteAllText(OldLink,"keep");
                    before.Finish(false,false);
                    var changed=new Setup.DesktopLinks(Dir,OldName);
                    Check(!changed.Selected && !changed.Conflict && File.ReadAllText(OldLink)=="keep","recheck legacy target before cleanup");
                    Check(Setup.ReplaceProduct(Product,args[1],opt+changed.Options(false,true))==0,"fallback after old name replaced");
                    changed.Finish(false,true);
                    CheckShortcut(true);
                    Check(File.ReadAllText(OldLink)=="keep","unrelated old name preserved on upgrade");
                    File.Delete(OldLink);
                    Check(Msi("/x "+Product)==0,"remove new package");
                    installed=false;
                    Check(!Directory.Exists(Dir),"no shortcut or test files left after MSI removal");

                    Check(Msi("/i \""+args[0]+"\" "+withLink)==0,"old shortcut before opt-out");
                    installed=true;
                    var optOut=new Setup.DesktopLinks(Dir,OldName);
                    Check(Setup.InstallPackage(Product,args[1],opt+optOut.Options(false,false),Legacy)==0,"upgrade with shortcut unchecked");
                    optOut.Finish(false,false);
                    Check(!File.Exists(OldLink) && !File.Exists(NewLink),"opt-out leaves neither shortcut");
                    Check(Msi("/x "+Product)==0,"uninstall without shortcuts");
                    installed=false;

                    Check(Msi("/i \""+args[3]+"\" "+withLink)==0,"install v1.6.0 with desktop shortcut");
                    installed=true;
                    var early=new Setup.DesktopLinks(Dir,FileName);
                    Check(early.Selected && !early.Conflict && Setup.TargetsWidget(NewLink,FileName),"identify the v1.6.0 shortcut");
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("RefreshMinutes",2);
                        key.SetValue("UpdateCheckDays",0);
                        key.SetValue("TrayWindowMinutes",10080);
                        key.SetValue("LatestNotes","obsolete");
                    }
                    Setup.ApplyChange(Dir,FileName,false,false,delegate {
                        return Setup.InstallPackage(Product,args[1],opt+early.Options(false,true),"1.6.0");
                    },delegate {
                        Setup.FinishSettings(OldSettings,Settings,false);
                        early.Finish(false,true);
                    });
                    CheckShortcut(true);
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),2) &&
                              key.GetValue("UpdateCheckDays")==null && Object.Equals(key.GetValue("TrayWindowMinutes"),10080) &&
                              key.GetValue("LatestNotes")==null && Object.Equals(key.GetValue("DesktopShortcut"),1),
                              "1.6 upgrade keeps preferences and shortcut, clears obsolete notes");
                    var upgradedLinks=new Setup.DesktopLinks(Dir,FileName);
                    Check(Msi("/x "+Product+upgradedLinks.Options(true,false))==0,"uninstall after v1.6 upgrade");
                    installed=false;
                    upgradedLinks.Finish(true,false);
                    Check(!Directory.Exists(Dir),"owned shortcuts and empty directory removed");
                    string bare="INSTALLDIR=\""+Dir+"\" AUTOSTART=0 DESKTOPSHORTCUT=0";
                    Check(Msi("/i \""+args[4]+"\" "+bare)==0,"install v1.7.0 without shortcuts or startup");
                    installed=true;
                    Check(!File.Exists(UninstallLink),"previous version has no uninstall link");
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("RefreshMinutes",15);
                        key.SetValue("UpdateCheckDays",0);
                        key.SetValue("TrayWindowMinutes",10080);
                        key.SetValue("LastUpdateCheck",123L);
                        key.SetValue("UpdateRetryAt",456L,RegistryValueKind.QWord);
                        key.SetValue("LatestVersion","1.7.4");
                        key.SetValue("IgnoredVersion","1.7.4");
                        key.SetValue("Other","keep");
                    }
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {
                        return Setup.InstallPackage(Product,args[1],bare,"1.7.0");
                    },delegate { Setup.FinishSettings(OldSettings,Settings,false); });
                    string command=CheckUninstallLink();
                    Check(Find()!=0 && !File.Exists(NewLink),"1.7.0 upgrade restarts tray without creating desktop shortcut");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),15) && key.GetValue("UpdateCheckDays")==null,
                              "1.7.0 upgrade retains user preferences");
                    Setup.SyncStartup(Settings,"ChatGPTQuotaTrayPackageTest",FileName,true);
                    File.WriteAllText(sentinel,"unrelated");
                    int original=Find();
                    TestDialog(command,"cancel");
                    Check(original!=0 && original==Find() && File.Exists(UninstallLink),"cancel keeps the same tray running");
                    TestDialog(command,"fail");
                    Check(Find()!=0 && Find()!=original && File.Exists(UninstallLink) && MsiQueryProductState(Product)==5,
                          "failed uninstall restores running tray and installed app");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),15) && key.GetValue("ChatGPTQuotaTrayPackageTest")!=null,
                              "cancel and failed uninstall leave preferences and autostart intact");
                    TestDialog(command,"remove");
                    installed=false;
                    Check(Find()==0 && !File.Exists(FileName) && !File.Exists(UninstallLink),"built-in uninstall exits and removes widget and link");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings)) {
                        Check(key!=null && key.ValueCount==1 && (string)key.GetValue("Other")=="keep",
                              "built-in uninstall removes preferences and later-enabled startup only");
                    }
                    Check(File.ReadAllText(sentinel)=="unrelated","built-in uninstall keeps unrelated files");
                    File.Delete(sentinel);
                    Directory.Delete(Dir,false);
                    Check(Msi("/i \""+args[5]+"\" "+withLink)==0,"install v1.7.2 with shortcuts and startup");
                    installed=true;
                    using(var prior=Registry.CurrentUser.OpenSubKey(Entry))
                        Check(prior!=null && Object.Equals(prior.GetValue("DisplayVersion"),"1.7.2") && File.Exists(UninstallLink),
                              "v1.7.2 layout before upgrade");
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("UpdateCheckDays",7);
                        key.SetValue("RefreshMinutes",2);
                        key.SetValue("TrayWindowMinutes",10080);
                    }
                    Check(Setup.InstallPackage(Product,args[1],withLink,"1.7.2")==0,"upgrade from v1.7.2");
                    Setup.FinishSettings(OldSettings,Settings,false);
                    using(var upgraded=Registry.CurrentUser.OpenSubKey(Entry))
                        Check(upgraded!=null && Object.Equals(upgraded.GetValue("DisplayVersion"),typeof(Setup).Assembly.GetName().Version.ToString(3)),
                              "upgrade registers the current installer version");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(key.GetValue("UpdateCheckDays")==null && Object.Equals(key.GetValue("RefreshMinutes"),2) &&
                              Object.Equals(key.GetValue("TrayWindowMinutes"),10080) && key.GetValue("IgnoredVersion")==null,
                              "upgrading removes weekly option, retains refresh, tray choice and no suppression");
                    CheckShortcut(true);
                    // A second local build can have the same version. Mark only the isolated test copy.
                    var originalBytes=File.ReadAllBytes(FileName);
                    File.AppendAllText(FileName,"previous trial");
                    long retry=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+900;
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("UpdateRetryAt",retry,RegistryValueKind.QWord);
                        key.SetValue("IgnoredVersion","1.7.4");
                        key.SetValue("UpdateCheckDays",7);
                    }
                    string current=typeof(Setup).Assembly.GetName().Version.ToString(3);
                    Check(Setup.InstallPackage(Product,args[1],withLink,current)==0 &&
                          System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(FileName),originalBytes),
                          "same-version reinstall replaces the earlier trial executable");
                    Setup.FinishSettings(OldSettings,Settings,false);
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(Object.Equals(key.GetValue("UpdateRetryAt"),retry) && Object.Equals(key.GetValue("IgnoredVersion"),"1.7.4") &&
                              key.GetValue("UpdateCheckDays")==null && Object.Equals(key.GetValue("RefreshMinutes"),2) &&
                              Object.Equals(key.GetValue("TrayWindowMinutes"),10080) && File.Exists(NewLink) && File.Exists(UninstallLink),
                              "same-version reinstall keeps pending retry, suppression, preferences and shortcuts");
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("RefreshMinutes",10);
                        key.SetValue("TrayWindowMinutes",10080);
                        key.SetValue("IgnoredVersion","1.7.4");
                    }
                    TestDialog(CheckUninstallLink(),"keep");
                    installed=false;
                    Check(!Directory.Exists(Dir),"preserving preferences leaves no program, desktop link or folder");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(key!=null && Object.Equals(key.GetValue("RefreshMinutes"),10) &&
                            key.GetValue("UpdateCheckDays")==null && Object.Equals(key.GetValue("TrayWindowMinutes"),10080) &&
                            Object.Equals(key.GetValue("IgnoredVersion"),"1.7.4") && Object.Equals(key.GetValue("UpdateRetryAt"),retry) &&
                            key.GetValue("ChatGPTQuotaTrayPackageTest")==null && key.GetValue("DesktopShortcut")==null,
                            "keep retains refresh, pending retry, quota period and skipped version");
                    Check(Msi("/i \""+args[1]+"\" "+withLink)==0,"reinstall with saved preferences");
                    installed=true;
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings,true)) {
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),10) && Object.Equals(key.GetValue("TrayWindowMinutes"),10080),
                            "reinstall reuses retained settings");
                        key.DeleteValue("Other",false);
                    }
                    File.WriteAllText(UninstallLink,"other");
                    var replacedUninstall=new Setup.DesktopLinks(Dir,FileName);
                    bool blocked=false;
                    try { replacedUninstall.Options(false,true); } catch(IOException) { blocked=true; }
                    Check(blocked && replacedUninstall.Options(true,false)==Setup.KeepLink,
                        "an unrelated Uninstall.lnk blocks overwrite but allows uninstall");
                    TestDialog("--uninstall","remove");
                    installed=false;
                    Check(File.ReadAllText(UninstallLink)=="other" && !File.Exists(NewLink),
                          "preserve replaced Uninstall.lnk but remove our desktop link");
                    File.Delete(UninstallLink);
                    Directory.Delete(Dir,false);
                    Check(Registry.CurrentUser.OpenSubKey(Settings)==null,"empty preferences key removed");
                    CheckSettings(OldSettings,Settings);
                } finally {
                    if (installed) Setup.ApplyChange(Dir,Find(previous)!=0 ? previous : FileName,true,false,delegate {return Msi("/x "+Product);});
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(OldSettings,false);
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(Settings,false);
                }
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e.Message);return 1; }
        }
    }
}
