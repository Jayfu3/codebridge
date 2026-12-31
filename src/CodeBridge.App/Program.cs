using System.Threading;

namespace CodeBridge.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        Application.ThreadException += (_, e) =>
        {
            Log.Error("UI 线程异常", e.Exception);
            try
            {
                MessageBox.Show(
                    "验证码桥遇到了一个问题，程序会继续运行。\n\n" + e.Exception.Message,
                    "验证码桥",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                Log.Error("未处理的异常", exception);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("后台任务异常", e.Exception);
            e.SetObserved();
        };

        var startMinimized = args.Any(arg => string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, AppPaths.MutexName, out var createdNew);
        if (!createdNew)
        {
            if (!startMinimized)
            {
                // Bring the already-running window back instead of showing an error.
                try
                {
                    using var showEvent = EventWaitHandle.OpenExisting(AppPaths.ShowEventName);
                    showEvent.Set();
                }
                catch (Exception)
                {
                    // The first instance may still be starting up; silently exit.
                }
            }

            return;
        }

        Application.Run(new MainForm(startMinimized));
        GC.KeepAlive(mutex);
    }
}
