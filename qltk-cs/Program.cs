using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using ModX.AutoSkh.Core;
using ModX.AutoSkh.Engine;
using ModX.AutoSkh.UI;

namespace ModX.AutoSkh
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            CaptchaClient.ConfigureTlsForWin2012();

            string dataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            int socketPortOverride = 0;
            bool selftest = false;
            bool minimized = false;
            int smokeUiMs = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--selftest") selftest = true;
                else if (a == "--minimized") minimized = true;
                else if (a == "--data-dir" && i + 1 < args.Length) dataDir = Path.GetFullPath(args[++i]);
                else if (a == "--socket-port" && i + 1 < args.Length) int.TryParse(args[++i], out socketPortOverride);
                else if (a == "--smoke-ui-ms" && i + 1 < args.Length) int.TryParse(args[++i], out smokeUiMs);
            }

            if (selftest)
            {
                return SelfTest.Run(dataDir);
            }

            string mutexKey = "Local\\ModX_AutoSKH_CS_" + BrandSig.ComputeSessionSig(dataDir.ToLowerInvariant() + ":" + socketPortOverride);
            bool createdNew;
            using (var singleMutex = new Mutex(true, mutexKey, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("MOD X · Auto Up SKH đã mở sẵn trên thư mục dữ liệu này!", "MOD X · H TEAM", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => LogStartupError(dataDir, e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogStartupError(dataDir, e.ExceptionObject as Exception);

                try
                {
                    using (var store = new DataStore(dataDir))
                    {
                        if (socketPortOverride > 0)
                        {
                            var st = store.GetSettings();
                            st.SocketPort = socketPortOverride;
                            store.SaveSettings(st);
                        }
                        using (var fleet = new FleetManager(store))
                        {
                            fleet.Start();
                            using (var form = new MainForm(fleet, smokeUiMs))
                            {
                                if (minimized) form.WindowState = FormWindowState.Minimized;
                                Application.Run(form);
                            }
                        }
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    LogStartupError(dataDir, ex);
                    MessageBox.Show("Lỗi khởi động Auto Up SKH:\n" + ex.Message, "MOD X · H TEAM", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
        }

        private static void LogStartupError(string dataDir, Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(dataDir);
                File.AppendAllText(Path.Combine(dataDir, "startup_error.log"),
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + "\r\n\r\n");
            }
            catch { }
        }
    }
}
