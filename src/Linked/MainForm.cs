using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Linked;

/// <summary>
/// Production PhoneAudio window: a native WinForms host (tray icon, startup entry, settings,
/// shutdown) that renders the whole interface with the local WebView2 HTML shell in Web\.
/// All state mapping, strings and actions stay in the host; the page only renders the view
/// model and posts user intents back. See analysis/ui-contract.md for the protocol.
/// </summary>
public sealed class MainForm : Form
{
    private const string VirtualHost = "phoneaudio.local";
    private const string VirtualHostOrigin = "https://phoneaudio.local/";
    private const int ShellReadyTimeoutMs = 20000;
    private const string ShellUrl = VirtualHostOrigin + "index.html";

    private static readonly JsonSerializerOptions JsJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly AppLog _log;
    private readonly ReceiverEngine _engine;
    private readonly AppSettings _settings;
    private readonly AmsClient _ams;
    private readonly ArtworkLookup _artwork;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _shellTimeoutTimer;
    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private readonly Font _fallbackFont = new("Microsoft YaHei UI", 10.5F, FontStyle.Regular);

    // ---- WebView2 shell host
    private WebView2 _webView;
    private Label _fallbackLabel;
    private CoreWebView2 _core;
    private bool _webInitStarted;
    private bool _webInitFailed;
    private bool _jsReady;
    private int _rendererReloads;
    private bool _postFailureLogged;
    private string _webRoot = "";
    private string _userDataFolder = "";
    private string _pendingFocus;
    private string _lastSignature;
    private long _rev;
    private string _lastRenderedKey;

    // ---- view model / host-owned view context
    private readonly UiLocalContext _ctx = new();
    private readonly ViewModelContext _viewCtx = new();
    private ReceiverStatus _model;
    private string _themePreference = HostTheme.Auto;
    private string _themeResolved = HostTheme.Light;
    private FooterFeedbackView _footerFeedback = new() { Visible = false, Title = "", Detail = "" };
    private DetailFeedbackView _detailFeedback = new() { Visible = false, Text = "" };
    private string _logsText = "";
    private int _logCount;
    private DateTime _lastLogReadUtc = DateTime.MinValue;
    private string _iconDataUri;

    // ---- behavioural state (same facts the old custom-drawn window kept)
    private bool _reallyExit;
    private bool _trayHintShown;
    private bool _autoConnectAttempted;
    private bool _everStarted;
    private bool _connectedSinceStart;
    private bool _userStopped;
    private bool _lastEnabled;
    private bool _initialFocusApplied;
    private bool _userActed;
    private bool _loadingDevices;
    private bool _inTick;
    private bool _closing;
    private bool _expanded = true; // details default expanded in the new shell
    private bool _initialBoundsApplied;
    private bool _lastTrayAttention;
    private List<PhoneDevice> _devices = new();
    private List<OutputEndpointInfo> _outputDevices = new();
    private string _outputDevicesError = "";
    private string _outputFeedback = "";
    private DateTime _lastOutputRefreshUtc = DateTime.MinValue;

    // ---- tray
    private NotifyIcon _trayIcon;
    private ContextMenuStrip _trayMenu;
    private ToolStripMenuItem _trayStatusItem;
    private ToolStripMenuItem _trayToggleItem;
    private ToolStripMenuItem _trayShowItem;
    private ToolStripMenuItem _trayOpenLogItem;
    private ToolStripMenuItem _trayExitItem;
    private TrayMenuRenderer _trayRenderer;
    private string _trayStateSignature;

    // ---- online artwork state (see ArtworkLookup)
    private string _npTrackKey;
    private DateTime _npTrackSinceUtc = DateTime.MinValue;
    private string _artworkAlbumKey;
    private string _artworkDataUri;
    private string _artworkInFlightAlbumKey;
    private string _artworkAttemptedAlbumKey;
    private DateTime _artworkAttemptedUtc = DateTime.MinValue;

    public MainForm(AppLog log, ReceiverEngine engine, AppSettings settings)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _ams = new AmsClient(_log);
        _artwork = new ArtworkLookup(_log);

        _themePreference = HostTheme.Normalize(_settings.ThemePreference);
        _settings.ThemePreference = _themePreference;
        _themeResolved = HostTheme.Resolve(_themePreference);

