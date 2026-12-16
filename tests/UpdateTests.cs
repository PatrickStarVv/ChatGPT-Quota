using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace CodexQuotaSetup
{
    // Run only against the isolated MSI test product created by test-update.ps1.
    internal static class UpdateTests
    {
        const string Product="{62F901B6-71BC-48B3-A7B8-BEC3A94732F3}";
        static readonly string Dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Update Test");
        static string FileName { get { return Path.Combine(Dir,"CodexQuota.exe"); } }

        static int Msi(string options)
        {
            using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),
                    options+" /qn /norestart") {UseShellExecute=false,CreateNoWindow=true})) {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        static int Find()
        {
            foreach(var p in Process.GetProcessesByName("CodexQuota")) {
                using(p) {
                    try {
                        if (!p.HasExited && String.Equals(p.MainModule.FileName,FileName,StringComparison.OrdinalIgnoreCase)) return p.Id;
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
        static void CheckShortcut(bool expected)
        {
            // The test MSI redirects shortcuts into its private install directory.
            string path=Path.Combine(Dir,"CodexQuota.lnk");
            Check(File.Exists(path)==expected,"shortcut "+(expected?"present":"absent"));
            if(!expected) return;
            Check(Setup.TargetsWidget(path,Dir) && !Setup.TargetsWidget(path,Path.Combine(Dir,"Other")),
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
                if (args.Length!=2 || Directory.Exists(Dir)) throw new Exception("Expected two test packages and a fresh test directory");
                string opt="INSTALLDIR=\""+Dir+"\" AUTOSTART=1";
                string withLink=opt+" DESKTOPSHORTCUT=1";
                string withoutLink=opt+" DESKTOPSHORTCUT=0";
                Check(Msi("/i \""+args[0]+"\" "+opt)==0,"install legacy test package");
                bool installed=true;
                try {
                    CheckShortcut(false);
                    using(var old=Process.Start(new ProcessStartInfo(FileName){UseShellExecute=false,CreateNoWindow=true})) {
                        Check(!old.WaitForExit(300),"legacy test process running");
                        Setup.ApplyChange(Dir,true,false,true,delegate {
                            Check(old.HasExited,"previous instance exited before MSI");
                            return Setup.InstallPackage(Product,args[1],withLink,true);
                        });
                    }
                    int fresh=Find();
                    Check(fresh!=0,"widget restarted after upgrade");
                    CheckShortcut(true);
                    using(var signal=EventWaitHandle.OpenExisting(@"Local\CodexQuota.Exit."+fresh)) {
                        Check(signal!=null,"new version listening for exit");
                    }
                    bool failed=false;
                    try {
                        Setup.ApplyChange(Dir,true,false,true,delegate {
                            Check(Find()==0,"new instance exited before transaction");
                            return 1603;
                        });
                    } catch(IOException) { failed=true; }
                    Check(failed && Find()!=0 && Find()!=fresh,"simulated MSI failure restores the widget");
                    string sentinel=Path.Combine(Dir,"keep.txt");
                    File.WriteAllText(sentinel,"keep");
                    bool rolledBack=false;
                    try {
                        Setup.ApplyChange(Dir,true,false,true,delegate {
                            return Setup.ReplaceProduct(Product,args[1]+".missing",opt);
                        });
                    } catch(IOException) {rolledBack=true;}
                    Check(rolledBack && File.Exists(FileName) && Find()!=0,"missing update rejected before removal");
                    Setup.ApplyChange(Dir,true,false,true,delegate {return Setup.InstallPackage(Product,args[1],withoutLink,true);});
                    CheckShortcut(false);
                    Setup.ApplyChange(Dir,true,false,true,delegate {return Setup.ReplaceProduct(Product,args[1],withLink);});
                    CheckShortcut(true);
                    using(var testKey=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\CodexQuotaPackageTest")) {
                        Setup.SyncStartup(@"Software\CodexQuotaPackageTest","CodexQuotaTrayPackageTest",FileName,true);
                        Check((string)testKey.GetValue("CodexQuotaTrayPackageTest")=="\""+FileName+"\"","startup setting preserved");
                        Setup.SyncStartup(@"Software\CodexQuotaPackageTest","CodexQuotaTrayPackageTest",FileName,false);
                        Check(testKey.GetValue("CodexQuotaTrayPackageTest")==null,"startup can be disabled");
                    }
                    Check(Find()!=0 && File.ReadAllText(sentinel)=="keep","clean update restarts and preserves unrelated files");
                    File.Delete(sentinel);
                    Setup.ApplyChange(Dir,true,false,false,delegate {return 0;});
                    Check(Find()==0,"unchecked launch option respected");
                    Setup.ApplyChange(Dir,true,false,true,delegate {return 0;});
                    Setup.ApplyChange(Dir,true,true,true,delegate {return Msi("/x "+Product);});
                    installed=false;
                    Check(Find()==0 && !Directory.Exists(Dir),"uninstall removes test widget and never relaunches");
                    CheckShortcut(false);
                    Check(Setup.InstallPackage(Product,args[1],withLink,false)==0,"fresh install with desktop shortcut");
                    installed=true;
                    CheckShortcut(true);
                    string replaced=Path.Combine(Dir,"CodexQuota.lnk");
                    File.WriteAllText(replaced,"unrelated");
                    Check(!Setup.TargetsWidget(replaced,Dir),"unrelated link detected");
                    Check(Msi("/x "+Product+Setup.KeepLink)==0,"remove product with replaced shortcut");
                    installed=false;
                    Check(File.ReadAllText(replaced)=="unrelated","unrelated shortcut preserved");
                    File.Delete(replaced);
                    Directory.Delete(Dir,false);
                } finally {
                    if (installed) Setup.ApplyChange(Dir,true,true,false,delegate {return Msi("/x "+Product);});
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(@"Software\CodexQuotaPackageTest",false);
                }
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e.Message);return 1; }
        }
    }
}
