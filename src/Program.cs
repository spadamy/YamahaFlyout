using System;
using System.Threading;
using System.Windows.Forms;

namespace YamahaFlyout
{
    internal static class Program
    {
        private const string MutexName = "YamahaFlyout_SingleInstance_Mutex_v1";
        private const string ShowEventName = "YamahaFlyout_ShowFlyout_Event_v1";
        private static volatile bool _stopping;

        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    return;
                }

                bool showOnStart = false;
                bool showMenuOnStart = false;
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--show", StringComparison.OrdinalIgnoreCase))
                        {
                            showOnStart = true;
                        }
                        else if (string.Equals(args[i], "--menu", StringComparison.OrdinalIgnoreCase))
                        {
                            showMenuOnStart = true;
                        }
                    }
                }

                NativeMethods.EnablePerMonitorV2Dpi();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, ex) => { };

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (var controller = new TrayController(showOnStart, showMenuOnStart))
                {
                    _stopping = false;

                    // Blocks on kernel WaitOne() with ZERO periodic polling wakeups (0.0% idle CPU)
                    var signalThread = new Thread(() =>
                    {
                        while (!_stopping)
                        {
                            showSignal.WaitOne();
                            if (!_stopping)
                            {
                                controller.ShowFlyoutFromSecondInstance();
                            }
                        }
                    });
                    signalThread.IsBackground = true;
                    signalThread.Start();

                    Application.Run(controller);

                    _stopping = true;
                    try { showSignal.Set(); } catch { }
                }
            }
        }
    }
}
