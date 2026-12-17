using System;
using System.Windows.Forms;
using System.Diagnostics;
using System.Reflection;
using System.Linq;

namespace ChatGPTQuota
{
    // Exercise the real tray event loop with its icon hidden and a compressed refresh interval.
    class RefreshTest
    {
        static T Field<T>(Tray instance, string name)
        {
            return (T)typeof(Tray).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(instance);
        }

        [STAThread]
        static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var baseline=Process.GetProcessesByName("codex").Select(p=>p.Id).ToArray();
            var elapsed=Stopwatch.StartNew();
            int count=0;
            Snapshot last=null;
            using (var tray=new Tray())
            using (var watch=new Timer { Interval=100 }) {
                watch.Tick+=delegate {
                    if (elapsed.Elapsed.TotalSeconds>70) { Console.WriteLine("timeout"); tray.ExitThread(); return; }
                    var value=Field<Snapshot>(tray,"data");
                    if (value==null || value==last || Field<bool>(tray,"busy")) return;
                    last=value;
                    string tip=Field<NativeTrayIcon>(tray,"tray").Text;
                    Console.WriteLine("{0:HH:mm:ss} {1}",DateTime.Now,tip);
                    if (value.Error!=null || tip!=value.Tip()) { tray.ExitThread(); return; }
                    if (Process.GetProcessesByName("codex").Any(p=>!baseline.Contains(p.Id))) {
                        Console.WriteLine("unexpected codex process still running");
                        tray.ExitThread();
                        return;
                    }
                    count++;
                    if(count==2) tray.ExitThread();
                };
                watch.Start();
                Application.Run(tray);
            }
            return count==2 ? 0 : 1;
        }
    }
}
