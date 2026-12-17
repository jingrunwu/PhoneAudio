using System.Reflection;
using System.Windows.Forms;

namespace Linked;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string dataDir = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                dataDir = args[i + 1];
            }
        }

        AppPaths.Configure(dataDir);
        var log = AppLog.Init();

        using var mutex = new Mutex(initiallyOwned: true, @"Local\Linked.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            log.Warn("app-already-running", "Another Linked instance is already running");
            MessageBox.Show("Linked 已经在运行。\n请在系统托盘中找到它。", "Linked", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            log.Error("ui-exception", "Unhandled UI exception", new { error = e.Exception.ToString() });
            try { MessageBox.Show("Linked 遇到未处理的错误：\n" + e.Exception.Message, "Linked", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            log.Error("app-exception", "Unhandled application exception", new { error = e.ExceptionObject?.ToString() });
        };

        var settings = AppSettings.Load(AppPaths.SettingsFile);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        log.Info("app-start", "Linked started", new
        {
            version,
            session = log.SessionId,
            dataDir = AppPaths.DataDir,
            logDir = AppPaths.LogDir,
            os = Environment.OSVersion.VersionString,
            is64Bit = Environment.Is64BitProcess,
            autoReconnect = settings.AutoReconnect,
            autoConnectOnLaunch = settings.AutoConnectOnLaunch,
            selectedDeviceId = settings.SelectedDeviceId
        });

        using var engine = new ReceiverEngine(log, settings.AutoReconnect);
        using var form = new MainForm(log, engine, settings);
        try
        {
            Application.Run(form);
        }
        finally
        {
            log.Info("app-stop", "Linked exited", new { session = log.SessionId });
        }
    }
}
