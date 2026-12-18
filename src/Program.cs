using System;
using System.Threading;
using System.Windows;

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
                    // Signal existing tray instance to open the flyout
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
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--show", StringComparison.OrdinalIgnoreCase))
                        {
                            showOnStart = true;
                        }
                    }
                }

                var app = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };

                TrayController controller = null;
                EventWaitHandle showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                _stopping = false;

                var signalThread = new Thread(() =>
                {
                    while (!_stopping)
                    {
                        if (showSignal.WaitOne(500))
                        {
                            if (!_stopping && controller != null)
                            {
                                controller.ShowFlyoutFromSecondInstance();
                            }
                        }
                    }
                });
                signalThread.IsBackground = true;

                app.Startup += (s, e) =>
                {
                    controller = new TrayController(showOnStart);
                    signalThread.Start();
                };

                app.Exit += (s, e) =>
                {
                    _stopping = true;
                    try { showSignal.Set(); } catch { }
                    if (controller != null)
                    {
                        controller.Dispose();
                        controller = null;
                    }
                    showSignal.Dispose();
                };

                app.Run();
            }
        }
    }
}
