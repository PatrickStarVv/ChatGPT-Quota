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
        static int Main(string[] args)
        {
            try {
                if (args.Length!=2 || Directory.Exists(Dir)) throw new Exception("Expected two test packages and a fresh test directory");
                string opt="INSTALLDIR=\""+Dir+"\" AUTOSTART=1";
                Check(Msi("/i \""+args[0]+"\" "+opt)==0,"install legacy test package");
                bool installed=true;
                try {
                    using(var old=Process.Start(new ProcessStartInfo(FileName){UseShellExecute=false,CreateNoWindow=true})) {
                        Check(!old.WaitForExit(300),"legacy test process running");
                        Setup.ApplyChange(Dir,true,false,true,delegate {
                            Check(old.HasExited,"previous instance exited before MSI");
                            return Setup.InstallPackage(Product,args[1],opt,true,false);
                        });
                    }
                    int fresh=Find();
                    Check(fresh!=0,"widget restarted after upgrade");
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
                    Setup.ApplyChange(Dir,true,false,true,delegate {return Setup.InstallPackage(Product,args[1],opt,true,true);});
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
                } finally {
                    if (installed) Setup.ApplyChange(Dir,true,true,false,delegate {return Msi("/x "+Product);});
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(@"Software\CodexQuotaPackageTest",false);
                }
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e.Message);return 1; }
        }
    }
}
