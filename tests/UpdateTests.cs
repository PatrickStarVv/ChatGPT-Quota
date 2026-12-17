using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;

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
        static readonly string PreviewLink=Path.Combine(Dir,"ChatGPT 额度.lnk");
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
            int combinations=0;
            foreach(int minutes in new[]{1,2,5,10,15,30})
            foreach(int days in new[]{0,1,7}) {
                using(var old=Registry.CurrentUser.CreateSubKey(oldKey)) {
                    old.SetValue("RefreshMinutes",minutes);
                    old.SetValue("UpdateCheckDays",days);
                }
                Setup.MigrateSettings(oldKey,newKey);
                using(var key=Registry.CurrentUser.OpenSubKey(newKey)) {
                    if(!Object.Equals(key.GetValue("RefreshMinutes"),minutes) ||
                       !Object.Equals(key.GetValue("UpdateCheckDays"),days))
                        throw new Exception("Preference migration failed: "+minutes+" / "+days);
                    combinations++;
                }
            }
            Check(combinations==18,"all supported refresh intervals and never, daily or weekly checks migrate");
            using(var old=Registry.CurrentUser.CreateSubKey(oldKey)) {
                old.SetValue("RefreshMinutes",3);
                old.SetValue("UpdateCheckDays",99);
                old.SetValue("DesktopShortcut",1);
            }
            using(var key=Registry.CurrentUser.CreateSubKey(newKey)) {
                key.SetValue("LastUpdateCheck",123L);
                key.SetValue("LatestVersion","1.5.1");
                key.SetValue("LatestNotes","1.5.1\nOld notes");
                key.SetValue("DesktopShortcut",1);
                key.SetValue("Other","keep");
            }
            Setup.MigrateSettings(oldKey,newKey);
            using(var key=Registry.CurrentUser.OpenSubKey(newKey)) {
                Check(key.GetValue("RefreshMinutes")==null && key.GetValue("UpdateCheckDays")==null &&
                      key.GetValue("LastUpdateCheck")==null && key.GetValue("LatestVersion")==null && key.GetValue("LatestNotes")==null,
                      "invalid preferences and stale destination caches removed");
                Check(Object.Equals(key.GetValue("DesktopShortcut"),1) && (string)key.GetValue("Other")=="keep",
                      "migration preserves destination shortcut state and unrelated data");
            }
            using(var old=Registry.CurrentUser.CreateSubKey(oldKey)) {
                old.SetValue("UpdateCheckDays",7);
                old.SetValue("Other","keep");
            }
            using(var key=Registry.CurrentUser.CreateSubKey(newKey)) {
                key.SetValue("RefreshMinutes",2);
                key.SetValue("TrayWindowMinutes",300);
                key.SetValue("UpdateCheckDays",0);
                key.SetValue("LastUpdateCheck",1L);
                key.SetValue("LatestVersion","1.6.0");
                key.SetValue("LatestNotes","1.6.0\nTest release notes");
            }
            Setup.FinishSettings(oldKey,newKey,false,true,true);
            foreach(string name in new[]{oldKey,newKey}) {
                using(var key=Registry.CurrentUser.OpenSubKey(name))
                    Check(key!=null && key.ValueCount==1 && (string)key.GetValue("Other")=="keep",
                          "checked uninstall clears only known widget settings in "+(name==oldKey?"legacy":"current")+" key");
            }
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
                Check(color.A>200 && color.G>color.R+50 && color.B>color.R+50,"installed gauge icon available");
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            try {
                Guid runId;
                if (args.Length!=4 || !Guid.TryParseExact(args[2],"N",out runId) || Directory.Exists(Dir) || Directory.Exists(OldDir))
                    throw new Exception("Expected three test packages, a run ID and fresh test directories");
                string OldSettings=@"Software\CodexQuotaPackageTest"+runId.ToString("N");
                string Settings=@"Software\ChatGPTQuotaPackageTest"+runId.ToString("N");
                Check(Setup.NeedsMigration("1.4.3") && Setup.NeedsMigration("1.5.2") && !Setup.NeedsMigration(null)
                    && !Setup.NeedsMigration("1.6.0") && !Setup.NeedsMigration("1.6.1"),"one-time migration boundary");
                Check(Setup.MigrationFolder(@"D:\CodexQuota")==@"D:\ChatGPT-Quota" &&
                      Setup.MigrationFolder(@"E:\Software\CodexQuota")==@"E:\Software\ChatGPT-Quota" &&
                      Setup.MigrationFolder(@"C:\Tools\CodexQuota")==@"C:\Tools\ChatGPT-Quota",
                      "migration preserves the user-selected drive and parent path");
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
                        key.SetValue("LatestVersion","1.5.1");
                        key.SetValue("Other","keep");
                    }
                    Check(Setup.StartupEnabled(OldSettings,"CodexQuotaTrayPackageTest",previous) &&
                          !Setup.StartupEnabled(OldSettings,"CodexQuotaTrayPackageTest",FileName),
                          "startup must target the installed legacy executable");
                    var migration=new Setup.DesktopLinks(OldDir,previous);
                    Check(Setup.TargetsWidget(previousLink,previous) && migration.Selected && !migration.Conflict,
                          "upgrade detects old shortcut and executable");
                    using(var old=Process.Start(new ProcessStartInfo(previous){UseShellExecute=false,CreateNoWindow=true})) {
                        Check(!old.WaitForExit(300),"legacy test process running");
                        bool rejected=false;
                        try {
                            Setup.ApplyChange(Dir,previous,false,true,delegate {
                                return Setup.InstallPackage(Product,args[1]+".missing",withLink,Legacy);
                            },delegate { Setup.FinishSettings(OldSettings,Settings,true,false,false); });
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
                            Setup.FinishSettings(OldSettings,Settings,true,false,false);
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
                        Check(Object.Equals(key.GetValue("RefreshMinutes"),2) && Object.Equals(key.GetValue("UpdateCheckDays"),0),
                              "upgrade preserves two-minute refresh and never check for updates");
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
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return Setup.InstallPackage(Product,args[1],withoutLink,"1.6.0");});
                    CheckShortcut(false);
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return Setup.ReplaceProduct(Product,args[1],withLink);});
                    CheckShortcut(true);
                    using(var testKey=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings)) {
                        Check((int)testKey.GetValue("RefreshMinutes")==10 && Object.Equals(testKey.GetValue("TrayWindowMinutes"),10080),
                              "post-migration maintenance keeps refresh and tray preferences");
                        Setup.SyncStartup(Settings,"ChatGPTQuotaTrayPackageTest",FileName,true);
                        Check((string)testKey.GetValue("ChatGPTQuotaTrayPackageTest")=="\""+FileName+"\"","startup setting preserved");
                        Setup.SyncStartup(Settings,"ChatGPTQuotaTrayPackageTest",FileName,false);
                        Check(testKey.GetValue("ChatGPTQuotaTrayPackageTest")==null &&
                              !Setup.StartupEnabled(Settings,"ChatGPTQuotaTrayPackageTest",FileName),"startup can be disabled");
                    }
                    Check(Find()!=0 && File.ReadAllText(sentinel)=="keep","clean update restarts and preserves unrelated files");
                    File.Delete(sentinel);
                    Setup.ApplyChange(Dir,FileName,false,false,delegate {return 0;});
                    Check(Find()==0,"unchecked launch option respected");
                    Setup.ApplyChange(Dir,FileName,false,true,delegate {return 0;});
                    Setup.ApplyChange(Dir,FileName,true,true,delegate {return Msi("/x "+Product);},
                        delegate {Setup.FinishSettings(OldSettings,Settings,false,true,false);});
                    installed=false;
                    Check(Find()==0 && !Directory.Exists(Dir),"uninstall removes test widget and never relaunches");
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(key!=null && Object.Equals(key.GetValue("RefreshMinutes"),10) &&
                              Object.Equals(key.GetValue("TrayWindowMinutes"),10080) &&
                              Object.Equals(key.GetValue("UpdateCheckDays"),0),"unchecked uninstall keeps user preferences");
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
                    Check(File.ReadAllText(replaced)=="unrelated","unrelated shortcut preserved");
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

                    Check(Msi("/i \""+args[3]+"\" "+withLink)==0,"install Preview 8 with Chinese shortcut");
                    installed=true;
                    var preview=new Setup.DesktopLinks(Dir,FileName);
                    Check(preview.Selected && !preview.Conflict && Setup.TargetsWidget(PreviewLink,FileName) &&
                          !File.Exists(NewLink),"recognize and preselect the existing Preview 8 shortcut");
                    using(var key=Registry.CurrentUser.CreateSubKey(Settings)) {
                        key.SetValue("RefreshMinutes",2);
                        key.SetValue("UpdateCheckDays",0);
                    }
                    Setup.ApplyChange(Dir,FileName,false,false,delegate {
                        return Setup.InstallPackage(Product,args[1],opt+preview.Options(false,true),"1.6.0");
                    },delegate {
                        Setup.FinishSettings(OldSettings,Settings,false,false,false);
                        preview.Finish(false,true);
                    });
                    CheckShortcut(true);
                    using(var key=Registry.CurrentUser.OpenSubKey(Settings))
                        Check(!File.Exists(PreviewLink) && Object.Equals(key.GetValue("RefreshMinutes"),2) &&
                              Object.Equals(key.GetValue("UpdateCheckDays"),0),"same-version reinstall renames only the shortcut");
                    Check(Msi("/x "+Product)==0,"uninstall English shortcut after reinstall");
                    installed=false;
                    Check(!Directory.Exists(Dir),"no Preview 8 shortcut left behind");

                    Check(Msi("/i \""+args[3]+"\" "+withLink)==0,"install Preview 8 before user replaces its shortcut");
                    installed=true;
                    File.WriteAllText(PreviewLink,"other");
                    var previewConflict=new Setup.DesktopLinks(Dir,FileName);
                    Check(!previewConflict.Selected && Msi("/x "+Product+previewConflict.Options(true,false))==0,
                          "uninstall Preview 8 without removing unrelated names");
                    installed=false;
                    previewConflict.Finish(true,false);
                    Check(File.ReadAllText(PreviewLink)=="other","unrelated Chinese shortcut preserved");
                    File.Delete(PreviewLink);
                    Directory.Delete(Dir,false);

                    Check(Msi("/i \""+args[3]+"\" "+withLink)==0,"install Preview 8 with occupied English name");
                    installed=true;
                    File.WriteAllText(NewLink,"other");
                    var occupiedPreview=new Setup.DesktopLinks(Dir,FileName);
                    Check(occupiedPreview.Conflict && occupiedPreview.Selected,"detect English shortcut conflict on Preview 8");
                    Check(Setup.InstallPackage(Product,args[1],opt+occupiedPreview.Options(false,true),"1.6.0")==0,
                          "same-version reinstall with English name occupied");
                    occupiedPreview.Finish(false,true);
                    Check(File.ReadAllText(NewLink)=="other" && Setup.TargetsWidget(PreviewLink,FileName),
                          "no overwrite of unrelated English shortcut or loss of working Chinese shortcut");
                    var finalLinks=new Setup.DesktopLinks(Dir,FileName);
                    Check(Msi("/x "+Product+finalLinks.Options(true,false))==0,"uninstall after shortcut conflict");
                    installed=false;
                    finalLinks.Finish(true,false);
                    Check(!File.Exists(PreviewLink) && File.ReadAllText(NewLink)=="other","cleanup preserves only unrelated shortcut");
                    File.Delete(NewLink);
                    Directory.Delete(Dir,false);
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
