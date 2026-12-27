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
            log.Warn("app-already-running", "Another PhoneAudio instance is already running");
            MessageBox.Show("PhoneAudio 已经在运行。\n请在系统托盘中找到它。", "PhoneAudio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            log.Error("ui-exception", "Unhandled UI exception", new { error = e.Exception.ToString() });
            try { MessageBox.Show("PhoneAudio 遇到未处理的错误：\n" + e.Exception.Message, "PhoneAudio", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            log.Error("app-exception", "Unhandled application exception", new { error = e.ExceptionObject?.ToString() });
        };

        var settings = AppSettings.Load(AppPaths.SettingsFile);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        log.Info("app-start", "PhoneAudio started", new
        {
            version,
            session = log.SessionId,
            dataDir = AppPaths.DataDir,
            logDir = AppPaths.LogDir,
            os = Environment.OSVersion.VersionString,
            is64Bit = Environment.Is64BitProcess,
            autoReconnect = settings.AutoReconnect,
            autoConnectOnLaunch = settings.AutoConnectOnLaunch,
            bufferMs = settings.BufferMs,
            audioQuality = settings.AudioQuality,
            startWithWindows = StartupRegistration.IsEnabled(),
            selectedDeviceId = settings.SelectedDeviceId
        });

        using var engine = new ReceiverEngine(log, settings.AutoReconnect, settings.BufferMs);
        using var form = new MainForm(log, engine, settings);
        try
        {
            Application.Run(form);
        }
        finally
        {
            log.Info("app-stop", "PhoneAudio exited", new { session = log.SessionId });
        }
    }
}