        Text = ViewModelBuilder.AppTitle;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        Icon = UiIcons.App;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);

        // Placeholder bounds until OnLoad computes the DPI-aware size clamped to the work area.
        ClientSize = new Size(1180, 820);
        MinimumSize = new Size(720, 600);

        ApplyHostPalette();
        BuildWebShellHost();
        BuildTray();

        _timer = new System.Windows.Forms.Timer { Interval = 200 };
        _timer.Tick += (_, _) => OnTick();
        _shellTimeoutTimer = new System.Windows.Forms.Timer { Interval = ShellReadyTimeoutMs };
        _shellTimeoutTimer.Tick += (_, _) => OnShellTimeout();

        HandleCreated += (_, _) => ApplyHostPalette();
        DpiChanged += (_, e) => OnDpiChanged();
        Shown += OnShown;
        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyInitialBounds();
    }

    // =====================================================================
    //  Window sizing (DPI aware, clamped to the work area)
    // =====================================================================

    private void ApplyInitialBounds()
    {
        if (_initialBoundsApplied) return;
        _initialBoundsApplied = true;
        try
        {
            float scale = Math.Max(1f, DeviceDpi / 96f);
            int defClientW = (int)Math.Round(1180 * scale);
            int defClientH = (int)Math.Round(820 * scale);
            int minClientW = (int)Math.Round(720 * scale);
            int minClientH = (int)Math.Round(600 * scale);
            Rectangle wa = Screen.FromHandle(IsHandleCreated ? Handle : IntPtr.Zero).WorkingArea;
            Size defOuter = SizeFromClientSize(new Size(defClientW, defClientH));
            Size minOuter = SizeFromClientSize(new Size(minClientW, minClientH));
            int minW = Math.Min(minOuter.Width, wa.Width);
            int minH = Math.Min(minOuter.Height, wa.Height);
            MinimumSize = new Size(minW, minH);
            int w = Math.Clamp(defOuter.Width, minW, wa.Width);
            int h = Math.Clamp(defOuter.Height, minH, wa.Height);
            Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
        }
        catch (Exception ex)
        {
            _log.Warn("ui-shell-window", "Could not apply the preferred window bounds", new { error = ex.Message });
            try { ClientSize = new Size(1180, 820); MinimumSize = new Size(720, 600); } catch { }
        }
    }

    private void OnDpiChanged()
    {
        // The WebView2 page scales its CSS itself; only keep the native minimum size DPI-correct.
        try
        {
            float scale = Math.Max(1f, DeviceDpi / 96f);
            Size minOuter = SizeFromClientSize(new Size((int)Math.Round(720 * scale), (int)Math.Round(600 * scale)));
            MinimumSize = minOuter;
        }
        catch
        {
        }
    }

    // =====================================================================
    //  Host chrome (theme)
    // =====================================================================

    private void ApplyHostPalette()
    {
        HostPalette palette = HostTheme.GetPalette(_themeResolved);
        try
        {
            SuspendLayout();
            BackColor = palette.WindowBack;
            ForeColor = palette.Text;
            if (_fallbackLabel != null)
            {
                _fallbackLabel.BackColor = palette.WindowBack;
                _fallbackLabel.ForeColor = palette.Text;
            }
            if (_webView != null)
            {
                try { _webView.DefaultBackgroundColor = palette.WindowBack; } catch { }
            }
            if (_trayMenu != null)
            {
                _trayMenu.BackColor = palette.TrayBack;
                _trayMenu.ForeColor = palette.TrayText;
                // Rebuild the renderer so its base ProfessionalColorTable also carries the new palette.
                if (_trayRenderer != null)
                {
                    _trayRenderer = new TrayMenuRenderer(palette);
                    _trayMenu.Renderer = _trayRenderer;
                }
                _trayMenu.Refresh();
            }
            ResumeLayout(false);
        }
        catch
        {
        }
        ApplyDwmTitleBar();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void ApplyDwmTitleBar()
    {
        if (!IsHandleCreated) return;
        try
        {
            int dark = string.Equals(_themeResolved, HostTheme.Dark, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+), 19 = older pre-release id.
            int hr = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            if (hr != 0) DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
        }
        catch
        {
        }
    }

    // =====================================================================
    //  WebView2 host
    // =====================================================================

    private void BuildWebShellHost()
    {
        _fallbackLabel = new Label
        {
            Name = "fallbackLabel",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(32),
            Font = _fallbackFont,
            Visible = false,
            UseMnemonic = false,
            AccessibleName = "PhoneAudio 界面不可用",
            BackColor = HostTheme.GetPalette(_themeResolved).WindowBack,
            ForeColor = HostTheme.GetPalette(_themeResolved).Text,
        };

        _webView = new WebView2
        {
            Name = "webShell",
            Dock = DockStyle.Fill,
        };
        try { _webView.DefaultBackgroundColor = HostTheme.GetPalette(_themeResolved).WindowBack; } catch { }

        Controls.Add(_webView);
        Controls.Add(_fallbackLabel);
    }

    private async Task InitializeWebShellAsync()
    {
        if (_webInitStarted) return;
        _webInitStarted = true;
        _webRoot = Path.Combine(AppContext.BaseDirectory, "Web");
        _userDataFolder = Path.Combine(AppPaths.DataDir, "webview2");
        string indexPath = Path.Combine(_webRoot, "index.html");
        // Start the watchdog before any await: environment creation itself can stall on a broken runtime.
        try { _shellTimeoutTimer.Start(); } catch { }
        try
        {
            if (!File.Exists(indexPath))
            {
                throw new FileNotFoundException("Web 界面文件缺失：" + indexPath, indexPath);
            }
            Directory.CreateDirectory(_userDataFolder);

            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, _userDataFolder, null);
            if (_closing || IsDisposed || _webInitFailed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (_closing || IsDisposed || _webInitFailed) return;

            _core = _webView.CoreWebView2;
            if (!ConfigureCore())
            {
                HandleShellFailure("WebView2 环境不可用", null, "ui-shell-failed");
                return;
            }

            // Optional pre-boot hint so the page can pick its theme before first paint.
            try
            {
                string boot = "window.__PHONEAUDIO_BOOT = " + JsonSerializer.Serialize(new
                {
                    preference = _themePreference,
                    systemTheme = HostTheme.ResolveSystemTheme(),
                }) + ";";
                await _core.AddScriptToExecuteOnDocumentCreatedAsync(boot);
            }
            catch
            {
            }
            if (_closing || IsDisposed) return;

            _shellTimeoutTimer.Start();
            _core.Navigate(ShellUrl);
        }
        catch (Exception ex)
        {
            HandleShellFailure("WebView2 初始化失败", ex, "ui-shell-failed");
        }
    }

    private bool ConfigureCore()
    {
        try
        {
            CoreWebView2Settings s = _core.Settings;
            s.AreDevToolsEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsBuiltInErrorPageEnabled = true;
            s.IsWebMessageEnabled = true;
            try { s.IsGeneralAutofillEnabled = false; } catch { }
            try { s.IsPasswordAutosaveEnabled = false; } catch { }
            try { s.AreBrowserAcceleratorKeysEnabled = false; } catch { }
            try { s.IsPinchZoomEnabled = false; } catch { }
            try { s.IsSwipeNavigationEnabled = false; } catch { }

            _core.SetVirtualHostNameToFolderMapping(VirtualHost, _webRoot, CoreWebView2HostResourceAccessKind.Allow);
            _core.NavigationStarting += OnNavigationStarting;
            _core.NavigationCompleted += OnNavigationCompleted;
            _core.WebMessageReceived += OnWebMessageReceived;
            _core.NewWindowRequested += OnNewWindowRequested;
            _core.ProcessFailed += OnProcessFailed;
            _core.DocumentTitleChanged += (_, _) =>
            {
                try
                {
                    if (!string.Equals(Text, ViewModelBuilder.AppTitle, StringComparison.Ordinal))
                    {
                        Text = ViewModelBuilder.AppTitle;
                    }
                }
                catch
                {
                }
            };
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("ui-shell-failed", "Could not configure WebView2", new { error = ex.ToString() });
            return false;
        }
    }

    private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
    {
        string uri = e.Uri ?? "";
        if (uri.StartsWith(VirtualHostOrigin, StringComparison.OrdinalIgnoreCase))
        {
            // A fresh document (initial load or reload) must report "ready" before views are pushed.
            try
            {
                if (e.NavigationKind == CoreWebView2NavigationKind.NewDocument
                    || e.NavigationKind == CoreWebView2NavigationKind.Reload)
                {
                    _jsReady = false;
                }
            }
            catch
            {
            }
            return;
        }
        e.Cancel = true;
        if (!_closing)
        {
            _log.Warn("ui-shell-nav-blocked", "Blocked web shell navigation outside the local shell", new { uri });
        }
    }

    private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!_closing)
        {
            _log.Warn("ui-shell-nav-blocked", "Blocked web shell new window request", new { uri = e.Uri ?? "" });
        }
    }

    private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_closing || IsDisposed) return;
        if (e.IsSuccess) return;
        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
        _jsReady = false;
        HandleShellFailure("界面页面加载失败（" + e.WebErrorStatus + "）", null, "ui-shell-failed");
    }

    private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_closing || IsDisposed) return;
        _log.Error("ui-shell-process-failed", "WebView2 process failed", new { kind = e.ProcessFailedKind.ToString() });
        bool recoverable = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited
            || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive;
        if (recoverable && _rendererReloads == 0 && _core != null)
        {
            _rendererReloads++;
            _jsReady = false;
            _lastSignature = null;
            try
            {
                _core.Reload();
                _shellTimeoutTimer.Start();
                return;
            }
            catch (Exception ex)
            {
                _log.Error("ui-shell-failed", "Could not reload the web shell after a renderer failure", new { error = ex.Message });
            }
        }
        HandleShellFailure("界面进程意外退出", null, "ui-shell-failed");
    }

    private void OnShellTimeout()
    {
        _shellTimeoutTimer.Stop();
        if (_jsReady || _webInitFailed || _closing || IsDisposed) return;
        HandleShellFailure("界面在限定时间内没有完成初始化", null, "ui-shell-failed");
    }

    private void HandleShellFailure(string message, Exception ex, string kind)
    {
        if (_closing || IsDisposed) return;
        bool first = !_webInitFailed;
        _webInitFailed = true;
        _jsReady = false;
        try { _shellTimeoutTimer.Stop(); } catch { }
        if (!first) return;
        string detail = ex != null ? ex.Message : "";
        string full = message + (string.IsNullOrEmpty(detail) ? "" : "：" + detail);
        _log.Error(kind, "Web shell unavailable; showing fallback text", new
        {
            message = full,
            webRoot = _webRoot,
            userDataFolder = _userDataFolder,
            error = ex?.ToString(),
        });
        ShowFallback(full);
    }

    private void ShowFallback(string reason)
    {
        if (_fallbackLabel == null || IsDisposed) return;
        _fallbackLabel.Text =
            "PhoneAudio 界面无法加载。\n\n" +
            reason + "\n\n" +
            "应用仍在后台运行；接收与托盘功能不受影响。\n" +
            "右键单击系统托盘中的 PhoneAudio 图标可退出。\n\n" +
            "如果问题持续出现，请确认已安装 Microsoft Edge WebView2 Runtime，并检查程序目录下的 Web 文件夹。";
        _fallbackLabel.Visible = true;
        _fallbackLabel.BringToFront();
        try { _webView.Visible = false; } catch { }
    }

    private void PostJson(object message)
    {
        if (_closing || IsDisposed || !_jsReady || _core == null) return;
        try
        {
            _core.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsJsonOptions));
        }
        catch (Exception ex)
        {
            if (!_postFailureLogged)
            {
                _postFailureLogged = true;
                _log.Error("ui-shell-failed", "Could not post a message to the web shell", new { error = ex.Message });
            }
        }
    }

    private void SendFocus(string target)
    {
        if (string.IsNullOrEmpty(target)) return;
        if (_closing || IsDisposed) return;
        if (!_jsReady || _core == null)
        {
            _pendingFocus = target;
            return;
        }
        try
        {
            _core.PostWebMessageAsJson(JsonSerializer.Serialize(new FocusMessage { Target = target }, JsJsonOptions));
        }
        catch (Exception ex)
        {
            _log.Error("ui-shell-failed", "Could not send the focus message", new { target, error = ex.Message });
        }
    }

    // =====================================================================
    //  Web shell -> host messages
    // =====================================================================

    private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_closing || IsDisposed) return;
        try
        {
            string raw = e.WebMessageAsJson;
            if (string.IsNullOrWhiteSpace(raw)) return;
            using JsonDocument doc = JsonDocument.Parse(raw);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                // Tolerate pages that post a JSON string instead of an object.
                string inner = root.GetString();
                if (string.IsNullOrWhiteSpace(inner)) return;
                using JsonDocument innerDoc = JsonDocument.Parse(inner);
                HandleWebMessage(innerDoc.RootElement);
                return;
            }
            HandleWebMessage(root);
        }
        catch (Exception ex)
        {
            _log.Error("ui-shell-message", "Could not process a web shell message", new { error = ex.Message });
        }
    }

    private void HandleWebMessage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return;
        string type = GetString(root, "type");
        if (string.IsNullOrEmpty(type)) return;
        switch (type)
        {
            case "ready":
                OnShellReady(root);
                break;
            case "rendered":
                OnShellRendered(root);
                break;
            case "jsError":
                _log.Error("ui-shell-js-error", "Web shell script error", new
                {
                    message = GetString(root, "message") ?? "",
                    source = GetString(root, "source") ?? "",
                    line = GetLong(root, "line"),
                });
                break;
            case "action":
                OnActionMessage(GetString(root, "action"));
                break;
            case "previousTrack":
            case "nextTrack":
            case "playPause":
                OnTransportCommand(type);
                break;
            case "seekTo":
                OnSeekTo(GetDouble(root, "seconds"));
                break;
            case "alertAction":
                OnAlertActionMessage(GetString(root, "action"));
                break;
            case "refresh":
                OnRefreshRequested();
                break;
            case "selectDevice":
                OnSelectDeviceMessage(GetString(root, "address"));
                break;
            case "buffer":
                OnBufferMessage(root);
                break;
            case "quality":
                OnQualityMessage(GetString(root, "value"));
                break;
            case "selectOutput":
                OnSelectOutputMessage(GetString(root, "id"));
                break;
            case "toggleDetails":
                OnToggleDetails();
                break;
            case "openLogs":
                OpenLogDirectory();
                break;
            case "hide":
                HideToTray();
                break;
            case "checkbox":
                OnCheckboxMessage(GetString(root, "name"), GetBool(root, "checked"));
                break;
            case "theme":
                OnThemeMessage(GetString(root, "preference"), GetString(root, "resolved"));
                break;
            default:
                _log.Warn("ui-shell-message", "Ignored unknown web shell message", new { type });
                break;
        }
    }

    private void OnShellReady(JsonElement root)
    {
        if (_closing || IsDisposed || _webInitFailed) return;
        try { _shellTimeoutTimer.Stop(); } catch { }
        _jsReady = true;
        double dpr = GetDouble(root, "dpr");
        string fonts = GetString(root, "fonts") ?? "";
        double viewportWidth = 0, viewportHeight = 0;
        if (root.TryGetProperty("viewport", out JsonElement viewport) && viewport.ValueKind == JsonValueKind.Object)
        {
            viewportWidth = GetDouble(viewport, "width");
            viewportHeight = GetDouble(viewport, "height");
        }
        string systemTheme = GetString(root, "systemTheme");
        bool reducedMotion = GetBool(root, "reducedMotion");
        long elapsedMs = -1;
        try { elapsedMs = (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; } catch { }

        if (!string.IsNullOrEmpty(systemTheme) && _themePreference == HostTheme.Auto)
        {
            string resolved = HostTheme.Normalize(systemTheme) == HostTheme.Dark ? HostTheme.Dark : HostTheme.Light;
            if (!string.Equals(resolved, _themeResolved, StringComparison.OrdinalIgnoreCase))
            {
                _themeResolved = resolved;
                ApplyHostPalette();
            }
        }

        _log.Info("ui-shell-ready", "Web shell reported ready", new
        {
            elapsedMs,
            dpr,
            fonts,
            viewportWidth,
            viewportHeight,
            systemTheme = systemTheme ?? "",
            reducedMotion,
            theme = _themeResolved,
            themePreference = _themePreference,
        });

        // Resend the complete view after every ready/reload; no pushes happened before now.
        ForceUpdateUi();

        if (!string.IsNullOrEmpty(_pendingFocus))
        {
            string target = _pendingFocus;
            _pendingFocus = null;
            SendFocus(target);
        }
    }

    private void OnShellRendered(JsonElement root)
    {
        if (!_jsReady || _closing) return;
        long rev = GetLong(root, "rev");
        string stateKey = GetString(root, "stateKey") ?? "";
        string activeElement = GetString(root, "activeElement") ?? "";
        double scrollTop = GetDouble(root, "scrollTop");
        double scrollHeight = GetDouble(root, "scrollHeight");
        double clientHeight = GetDouble(root, "clientHeight");

        // Log once per state/focus change. Meter-only repaints keep the same state key, which
        // avoids flooding "最近事件" and prevents a log -> view -> rendered feedback loop.
        string key = stateKey + "|" + activeElement;
        if (string.Equals(key, _lastRenderedKey, StringComparison.Ordinal)) return;
        _lastRenderedKey = key;
        _log.Info("ui-shell-rendered", "Web shell rendered view", new
        {
            rev,
            stateKey,
            activeElement,
            scrollTop,
            scrollHeight,
            clientHeight,
        });
    }

    private void OnActionMessage(string action)
    {
        string normalized = (action ?? "").Trim().ToLowerInvariant();
        // The primary button is the only plain "action" the page sends; accept a missing
        // action field as the start/stop toggle as well.
        if (normalized.Length == 0) normalized = "start";
        switch (normalized)
        {
            case "start":
                StartReceiving();
                break;
            case "stop":
                StopReceiving();
                break;
            case "toggle":
                OnStartButtonClick();
                break;
            case "refresh":
                OnRefreshRequested();
                break;
            case "openlogs":
                OpenLogDirectory();
                break;
            case "hide":
                HideToTray();
                break;
            case "soundsettings":
                OpenSoundSettings();
                break;
            case "bluetoothsettings":
                OpenBluetoothSettings();
                break;
            default:
                _log.Warn("ui-shell-message", "Ignored unknown action message", new { action = action ?? "" });
                break;
        }
    }

    private void OnAlertActionMessage(string action)
    {
        _userActed = true;
        switch ((action ?? "").Trim().ToLowerInvariant())
        {
            case "soundsettings":
                OpenSoundSettings();
                break;
            case "refresh":
                _ = RefreshDevicesAsync(autoConnect: false);
                break;
            case "bluetoothsettings":
                OpenBluetoothSettings();
                break;
            default:
                _log.Warn("ui-shell-message", "Ignored unknown alert action", new { action = action ?? "" });
                break;
        }
    }

    private void OnRefreshRequested()
    {
        _userActed = true;
        _log.Info("ui-refresh", "User requested device refresh");
        _ = RefreshDevicesAsync(autoConnect: false);
    }

    private void OnSelectDeviceMessage(string address)
    {
        if (string.IsNullOrEmpty(address)) return;
        if (_model != null && !_model.CanChangeSource) return; // receiving: source is locked
        PhoneDevice device = _devices.FirstOrDefault(d => string.Equals(d.Address, address, StringComparison.OrdinalIgnoreCase));
        if (device == null) return;
        if (_ctx.Selected != null && string.Equals(_ctx.Selected.Address, device.Address, StringComparison.OrdinalIgnoreCase)) return;
        _userActed = true;
        _ctx.Selected = device;
        _settings.SelectedDeviceId = device.Address;
        try { _settings.Save(AppPaths.SettingsFile); } catch { }
        _log.Info("ui-source", "User selected iPhone source", new { address = device.Address, name = device.Name });
        UpdateUi();
    }

    private void OnBufferMessage(JsonElement root)
    {
        int delta = (int)Math.Clamp(GetLong(root, "delta"), -1000, 1000);
        if (delta == 0) return;
        int current = AudioProfile.NormalizeBuffer(_settings.BufferMs);
        int next = AudioProfile.NormalizeBuffer(current + delta);
        if (next == current) return;
        _userActed = true;
        _settings.BufferMs = next;
        SaveSettings();
        _engine.UpdateBufferTarget(next);
        _log.Info("ui-audio", "Buffer target changed", new { bufferMs = next, delta });
        UpdateUi();
    }

    private void OnQualityMessage(string value)
    {
        string quality = AudioProfile.NormalizeQuality(value);
        int recommended = AudioProfile.RecommendedBufferMs(quality);
        if (string.Equals(_settings.AudioQuality, quality, StringComparison.Ordinal) && _settings.BufferMs == recommended) return;
        _userActed = true;
        _settings.AudioQuality = quality;
        _settings.BufferMs = recommended;
        SaveSettings();
        _engine.UpdateBufferTarget(recommended);
        _log.Info("ui-audio", "Audio quality preset changed", new { quality, bufferMs = recommended });
        UpdateUi();
    }

    private void OnSelectOutputMessage(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        OutputEndpointInfo device = _outputDevices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (device == null)
        {
            _outputFeedback = "所选输出设备已不可用，请从列表重新选择。";
            _log.Warn("ui-output", "Selected output endpoint is not in the active list", new { id });
            UpdateUi();
            return;
        }
        _userActed = true;
        if (OutputEndpointCatalog.TrySetDefault(id, out string error))
        {
            _outputFeedback = "";
            _log.Info("ui-output", "Changed the Windows default output", new { id, name = device.Name });
            _lastOutputRefreshUtc = DateTime.MinValue;
            RefreshOutputDevices();
        }
        else
        {
            _outputFeedback = "无法切换默认输出：" + error;
            _log.Error("ui-output", "Could not change the Windows default output", new { id, error });
        }
        UpdateUi();
    }

    private void RefreshOutputDevices()
    {
        _lastOutputRefreshUtc = DateTime.UtcNow;
        List<OutputEndpointInfo> devices = OutputEndpointCatalog.EnumerateActive(out string error);
        if (!string.IsNullOrEmpty(error))
        {
            if (!string.Equals(_outputDevicesError, error, StringComparison.Ordinal))
            {
                _log.Error("ui-output", "Could not enumerate output devices", new { error });
            }
            _outputDevicesError = error;
            _outputDevices = devices;
            return;
        }
        if (!string.IsNullOrEmpty(_outputDevicesError))
        {
            _log.Info("ui-output", "Output devices are available again");
        }
        _outputDevicesError = "";
        _outputDevices = devices;
    }

    private void OnToggleDetails()
    {
        _userActed = true;
        _expanded = !_expanded;
        UpdateUi();
    }

    private void OnCheckboxMessage(string name, bool isChecked)
    {
        switch ((name ?? "").Trim().ToLowerInvariant())
        {
            case "autoreconnect":
                OnAutoReconnectChanged(isChecked);
                break;
            case "autoconnect":
                OnAutoConnectChanged(isChecked);
                break;
            case "startwithwindows":
                OnStartWithWindowsChanged(isChecked);
                break;
            case "onlineartwork":
                OnOnlineArtworkChanged(isChecked);
                break;
            default:
                _log.Warn("ui-shell-message", "Ignored unknown checkbox message", new { name = name ?? "", @checked = isChecked });
                break;
        }
    }

    private void OnAutoReconnectChanged(bool value)
    {
        _userActed = true;
        _settings.AutoReconnect = value;
        SaveSettings();
        _engine.UpdateAutoReconnect(value);
        _log.Info("ui-auto-reconnect", "Auto reconnect preference changed", new { enabled = _settings.AutoReconnect });
        UpdateUi();
    }

    private void OnAutoConnectChanged(bool value)
    {
        _userActed = true;
        _settings.AutoConnectOnLaunch = value;
        SaveSettings();
        _log.Info("ui-auto-connect", "Auto connect on launch preference changed", new { enabled = _settings.AutoConnectOnLaunch });
        UpdateUi();
    }

    private void OnOnlineArtworkChanged(bool value)
    {
        _userActed = true;
        _settings.OnlineArtwork = value;
        SaveSettings();
        if (!value)
        {
            // Stop showing covers at once; the on-disk cache is kept.
            _artworkDataUri = null;
            _artworkAlbumKey = null;
        }
        else
        {
            // Allow an immediate lookup for the current track.
            _artworkAttemptedAlbumKey = null;
            _npTrackSinceUtc = DateTime.UtcNow.AddSeconds(-2);
        }
        _log.Info("ui-online-artwork", "Online artwork preference changed", new { enabled = _settings.OnlineArtwork });
        UpdateUi();
    }

    private void OnStartWithWindowsChanged(bool value)
    {
        _userActed = true;
        if (!StartupRegistration.TrySet(value, out string error))
        {
            _log.Error("ui-startup", "Could not update Windows startup entry", new { enabled = value, error });
            _viewCtx.StartupEnabled = StartupRegistration.IsEnabled();
            ShowFooterFeedback("未能修改开机自启", "设置已恢复原状。请确认当前 Windows 用户有权限后再试。");
            UpdateUi();
            return;
        }
        ClearFooterFeedback();
        _log.Info("ui-startup", "Windows startup preference changed", new { enabled = value, exe = Application.ExecutablePath });
        UpdateUi();
    }

    private void OnThemeMessage(string preference, string resolved)
    {
        string normalized = HostTheme.Normalize(preference);
        string resolvedNormalized;
        if (string.Equals(resolved, HostTheme.Dark, StringComparison.OrdinalIgnoreCase)) resolvedNormalized = HostTheme.Dark;
        else if (string.Equals(resolved, HostTheme.Light, StringComparison.OrdinalIgnoreCase)) resolvedNormalized = HostTheme.Light;
        else resolvedNormalized = HostTheme.Resolve(normalized);

        bool preferenceChanged = !string.Equals(normalized, _themePreference, StringComparison.OrdinalIgnoreCase);
        bool resolvedChanged = !string.Equals(resolvedNormalized, _themeResolved, StringComparison.OrdinalIgnoreCase);
        _themePreference = normalized;
        _themeResolved = resolvedNormalized;

        if (!string.Equals(_settings.ThemePreference, normalized, StringComparison.Ordinal))
        {
            _settings.ThemePreference = normalized;
            SaveSettings();
        }
        if (preferenceChanged || resolvedChanged)
        {
            ApplyHostPalette();
            _log.Info("ui-theme", "Theme changed", new { preference = normalized, resolved = resolvedNormalized });
        }
        UpdateUi();
    }

    // =====================================================================
    //  View model push
    // =====================================================================

    private void OnTick()
    {
        if (_closing || IsDisposed || _inTick) return;
        _inTick = true;
        try
        {
            UpdateUi();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            _inTick = false;
        }
    }

    private void ForceUpdateUi()
    {
        _lastSignature = null;
        _lastLogReadUtc = DateTime.MinValue;
        UpdateUi();
    }

    private void PushView(ReceiverStatus model, EngineSnapshot snap)
    {
        ViewModelContext c = _viewCtx;
        c.Rev = 0;
        ViewState state = ViewModelBuilder.Build(model, snap, _ctx, c);
        string signature = JsonSerializer.Serialize(state, JsJsonOptions);
        if (string.Equals(signature, _lastSignature, StringComparison.Ordinal))
        {
            return;
        }
        _lastSignature = signature;
        _rev++;
        state.Rev = _rev;
        PostJson(new ViewMessage { State = state });
    }

    private void UpdateUi()
    {
        if (_closing || IsDisposed) return;
        try
        {
            EngineSnapshot snap = _engine.Snapshot();
            if (snap.Enabled && snap.Opened) _connectedSinceStart = true;
            _ctx.EverStarted = _everStarted;
            _ctx.ConnectedSinceStart = _connectedSinceStart;
            _ctx.UserStopped = _userStopped && !snap.Enabled && !snap.StopRequested && snap.Failure == null;

            ReceiverStatus model = ReceiverStatusBuilder.From(snap, _ctx);
            _model = model;

            // tray: icon/tooltip/menu mirror the same ReceiverStatus as the window
            UpdateTray(model);

            if (_lastEnabled != model.Enabled)
            {
                _lastEnabled = model.Enabled;
                _log.Info("ui-state", "Receiver state changed", new { mainStatus = model.MainStatus, enabled = model.Enabled, opened = snap.Opened, streaming = snap.Streaming });
            }

            // Recent events are re-read at most every 950 ms. The WebView shell's per-render
            // diagnostics stay in the JSONL log but would otherwise drown out real events here.
            DateTime now = DateTime.UtcNow;
            if (_lastOutputRefreshUtc == DateTime.MinValue || (now - _lastOutputRefreshUtc).TotalSeconds >= 2)
            {
                RefreshOutputDevices();
            }
            if (_lastLogReadUtc == DateTime.MinValue || (now - _lastLogReadUtc).TotalMilliseconds >= 950)
            {
                _lastLogReadUtc = now;
                List<LogEntry> recent = _log.Recent(400)
                    .Where(e => !IsShellDiagnostic(e))
                    .TakeLast(9)
                    .ToList();
                _logsText = ViewModelBuilder.BuildLogsText(recent, out int count);
                _logCount = count;
            }

            ViewModelContext c = _viewCtx;
            c.ElapsedMs = _uptime.ElapsedMilliseconds;
            c.Theme = _themeResolved;
            c.ThemePreference = _themePreference;
            c.IconDataUri = EnsureIconDataUri();
            c.Expanded = _expanded;
            c.LogsText = _logsText;
            c.LogCount = _logCount;
            c.AutoConnectChecked = _settings.AutoConnectOnLaunch;
            c.AutoReconnectChecked = _settings.AutoReconnect;
            c.OnlineArtworkChecked = _settings.OnlineArtwork;
            c.StartupEnabled = StartupRegistration.IsEnabled();
            c.LoadingDevices = _ctx.LoadingDevices;
            c.FooterFeedback = _footerFeedback;
            c.DetailFeedback = _detailFeedback;
            c.Devices.Clear();
            c.Devices.AddRange(_devices);
            c.SelectedAddress = _ctx.Selected?.Address ?? "";
            c.BufferMs = _settings.BufferMs;
            c.AudioQuality = _settings.AudioQuality;
            c.OutputDevices.Clear();
            c.OutputDevices.AddRange(_outputDevices);
            c.OutputDevicesError = _outputDevicesError;
            c.OutputFeedback = _outputFeedback;
            c.NowPlaying = BuildNowPlayingView();

            PushView(model, snap);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private static bool IsShellDiagnostic(LogEntry e) =>
        e.Kind == "ui-shell-rendered" || e.Kind == "ui-shell-ready";

    private string EnsureIconDataUri()
    {
        if (_iconDataUri != null) return _iconDataUri;
        try
        {
            using Bitmap bmp = UiIcons.ToBitmap(UiIcons.BaseResource, new Size(128, 128));
            using MemoryStream ms = new();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            _iconDataUri = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            _iconDataUri = "";
        }
        return _iconDataUri;
    }

    // =====================================================================
    //  Behavior actions (ported from the pre-WebView2 window)
    // =====================================================================

    private async void OnShown(object sender, EventArgs e)
    {
        if (_closing) return;
        UpdateUi();
        _timer.Start();
        Task shellInit = InitializeWebShellAsync();
        await RefreshDevicesAsync(autoConnect: true);
        ApplyInitialFocus();
        await shellInit;
    }

    private void ApplyInitialFocus()
    {
        if (_initialFocusApplied) return;
        if (!_ctx.ScanCompletedOnce) return;
        _initialFocusApplied = true;
        if (_userActed || IsDisposed || !IsHandleCreated || !Visible) return;
        string target = _model != null && _model.ButtonEnabled && !_model.ButtonBusy
            ? "startButton"
            : "detailsToggle";
        SendFocus(target);
    }

    private async Task RefreshDevicesAsync(bool autoConnect)
    {
        if (_loadingDevices) return;
        _loadingDevices = true;
        _ctx.LoadingDevices = true;
        _ctx.ScanFailure = null;
        string selectedAddress = _ctx.Selected?.Address;
        UpdateUi();
        try
        {
            var devices = await DeviceCatalog.FindBondedIphonesAsync(_log);
            _devices = devices ?? new List<PhoneDevice>();
            PhoneDevice select = null;
            int bestScore = -1;
            foreach (var d in _devices)
            {
                int score = d.BluetoothConnected ? 1 : 0;
                if (score > bestScore) { bestScore = score; select = d; }
            }
            // The previous selection wins regardless of Bluetooth state; otherwise the first
            // Bluetooth-connected device (ties go to the first in catalog order).
            if (selectedAddress != null)
            {
                PhoneDevice previous = _devices.FirstOrDefault(d => string.Equals(d.Address, selectedAddress, StringComparison.OrdinalIgnoreCase));
                if (previous != null) select = previous;
            }
            if (select != null)
            {
                _ctx.Selected = _devices.FirstOrDefault(d => d.Address == select.Address) ?? select;
            }
            else
            {
                _ctx.Selected = null;
            }
            _ctx.ScanCompletedOnce = true;
            _log.Info("ui-source", "Device scan finished", new { count = _devices.Count, connected = _devices.Count(d => d.BluetoothConnected) });
            if (autoConnect && _settings.AutoConnectOnLaunch && !_autoConnectAttempted && select != null)
            {
                _autoConnectAttempted = true;
                var chosen = _devices.FirstOrDefault(d => d.Address == select.Address);
                if (chosen != null)
                {
                    _log.Info("ui-auto-connect", "Launch auto-connect enabled; connecting to selected iPhone", new { address = chosen.Address });
                    StartSelectedDevice(chosen);
                }
            }
        }
        catch (Exception ex)
        {
            _ctx.ScanCompletedOnce = true;
            _ctx.ScanFailure = new ReceiverFailure(ReceiverFailureKind.ScanFailed, ex.Message);
            _log.Error("ui-source", "Device scan failed", new { ex.Message });
        }
        finally
        {
            _loadingDevices = false;
            _ctx.LoadingDevices = false;
            UpdateUi();
        }
    }

    private void StartSelectedDevice(PhoneDevice device)
    {
        _log.Info("ui-start", "User requested start receiving", new { address = device.Address, name = device.Name });
        _everStarted = true;
        _userStopped = false;
        _connectedSinceStart = false;
        _engine.Enable(device);
        UpdateUi();
    }

    // Tray menu keeps the legacy single toggle; the web page sends explicit
    // start/stop from its two separate buttons. Start must never stop and
    // stop must never start, whatever state the page last rendered.
    private void OnStartButtonClick()
    {
        EngineSnapshot snap = _engine.Snapshot();
        if (snap.Enabled || snap.StopRequested) StopReceiving();
        else StartReceiving();
    }

    private void StartReceiving()
    {
        _userActed = true;
        if (_model == null || _model.ButtonBusy) return;
        EngineSnapshot snap = _engine.Snapshot();
        if (snap.Enabled || snap.StopRequested)
        {
            _log.Info("ui-start", "Start ignored: receiver is already enabled");
            return;
        }
        if (!_model.ButtonEnabled)
        {
            _log.Warn("ui-start", "Start ignored: no bonded iPhone selected");
            return;
        }
        _userStopped = false;
        PhoneDevice device = _ctx.Selected;
        if (device == null)
        {
            _log.Warn("ui-start", "No bonded iPhone selected for start");
            UpdateUi();
            return;
        }
        StartSelectedDevice(device);
    }

    private void StopReceiving()
    {
        _userActed = true;
        if (_model == null || _model.ButtonBusy) return;
        EngineSnapshot snap = _engine.Snapshot();
        if (!snap.Enabled && !snap.StopRequested)
        {
            _log.Info("ui-stop", "Stop ignored: receiver is not enabled");
            return;
        }
        _log.Info("ui-stop", "User requested stop receiving");
        _engine.Disable();
        _userStopped = true;
        UpdateUi();
    }

    // Song transport (previous / play-pause / next) goes through the Apple
    // Media Service GATT channel (AmsClient, verified on this machine
    // 2026-12-27). The page keeps these buttons disabled until
    // view.nowPlaying.canPlayPause/canPrevious/canNext become true.
    private void OnTransportCommand(string command)
    {
        _userActed = true;
        AmsSnapshot snap = _ams.Snapshot();
        if (!snap.Connected)
        {
            _log.Warn("ui-transport", "Song transport command received but AMS is not connected", new { command, backend = "ams-disconnected" });
            ShowFooterFeedback("还不能控制 iPhone 播放", "播放控制（AMS）尚未连接；接收不受影响。");
            return;
        }
        byte commandId = command switch
        {
            "previousTrack" => AmsClient.CommandPreviousTrack,
            "nextTrack" => AmsClient.CommandNextTrack,
            _ => AmsClient.CommandTogglePlayPause,
        };
        _log.Info("ui-transport", "User requested song transport command", new { command, commandId = (int)commandId });
        _ = _ams.SendCommandAsync(commandId, command);
    }

    // Progress-bar drag: the page posts the target position; AmsClient
    // closes the loop with SkipForward/SkipBackward because AMS has no
    // absolute-seek command. See SeekPlanner for the precision limit.
    private void OnSeekTo(double seconds)
    {
        _userActed = true;
        AmsSnapshot snap = _ams.Snapshot();
        if (!snap.Connected || snap.DurationSeconds <= 0)
        {
            _log.Warn("ui-seek", "Seek received but AMS/duration unavailable", new
            {
                seconds,
                connected = snap.Connected,
                durationSeconds = snap.DurationSeconds
            });
            return;
        }
        _log.Info("ui-seek", "User dragged progress bar", new
        {
            targetSeconds = Math.Round(seconds, 1),
            fromSeconds = Math.Round(snap.ElapsedSeconds, 1),
            durationSeconds = snap.DurationSeconds
        });
        _ = _ams.SeekToAsync(seconds);
    }

    private NowPlayingView BuildNowPlayingView()
    {
        AmsSnapshot snap = _ams.Snapshot();
        if (!snap.Connected)
        {
            _npTrackKey = null;
            return null;
        }
        var track = new ArtworkTrack(snap.Title, snap.Artist, snap.Album, snap.DurationSeconds);
        if (!string.Equals(track.TrackKey, _npTrackKey, StringComparison.Ordinal))
        {
            _npTrackKey = track.TrackKey;
            _npTrackSinceUtc = DateTime.UtcNow;
            // A new album must not keep showing the previous cover.
            if (!string.Equals(track.AlbumKey, _artworkAlbumKey, StringComparison.Ordinal))
            {
                _artworkDataUri = null;
                _artworkAlbumKey = null;
            }
        }
        MaybeStartArtworkLookup(track);
        bool Supports(int id) => snap.SupportedCommands.Count == 0 || snap.SupportedCommands.Contains(id);
        return new NowPlayingView
        {
            Title = snap.Title,
            Artist = snap.Artist,
            Album = snap.Album,
            ArtworkDataUri = _settings.OnlineArtwork &&
                             string.Equals(track.AlbumKey, _artworkAlbumKey, StringComparison.Ordinal)
                ? _artworkDataUri
                : null,
            ElapsedSeconds = snap.ElapsedSeconds,
            DurationSeconds = snap.DurationSeconds,
            IsPlaying = snap.IsPlaying,
            CanPrevious = Supports(AmsClient.CommandPreviousTrack),
            CanNext = Supports(AmsClient.CommandNextTrack),
            CanPlayPause = Supports(AmsClient.CommandTogglePlayPause),
            // The supported set arrives only by notification (the
            // RemoteCommand characteristic is write+notify), so an empty
            // set means "not told yet", not "unsupported": allow the
            // first drag as a probe, and let AmsClient disable dragging
            // for a player that proves it ignores skip commands.
            CanSeek = snap.DurationSeconds > 0 && !snap.SeekUnsupported &&
                      (Supports(AmsClient.CommandSkipForward) ||
                       Supports(AmsClient.CommandSkipBackward)),
        };
    }

    // Starts one artwork lookup for the current track when every gate
    // passes: setting on, artist+album+title+duration present, and the
    // track identity stable for over a second (NetEase lyric rotation
    // keeps changing the title, so it never gets this far; empty artist
    // or zero duration are rejected by IsComplete). Misses retry after
    // 15 minutes at most. The placeholder stays until a confident match.
    private void MaybeStartArtworkLookup(ArtworkTrack track)
    {
        if (!_settings.OnlineArtwork) return;
        if (!ArtworkMatcher.IsComplete(track)) return;
        string albumKey = track.AlbumKey;
        if (string.Equals(albumKey, _artworkAlbumKey, StringComparison.Ordinal) && _artworkDataUri != null) return;
        if (string.Equals(albumKey, _artworkInFlightAlbumKey, StringComparison.Ordinal)) return;
        if (string.Equals(albumKey, _artworkAttemptedAlbumKey, StringComparison.Ordinal) &&
            DateTime.UtcNow - _artworkAttemptedUtc < TimeSpan.FromMinutes(15)) return;
        if (DateTime.UtcNow - _npTrackSinceUtc < TimeSpan.FromMilliseconds(1200)) return;

        _artworkInFlightAlbumKey = albumKey;
        _artworkAttemptedAlbumKey = albumKey;
        _artworkAttemptedUtc = DateTime.UtcNow;
        _ = Task.Run(async () =>
        {
            string dataUri = null;
            try
            {
                dataUri = await _artwork.GetDataUriAsync(track).ConfigureAwait(false);
            }
            catch
            {
                // ArtworkLookup already swallows network errors; never
                // let a cover lookup disturb playback or the UI.
            }
            try
            {
                if (IsDisposed || _closing) return;
                BeginInvoke((Action)(() =>
                {
                    if (string.Equals(_artworkInFlightAlbumKey, albumKey, StringComparison.Ordinal))
                        _artworkInFlightAlbumKey = null;
                    if (dataUri != null && _settings.OnlineArtwork)
                    {
                        _artworkAlbumKey = albumKey;
                        _artworkDataUri = dataUri;
                    }
                    UpdateUi();
                }));
            }
            catch
            {
                // Window closing while the lookup finished.
            }
        });
    }

    private void ShowFooterFeedback(string title, string detail)
    {
        _footerFeedback = new FooterFeedbackView
        {
            Visible = true,
            Title = title ?? "",
            Detail = detail ?? "",
        };
        UpdateUi();
    }

    private void ClearFooterFeedback()
    {
        if (!_footerFeedback.Visible) return;
        _footerFeedback = new FooterFeedbackView { Visible = false, Title = "", Detail = "" };
        UpdateUi();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save(AppPaths.SettingsFile);
        }
        catch (Exception ex)
        {
            _log.Error("ui-settings", "Could not save settings", new { ex.Message });
            ShowFooterFeedback("无法保存设置", "请检查数据目录是否可写。本次修改只在当前运行期间有效。");
        }
    }

    private void OpenLogDirectory()
    {
        try
        {
            string dir = AppPaths.LogDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            _detailFeedback = new DetailFeedbackView { Visible = false, Text = "" };
            _log.Info("ui-logs", "Opened log directory", new { dir });
            UpdateUi();
        }
        catch (Exception ex)
        {
            _log.Error("ui-logs", "Could not open log directory", new { ex.Message });
            _detailFeedback = new DetailFeedbackView { Visible = true, Text = "未能打开日志目录。日志文件位于：" + _log.FilePath };
            UpdateUi();
        }
    }

    private void OpenSoundSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
            _log.Info("ui-sound", "Opened Windows sound settings");
        }
        catch (Exception ex)
        {
            _log.Error("ui-sound", "Could not open Windows sound settings", new { ex.Message });
            ShowFooterFeedback("未能打开 Windows 声音设置", "请按 Win+I 打开“设置 > 系统 > 声音”，选择一个播放设备。");
        }
    }

    private void OpenBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    // =====================================================================
    //  Tray
    // =====================================================================

    private void BuildTray()
    {
        HostPalette palette = HostTheme.GetPalette(_themeResolved);
        _trayRenderer = new TrayMenuRenderer(palette);
        _trayMenu = new ContextMenuStrip
        {
            Renderer = _trayRenderer,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = palette.TrayBack,
            ForeColor = palette.TrayText,
            Padding = new Padding(4),
        };
        _trayMenu.Opening += (_, _) => UpdateUi();

        _trayStatusItem = new ToolStripMenuItem("● PhoneAudio")
        {
            Enabled = false,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
        };
        _trayToggleItem = new ToolStripMenuItem("启用并接收");
        _trayToggleItem.Click += (_, _) => { UpdateUi(); OnStartButtonClick(); };
        _trayShowItem = new ToolStripMenuItem("显示主窗口");
        _trayShowItem.Click += (_, _) => ShowFromTray();
        _trayOpenLogItem = new ToolStripMenuItem("打开日志");
        _trayOpenLogItem.Click += (_, _) => OpenLogDirectory();
        _trayExitItem = new ToolStripMenuItem("退出 PhoneAudio");
        _trayExitItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.Add(_trayStatusItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_trayToggleItem);
        _trayMenu.Items.Add(_trayShowItem);
        _trayMenu.Items.Add(_trayOpenLogItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_trayExitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = UiIcons.Tray(false),
            Text = "PhoneAudio",
            Visible = true,
            ContextMenuStrip = _trayMenu,
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowFromTray();
        };
    }

    private void UpdateTray(ReceiverStatus model)
    {
        bool attention = model.NeedsAttention;
        string tooltip = string.IsNullOrWhiteSpace(model.TrayText) ? "PhoneAudio" : model.TrayText;
        if (!string.Equals(_trayIcon.Text, tooltip, StringComparison.Ordinal))
        {
            try { _trayIcon.Text = tooltip; } catch { }
        }
        if (_lastTrayAttention != attention)
        {
            try { _trayIcon.Icon = UiIcons.Tray(attention); } catch { }
        }
        _lastTrayAttention = attention;

        bool trayActionEnabled = model.ButtonEnabled && !model.ButtonBusy;
        string trayStatus = model.TrayStatus;
        _trayStatusItem.Text = "● " + trayStatus;
        _trayStatusItem.AccessibleName = "当前状态：" + trayStatus;
        _trayStatusItem.Enabled = false;
        // Same text/enabled rules as the window's primary button; the busy "正在停止…"
        // state is never clickable from the tray.
        _trayToggleItem.Text = model.ButtonText;
        _trayToggleItem.Enabled = trayActionEnabled;
        LogTrayState(model, attention, tooltip, trayStatus, trayActionEnabled);
    }

    private void LogTrayState(ReceiverStatus model, bool attention, string tooltip, string status, bool actionEnabled)
    {
        string signature = (attention ? "attention" : "base") + "|" + tooltip + "|" + status + "|" + model.ButtonText + "|" + actionEnabled;
        if (string.Equals(signature, _trayStateSignature, StringComparison.Ordinal)) return;
        _trayStateSignature = signature;
        _log.Info("ui-tray", "Tray state updated", new
        {
            icon = attention ? "attention" : "base",
            tooltip,
            status,
            action = model.ButtonText,
            actionEnabled,
        });
    }

    private void HideToTray()
    {
        if (_closing || IsDisposed) return;
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            try
            {
                _trayIcon.ShowBalloonTip(3000, "PhoneAudio", "已隐藏到托盘，接收继续。右键托盘图标可退出。", ToolTipIcon.Info);
            }
            catch
            {
            }
        }
        Hide();
        _log.Info("ui-tray", "Window hidden to tray");
    }

    private void ShowFromTray()
    {
        if (_closing || IsDisposed) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void ExitApplication()
    {
        _reallyExit = true;
        Close();
    }

    // =====================================================================
    //  Closing / shutdown
    // =====================================================================

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_reallyExit && _trayIcon != null && _trayIcon.Visible)
        {
            e.Cancel = true;
            _log.Info("ui-tray", "Window closed by user; hiding to tray");
            HideToTray();
            return;
        }
        if (_closing) return;
        _closing = true;
        try { _timer.Stop(); } catch { }
        try { _shellTimeoutTimer.Stop(); } catch { }
        try
        {
            EngineSnapshot snap = _engine.Snapshot();
            if (snap.Enabled)
            {
                _log.Info("app", "Stopping receiver during shutdown");
                _engine.Disable();
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 5000)
                {
                    Application.DoEvents();
                    snap = _engine.Snapshot();
                    if (!snap.Enabled) break;
                    Thread.Sleep(50);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("app", "Shutdown failed", new { ex.Message });
        }
        _log.Info("app", "Application exited", new { exe = Application.ExecutablePath, version = Application.ProductVersion });
    }

    private void OnFormClosed(object sender, FormClosedEventArgs e)
    {
        try { _timer.Stop(); } catch { }
        try { _timer.Dispose(); } catch { }
        try { _shellTimeoutTimer.Stop(); } catch { }
        try { _shellTimeoutTimer.Dispose(); } catch { }
        try
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }
        catch
        {
        }
        try { _trayMenu?.Dispose(); } catch { }
        try { _trayStatusItem?.Font?.Dispose(); } catch { }
        try { _ams?.Dispose(); } catch { }
        try { _fallbackFont.Dispose(); } catch { }
    }

    // =====================================================================
    //  JSON helpers
    // =====================================================================

    private static string GetString(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value)) return null;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            default:
                return value.ToString();
        }
    }

    private static bool GetBool(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value)) return false;
        switch (value.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.String:
                return bool.TryParse(value.GetString(), out bool parsed) && parsed;
            case JsonValueKind.Number:
                return value.TryGetInt32(out int number) && number != 0;
            default:
                return false;
        }
    }

    private static double GetDouble(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number)) return number;
        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number))
        {
            return number;
        }
        return 0;
    }

    private static long GetLong(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value)) return 0;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out long number)) return number;
            if (value.TryGetDouble(out double d)) return (long)d;
        }
        if (value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long parsed))
        {
            return parsed;
        }
        return 0;
    }

    // =====================================================================
    //  Theme-aware tray menu renderer
    // =====================================================================

    private sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
    {
        public HostPalette Palette { get; set; }

        public TrayMenuRenderer(HostPalette palette) : base(new TrayColorTable(palette))
        {
            Palette = palette;
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Palette.TrayBack);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Palette.TrayBorder);
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Rectangle r = new Rectangle(2, 0, Math.Max(0, e.Item.Width - 4), e.Item.Height);
            using var brush = new SolidBrush(Palette.TrayHover);
            e.Graphics.FillRectangle(brush, r);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Palette.TraySeparator);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 8, y, Math.Max(8, e.Item.Width - 8), y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Palette.TrayText : Palette.TrayDisabled;
            base.OnRenderItemText(e);
        }
    }

    private sealed class TrayColorTable : ProfessionalColorTable
    {
        private readonly HostPalette _palette;

        public TrayColorTable(HostPalette palette)
        {
            _palette = palette;
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => _palette.TrayBack;
        public override Color MenuBorder => _palette.TrayBorder;
        public override Color MenuItemBorder => _palette.TrayHover;
        public override Color MenuItemSelected => _palette.TrayHover;
        public override Color MenuItemSelectedGradientBegin => _palette.TrayHover;
        public override Color MenuItemSelectedGradientEnd => _palette.TrayHover;
        public override Color MenuItemPressedGradientBegin => _palette.TrayHover;
        public override Color MenuItemPressedGradientEnd => _palette.TrayHover;
        public override Color ImageMarginGradientBegin => _palette.TrayBack;
        public override Color ImageMarginGradientMiddle => _palette.TrayBack;
        public override Color ImageMarginGradientEnd => _palette.TrayBack;
        public override Color SeparatorDark => _palette.TraySeparator;
        public override Color SeparatorLight => _palette.TraySeparator;
    }
}
