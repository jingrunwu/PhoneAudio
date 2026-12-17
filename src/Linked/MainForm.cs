using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;

namespace Linked;

public sealed class MainForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string pszSubIdList);

    private static readonly Color HeaderBack = UiTheme.HeaderBack;
    private static readonly Color PageBack = UiTheme.PageBack;
    private static readonly Color CardBack = UiTheme.CardBack;
    private static readonly Color BorderColor = UiTheme.Border;
    private static readonly Color TextDark = UiTheme.Text;
    private static readonly Color TextMuted = UiTheme.Muted;
    private static readonly Color Accent = UiTheme.Accent;
    private static readonly Color AccentHover = UiTheme.AccentHover;
    private static readonly Color AccentDown = UiTheme.AccentDown;
    private static readonly Color Danger = UiTheme.Danger;
    private static readonly Color DangerHover = UiTheme.DangerHover;
    private static readonly Color DangerText = UiTheme.DangerText;
    private static readonly Color WarningBack = UiTheme.WarningBack;
    private static readonly Color WarningFore = UiTheme.WarningFore;

    private readonly AppLog _log;
    private readonly ReceiverEngine _engine;
    private readonly AppSettings _settings;

    private readonly ComboBox _deviceCombo = new();
    private readonly Button _refreshButton;
    private readonly Button _startButton;
    private readonly Label _pairingValue = new();
    private readonly Label _sinkValue = new();
    private readonly Label _connectionValue = new();
    private readonly Label _streamingValue = new();
    private readonly Label _outputCaption = new();
    private readonly Label _outputValue = new();
    private readonly Label _captureValue = new();
    private readonly Label _errorLabel = new();
    private readonly Panel _warningPanel = new();
    private readonly Label _warningLabel = new();
    private readonly Button _soundButton;
    private readonly LevelMeter _levelMeter = new();
    private readonly Label _levelText = new();
    private readonly Label _statsLabel = new();
    private readonly TextBox _logBox = new();
    private readonly CheckBox _autoReconnectCheck = new();
    private readonly CheckBox _autoConnectCheck = new();
    private readonly CheckBox _startWithWindowsCheck = new();
    private readonly Button _logsButton;
    private readonly Button _hideButton;

    private readonly System.Windows.Forms.Timer _timer;
    private NotifyIcon _trayIcon;
    private ContextMenuStrip _trayMenu;
    private ToolStripMenuItem _trayToggleItem;

    private List<PhoneDevice> _devices = new();
    private string _scanMessage;
    private string _lastLogText = "";
    private bool _loadingDevices;
    private bool _populatingDevices;
    private bool _initializing = true;
    private bool _reallyExit;
    private bool _trayHintShown;
    private bool _autoConnectAttempted;
    private int _tickCount;

    public MainForm(AppLog log, ReceiverEngine engine, AppSettings settings)
    {
        _log = log;
        _engine = engine;
        _settings = settings;

        Text = "PhoneAudio — iPhone 音频接收";
        ClientSize = new Size(760, 660);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = PageBack;
        ForeColor = TextDark;
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Icon = SystemIcons.Application;

        _refreshButton = MakeButton("刷新", primary: false);
        _startButton = MakeButton("启用并接收", primary: true);
        _soundButton = MakeButton("声音设置", primary: false);
        _soundButton.Font = new Font("Microsoft YaHei UI", 8.5F);
        _logsButton = MakeButton("打开日志", primary: false);
        _hideButton = MakeButton("隐藏到托盘", primary: false);

        BuildUi();
        BuildTray();

        _timer = new System.Windows.Forms.Timer { Interval = 200 };
        _timer.Tick += (_, _) => UpdateUi();
        Shown += async (_, _) =>
        {
            UpdateUi();
            _timer.Start();
            await RefreshDevicesAsync(autoConnect: true);
        };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _timer.Stop();
            _timer.Dispose();
            try { _trayIcon.Visible = false; } catch { }
            _trayIcon.Dispose();
            _trayMenu.Dispose();
        };

        _initializing = false;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int enabled = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }
        }
        catch
        {
            // Older Windows builds do not have the dark-title-bar attribute; the app content is still dark.
        }

        try
        {
            // Dark Explorer scrollbars for the log box on Windows 11; harmless if unsupported.
            SetWindowTheme(_logBox.Handle, "DarkMode_Explorer", null);
            SetWindowTheme(_deviceCombo.Handle, "DarkMode_Explorer", null);
        }
        catch
        {
        }
    }

    // ------------------------------------------------------------------ UI construction

    private void BuildUi()
    {
        SuspendLayout();

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = HeaderBack,
            AccessibleName = "PhoneAudio 标题栏"
        };
        var title = new Label
        {
            Text = "PhoneAudio",
            AutoSize = false,
            Location = new Point(24, 5),
            Size = new Size(300, 42),
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            ForeColor = UiTheme.HeaderText,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var subtitle = new Label
        {
            Text = "只接收已绑定 iPhone 的 A2DP 媒体音频",
            AutoSize = false,
            Location = new Point(27, 49),
            Size = new Size(420, 20),
            Font = new Font("Microsoft YaHei UI", 9F),
            ForeColor = UiTheme.HeaderMuted,
            BackColor = Color.Transparent
        };
        var routeTag = new Label
        {
            Text = "iPhone → Windows",
            AutoSize = false,
            Dock = DockStyle.Right,
            Width = 220,
            Padding = new Padding(0, 0, 24, 0),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = UiTheme.HeaderMuted,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleRight
        };
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        header.Controls.Add(routeTag);

        var deviceCaption = new Label
        {
            Text = "iPhone",
            AutoSize = false,
            Location = new Point(24, 93),
            Size = new Size(64, 24),
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _deviceCombo.Name = "deviceCombo";
        _deviceCombo.AccessibleName = "已绑定 iPhone";
        _deviceCombo.Location = new Point(90, 89);
        _deviceCombo.Size = new Size(372, 30);
        _deviceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _deviceCombo.Font = new Font("Microsoft YaHei UI", 9.5F);
        _deviceCombo.IntegralHeight = false;
        _deviceCombo.DropDownHeight = 240;
        _deviceCombo.BackColor = UiTheme.ButtonBack;
        _deviceCombo.ForeColor = UiTheme.Text;
        _deviceCombo.FlatStyle = FlatStyle.Flat;
        _deviceCombo.DrawMode = DrawMode.OwnerDrawFixed;
        _deviceCombo.ItemHeight = 22;
        _deviceCombo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var back = selected ? UiTheme.Selection : UiTheme.CardAlt;
            using (var brush = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }
            var text = _deviceCombo.GetItemText(_deviceCombo.Items[e.Index]);
            TextRenderer.DrawText(e.Graphics, text, _deviceCombo.Font, e.Bounds, UiTheme.Text, back,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        _deviceCombo.SelectedIndexChanged += OnDeviceSelectionChanged;

        _refreshButton.Name = "refreshButton";
        _refreshButton.AccessibleName = "刷新已绑定 iPhone";
        _refreshButton.Location = new Point(474, 88);
        _refreshButton.Size = new Size(80, 30);
        _refreshButton.Click += async (_, _) =>
        {
            _log.Info("ui-refresh", "User requested device refresh");
            await RefreshDevicesAsync(autoConnect: false);
        };

        _startButton.Name = "startButton";
        _startButton.Location = new Point(566, 88);
        _startButton.Size = new Size(170, 30);
        _startButton.Click += (_, _) => OnStartButtonClick();

        var statusCard = new CardPanel
        {
            Location = new Point(24, 132),
            Size = new Size(712, 180)
        };
        var statusTitle = new Label
        {
            Text = "接收状态",
            AutoSize = false,
            Location = new Point(16, 10),
            Size = new Size(140, 20),
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            ForeColor = TextDark
        };
        var sinkTag = new Label
        {
            Text = "仅 A2DP Sink",
            AutoSize = false,
            Location = new Point(576, 11),
            Size = new Size(120, 18),
            Font = new Font("Microsoft YaHei UI", 8.5F),
            ForeColor = Accent,
            TextAlign = ContentAlignment.MiddleRight
        };
        statusCard.Controls.Add(statusTitle);
        statusCard.Controls.Add(sinkTag);

        string[] captions = { "绑定", "接收服务（StartAsync）", "连接（OpenAsync）", "媒体流（实际音频）", "实际输出端点", "采集端点" };
        Label[] values = { _pairingValue, _sinkValue, _connectionValue, _streamingValue, _outputValue, _captureValue };
        for (int i = 0; i < captions.Length; i++)
        {
            int y = 36 + i * 23;
            var caption = new Label
            {
                Name = "captionLabel" + i,
                Text = captions[i],
                AutoSize = true,
                Location = new Point(16, y),
                ForeColor = TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            var value = values[i];
            value.Name = i == 4 ? "outputValue" : "statusValue" + i;
            // No fixed AccessibleName here: a Label's UI Automation name then follows
            // its current Text, so assistive technology reads the live value instead
            // of the caption that happened to be set when the control was created.
            value.Text = "—";
            value.AutoSize = false;
            value.AutoEllipsis = true;
            value.Location = new Point(252, y);
            value.Size = new Size(444, 20);
            value.UseMnemonic = false;
            value.ForeColor = TextDark;
            value.TextAlign = ContentAlignment.MiddleLeft;
            if (i == 4)
            {
                _outputCaption.Name = "outputCaption";
                _outputCaption.Text = captions[i];
                _outputCaption.AutoSize = true;
                _outputCaption.Location = new Point(16, y);
                _outputCaption.ForeColor = TextMuted;
                _outputCaption.TextAlign = ContentAlignment.MiddleLeft;
                _outputCaption.UseMnemonic = false;
                statusCard.Controls.Add(_outputCaption);
            }
            else
            {
                statusCard.Controls.Add(caption);
            }
            statusCard.Controls.Add(value);
        }

        _errorLabel.Name = "errorLabel";
        _errorLabel.AutoSize = false;
        _errorLabel.AutoEllipsis = true;
        _errorLabel.Location = new Point(28, 320);
        _errorLabel.Size = new Size(704, 34);
        _errorLabel.ForeColor = DangerText;
        _errorLabel.Visible = false;

        _warningPanel.Name = "warningPanel";
        _warningPanel.Location = new Point(24, 360);
        _warningPanel.Size = new Size(712, 42);
        _warningPanel.BackColor = WarningBack;
        _warningPanel.Visible = false;
        _warningLabel.Name = "warningLabel";
        _warningLabel.AutoSize = false;
        _warningLabel.AutoEllipsis = true;
        _warningLabel.Location = new Point(12, 8);
        _warningLabel.Size = new Size(588, 26);
        _warningLabel.ForeColor = WarningFore;
        _warningLabel.TextAlign = ContentAlignment.MiddleLeft;
        _soundButton.Name = "soundSettingsButton";
        _soundButton.AccessibleName = "打开 Windows 声音设置";
        _soundButton.Location = new Point(620, 7);
        _soundButton.Size = new Size(82, 28);
        _soundButton.Click += (_, _) => OpenSoundSettings();
        _warningPanel.Controls.Add(_warningLabel);
        _warningPanel.Controls.Add(_soundButton);

        var signalCard = new CardPanel
        {
            Location = new Point(24, 412),
            Size = new Size(712, 76)
        };
        var signalCaption = new Label
        {
            Text = "手机音频信号",
            AutoSize = false,
            Location = new Point(16, 12),
            Size = new Size(132, 20),
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _levelMeter.Name = "levelMeter";
        _levelMeter.AccessibleName = "手机音频电平";
        _levelMeter.Location = new Point(152, 17);
        _levelMeter.Size = new Size(332, 12);
        _levelText.AutoSize = false;
        _levelText.Location = new Point(496, 10);
        _levelText.Size = new Size(200, 22);
        _levelText.ForeColor = TextMuted;
        _levelText.TextAlign = ContentAlignment.MiddleRight;
        _levelText.Text = "无信号";
        _statsLabel.AutoSize = false;
        _statsLabel.Location = new Point(16, 40);
        _statsLabel.Size = new Size(680, 22);
        _statsLabel.ForeColor = TextMuted;
        _statsLabel.AutoEllipsis = true;
        _statsLabel.Text = "缓冲 0 ms · 已接收 0.0 MB";
        signalCard.Controls.Add(signalCaption);
        signalCard.Controls.Add(_levelMeter);
        signalCard.Controls.Add(_levelText);
        signalCard.Controls.Add(_statsLabel);

        var logCaption = new Label
        {
            Text = "最近事件",
            AutoSize = false,
            Location = new Point(24, 500),
            Size = new Size(180, 20),
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            ForeColor = TextDark,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var logHint = new Label
        {
            Text = "日志仅保存在本机",
            AutoSize = false,
            Location = new Point(570, 501),
            Size = new Size(166, 18),
            Font = new Font("Microsoft YaHei UI", 8.5F),
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleRight
        };
        _logBox.Name = "recentLog";
        _logBox.AccessibleName = "最近事件日志";
        _logBox.Location = new Point(24, 522);
        _logBox.Size = new Size(712, 84);
        _logBox.Multiline = true;
        _logBox.ReadOnly = true;
        _logBox.WordWrap = true;
        _logBox.ScrollBars = ScrollBars.Vertical;
        _logBox.BorderStyle = BorderStyle.FixedSingle;
        _logBox.BackColor = UiTheme.LogBack;
        _logBox.ForeColor = UiTheme.LogText;
        _logBox.Font = new Font("Consolas", 8.25F);
        _logBox.TabStop = false;

        _autoReconnectCheck.Name = "autoReconnectCheck";
        _autoReconnectCheck.AccessibleName = "断线后自动重连";
        _autoReconnectCheck.Text = "断线后自动重连";
        _autoReconnectCheck.AutoSize = true;
        _autoReconnectCheck.ForeColor = TextDark;
        _autoReconnectCheck.Location = new Point(24, 615);
        _autoReconnectCheck.Checked = _settings.AutoReconnect;
        _autoReconnectCheck.CheckedChanged += (_, _) =>
        {
            if (_initializing) return;
            _settings.AutoReconnect = _autoReconnectCheck.Checked;
            SaveSettings();
            _engine.UpdateAutoReconnect(_settings.AutoReconnect);
            _log.Info("ui-auto-reconnect", "Auto reconnect preference changed", new { enabled = _settings.AutoReconnect });
        };

        _autoConnectCheck.Name = "autoConnectCheck";
        _autoConnectCheck.AccessibleName = "启动时自动连接";
        _autoConnectCheck.Text = "启动时自动连接";
        _autoConnectCheck.AutoSize = true;
        _autoConnectCheck.ForeColor = TextDark;
        _autoConnectCheck.Location = new Point(166, 615);
        _autoConnectCheck.Checked = _settings.AutoConnectOnLaunch;
        _autoConnectCheck.CheckedChanged += (_, _) =>
        {
            if (_initializing) return;
            _settings.AutoConnectOnLaunch = _autoConnectCheck.Checked;
            SaveSettings();
            _log.Info("ui-auto-connect", "Auto connect on launch preference changed", new { enabled = _settings.AutoConnectOnLaunch });
        };

        _startWithWindowsCheck.Name = "startWithWindowsCheck";
        _startWithWindowsCheck.AccessibleName = "开机自启";
        _startWithWindowsCheck.Text = "开机自启";
        _startWithWindowsCheck.AutoSize = true;
        _startWithWindowsCheck.ForeColor = TextDark;
        _startWithWindowsCheck.Location = new Point(302, 615);
        _startWithWindowsCheck.Checked = StartupRegistration.IsEnabled();
        _startWithWindowsCheck.CheckedChanged += (_, _) =>
        {
            if (_initializing) return;
            bool enabled = _startWithWindowsCheck.Checked;
            if (!StartupRegistration.TrySet(enabled, out var error))
            {
                _log.Error("ui-startup", "Could not update Windows startup entry", new { enabled, error });
                MessageBox.Show(this, "设置开机自启失败：\n" + error, "PhoneAudio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _initializing = true;
                _startWithWindowsCheck.Checked = StartupRegistration.IsEnabled();
                _initializing = false;
                return;
            }
            _log.Info("ui-startup", "Windows startup preference changed", new { enabled, exe = Application.ExecutablePath });
        };

        _logsButton.Name = "logsButton";
        _logsButton.AccessibleName = "打开日志目录";
        _logsButton.Location = new Point(468, 610);
        _logsButton.Size = new Size(110, 32);
        _logsButton.Click += (_, _) => OpenLogDirectory();

        _hideButton.Name = "hideButton";
        _hideButton.AccessibleName = "隐藏到托盘";
        _hideButton.Location = new Point(588, 610);
        _hideButton.Size = new Size(148, 32);
        _hideButton.Click += (_, _) => HideToTray();

        Controls.Add(header);
        Controls.Add(deviceCaption);
        Controls.Add(_deviceCombo);
        Controls.Add(_refreshButton);
        Controls.Add(_startButton);
        Controls.Add(statusCard);
        Controls.Add(_errorLabel);
        Controls.Add(_warningPanel);
        Controls.Add(signalCard);
        Controls.Add(logCaption);
        Controls.Add(logHint);
        Controls.Add(_logBox);
        Controls.Add(_autoReconnectCheck);
        Controls.Add(_autoConnectCheck);
        Controls.Add(_startWithWindowsCheck);
        Controls.Add(_logsButton);
        Controls.Add(_hideButton);

        ResumeLayout(false);
        PerformLayout();
    }

    private void BuildTray()
    {
        _trayMenu = new ContextMenuStrip
        {
            BackColor = UiTheme.CardBack,
            ForeColor = TextDark,
            Renderer = new ToolStripProfessionalRenderer(new DarkColorTable())
        };
        var showItem = new ToolStripMenuItem("显示主窗口") { ForeColor = TextDark };
        showItem.Click += (_, _) => ShowFromTray();
        _trayToggleItem = new ToolStripMenuItem("启用并接收") { ForeColor = TextDark };
        _trayToggleItem.Click += (_, _) => OnTrayToggle();
        var exitItem = new ToolStripMenuItem("退出") { ForeColor = TextDark };
        exitItem.Click += (_, _) => ExitApplication();
        _trayMenu.Items.Add(showItem);
        _trayMenu.Items.Add(_trayToggleItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PhoneAudio — 未启用",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();
    }

    private static Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabStop = true
        };
        b.FlatAppearance.BorderSize = 1;
        if (primary)
        {
            b.BackColor = Accent;
            b.ForeColor = UiTheme.OnAccent;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = AccentHover;
            b.FlatAppearance.MouseDownBackColor = AccentDown;
        }
        else
        {
            b.BackColor = UiTheme.ButtonBack;
            b.ForeColor = TextDark;
            b.FlatAppearance.BorderColor = UiTheme.ButtonBorder;
            b.FlatAppearance.MouseOverBackColor = UiTheme.ButtonHover;
            b.FlatAppearance.MouseDownBackColor = UiTheme.ButtonDown;
        }
        return b;
    }

    // ------------------------------------------------------------------ device discovery and actions

    private PhoneDevice GetSelectedDevice()
    {
        return (_deviceCombo.SelectedItem as DeviceItem)?.Device;
    }

    private void OnDeviceSelectionChanged(object sender, EventArgs e)
    {
        if (_initializing || _loadingDevices || _populatingDevices) return;
        var selected = GetSelectedDevice();
        if (selected == null) return;
        if (!string.Equals(_settings.SelectedDeviceId, selected.A2dpDeviceId, StringComparison.Ordinal))
        {
            _settings.SelectedDeviceId = selected.A2dpDeviceId;
            SaveSettings();
            _log.Info("ui-device-selected", "User selected an iPhone", new { name = selected.Name, address = selected.Address });
        }
        UpdateUi();
    }

    private async Task RefreshDevicesAsync(bool autoConnect)
    {
        if (_loadingDevices) return;
        var savedIdBeforeScan = _settings.SelectedDeviceId;
        var savedDeviceBeforeScan = _devices.FirstOrDefault(d => d.A2dpDeviceId == savedIdBeforeScan);

        _loadingDevices = true;
        _refreshButton.Enabled = false;
        _deviceCombo.Enabled = false;
        var oldScanMessage = _scanMessage;
        _scanMessage = "正在扫描已绑定的 iPhone…";
        UpdateUi();
        try
        {
            var found = await DeviceCatalog.FindBondedIphonesAsync(_log);
            _devices = found;
            PopulateDevices();
            _scanMessage = _devices.Count == 0
                ? "未找到已绑定的 iPhone。请先在 Windows“设置 → 蓝牙和设备”中配对 iPhone；此应用只接受已绑定设备。"
                : null;

            if (autoConnect && !_autoConnectAttempted)
            {
                _autoConnectAttempted = true;
                if (_settings.AutoConnectOnLaunch && _devices.Count > 0)
                {
                    var target = savedDeviceBeforeScan != null ? _devices.FirstOrDefault(d => d.A2dpDeviceId == savedDeviceBeforeScan.A2dpDeviceId) : null;
                    if (target != null)
                    {
                        _log.Info("ui-auto-connect", "Auto connecting on launch to the previously selected iPhone", new { name = target.Name, address = target.Address });
                        StartSelectedDevice();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _scanMessage = "扫描已绑定 iPhone 失败：" + ex.Message;
            _log.Error("device-scan-failed", "Device scan failed in UI", new { error = ex.Message, errorType = ex.GetType().Name });
        }
        finally
        {
            _loadingDevices = false;
            _refreshButton.Enabled = true;
            _deviceCombo.Enabled = true;
            UpdateUi();
        }
    }

    private void PopulateDevices()
    {
        _populatingDevices = true;
        try
        {
            var previous = GetSelectedDevice()?.A2dpDeviceId ?? _settings.SelectedDeviceId;
            _deviceCombo.BeginUpdate();
            _deviceCombo.Items.Clear();
            foreach (var d in _devices)
            {
                _deviceCombo.Items.Add(new DeviceItem(d));
            }
            int index = -1;
            if (!string.IsNullOrEmpty(previous))
            {
                for (int i = 0; i < _deviceCombo.Items.Count; i++)
                {
                    if (string.Equals(((DeviceItem)_deviceCombo.Items[i]).Device.A2dpDeviceId, previous, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }
            }
            if (index < 0 && _deviceCombo.Items.Count > 0) index = 0;
            if (index >= 0) _deviceCombo.SelectedIndex = index;
            _deviceCombo.EndUpdate();

            if (index >= 0)
            {
                var selected = GetSelectedDevice();
                if (selected != null && !string.Equals(_settings.SelectedDeviceId, selected.A2dpDeviceId, StringComparison.Ordinal))
                {
                    _settings.SelectedDeviceId = selected.A2dpDeviceId;
                    SaveSettings();
                }
            }
        }
        finally
        {
            _populatingDevices = false;
        }
    }

    private void OnStartButtonClick()
    {
        var snap = _engine.Snapshot();
        if (snap.StopRequested) return;
        if (snap.Enabled)
        {
            _log.Info("ui-disable", "User requested receiver stop");
            _engine.Disable();
            UpdateUi();
            return;
        }
        var selected = GetSelectedDevice();
        if (selected == null)
        {
            _scanMessage = "请先刷新并选择一个已绑定的 iPhone。";
            UpdateUi();
            return;
        }
        StartSelectedDevice();
    }

    private void StartSelectedDevice()
    {
        var selected = GetSelectedDevice();
        if (selected == null)
        {
            _scanMessage = "请先刷新并选择一个已绑定的 iPhone。";
            UpdateUi();
            return;
        }
        if (_engine.Snapshot().Enabled) return;

        _settings.SelectedDeviceId = selected.A2dpDeviceId;
        SaveSettings();
        _scanMessage = null;
        _log.Info("ui-enable", "User requested receiver start", new { name = selected.Name, address = selected.Address, a2dpDeviceId = selected.A2dpDeviceId });
        _engine.Enable(selected);
        UpdateUi();
    }

    private void OnTrayToggle()
    {
        var snap = _engine.Snapshot();
        if (snap.StopRequested) return;
        if (snap.Enabled)
        {
            _log.Info("ui-disable", "User requested receiver stop from tray");
            _engine.Disable();
            UpdateUi();
            return;
        }
        if (GetSelectedDevice() != null)
        {
            StartSelectedDevice();
        }
        else
        {
            ShowFromTray();
        }
    }

    private void SaveSettings()
    {
        _settings.Save(AppPaths.SettingsFile);
    }

    // ------------------------------------------------------------------ periodic UI refresh

    private void UpdateUi()
    {
        if (IsDisposed) return;

        var snap = _engine.Snapshot();
        bool enabled = snap.Enabled;
        var selected = GetSelectedDevice();

        if (!_loadingDevices)
        {
            _refreshButton.Enabled = !enabled;
            _deviceCombo.Enabled = !enabled;
        }

        // Start/stop button: one clear primary action.
        if (snap.StopRequested)
        {
            SetButtonColors(_startButton, UiTheme.DisabledBack, UiTheme.DisabledBack, UiTheme.DisabledBack);
            _startButton.ForeColor = TextDark;
            _startButton.Text = "正在停止…";
            _startButton.Enabled = false;
        }
        else if (enabled)
        {
            SetButtonColors(_startButton, Danger, DangerHover, UiTheme.DangerDown);
            _startButton.ForeColor = Color.White;
            _startButton.Text = "停止接收";
            _startButton.Enabled = true;
        }
        else
        {
            SetButtonColors(_startButton, Accent, AccentHover, AccentDown);
            _startButton.ForeColor = UiTheme.OnAccent;
            _startButton.Text = "启用并接收";
            _startButton.Enabled = !_loadingDevices && selected != null;
        }

        // Layer 1: bonding.
        string pairing = selected != null
            ? $"{selected.Name}（已绑定 · {FormatMac(selected.Address)}）"
            : string.IsNullOrEmpty(snap.DeviceName)
                ? "未发现已绑定的 iPhone"
                : $"{snap.DeviceName}（已绑定）";
        SetText(_pairingValue, pairing);
        _pairingValue.ForeColor = selected != null || !string.IsNullOrEmpty(snap.DeviceName) ? TextDark : TextMuted;

        // Layer 2: StartAsync (sink enabled).
        SetText(_sinkValue, snap.SinkEnabled ? "已启用（StartAsync 成功）" : enabled ? "正在启用或等待重试…" : "未启用");
        _sinkValue.ForeColor = snap.SinkEnabled ? Accent : enabled ? TextMuted : TextDark;

        // Layer 3: OpenAsync / Opened.
        string connection = snap.Opened
            ? "已打开（Opened）"
            : snap.OpenAttempting
                ? "正在打开（OpenAsync…）"
                : enabled ? "未打开（等待连接）" : "未打开";
        SetText(_connectionValue, connection);
        _connectionValue.ForeColor = snap.Opened ? Accent : enabled ? TextMuted : TextDark;

        // Layer 4: actual audio.
        string streaming = snap.Streaming
            ? "正在接收手机音频"
            : snap.CaptureActive
                ? "等待手机播放音频"
                : snap.CaptureAttempting
                    ? "正在启动音频采集（请播放手机音频）"
                    : snap.Opened ? "正在定位音频采集端点…" : "无音频流";
        SetText(_streamingValue, streaming);
        _streamingValue.ForeColor = snap.Streaming ? Accent : enabled ? TextMuted : TextDark;

        // Output endpoint and warnings. While enabled but before the bridge starts,
        // this is the Windows default that will be used, not an endpoint that already receives audio.
        string outputText;
        string warning = null;
        bool hasBridge = snap.OutputIsBridge;
        if (snap.Output != null)
        {
            outputText = enabled && !hasBridge
                ? $"尚未桥接；系统默认：{snap.Output.DisplayName} · {snap.Output.FormFactorLabel}"
                : $"{snap.Output.DisplayName} · {snap.Output.FormFactorLabel}";
            warning = snap.Output.WarningText;
        }
        else
        {
            outputText = enabled ? "无可用输出（等待系统默认媒体输出设备）" : "无默认媒体输出设备";
            warning = enabled
                ? "没有可用的默认媒体输出设备。请连接耳机，并在 Windows 声音设置中把耳机设为默认输出。"
                : "当前没有默认媒体输出设备。";
        }
        _outputCaption.Text = hasBridge ? "实际输出端点（桥接）" : "实际输出端点";
        _outputValue.Name = hasBridge ? "outputValue" : "outputValue";
        SetText(_outputValue, outputText);
        _outputValue.ForeColor = hasBridge ? TextDark : enabled ? TextMuted : TextDark;

        _captureValue.Text = !string.IsNullOrEmpty(snap.CaptureName)
            ? snap.CaptureName
            : snap.CaptureAttempting ? "正在打开隐藏采集端点…" : enabled && snap.Opened ? "查找中…" : "—";
        _captureValue.ForeColor = TextDark;

        string error = !string.IsNullOrEmpty(snap.LastError) ? snap.LastError : _scanMessage;
        if (!string.IsNullOrEmpty(error))
        {
            SetText(_errorLabel, error);
            _errorLabel.Visible = true;
        }
        else
        {
            SetText(_errorLabel, "");
            _errorLabel.Visible = false;
        }

        if (!string.IsNullOrEmpty(warning))
        {
            SetText(_warningLabel, warning);
            _warningPanel.Visible = true;
        }
        else
        {
            _warningPanel.Visible = false;
        }

        // Level meter, stats, and recent events.
        float level = Math.Clamp(snap.Level, 0f, 1f);
        _levelMeter.Value = (float)Math.Sqrt(level);
        SetText(_levelText, level > 0.00001f ? $"{20.0 * Math.Log10(level):0.0} dBFS" : "无信号");
        SetText(_statsLabel, $"缓冲 {snap.BufferMs:0} ms · 已接收 {snap.Bytes / 1_000_000.0:0.0} MB" +
                            (string.IsNullOrEmpty(snap.CaptureName) ? "" : $" · {snap.CaptureName}"));

        _tickCount++;
        if ((_tickCount & 3) == 0) UpdateRecentLog();

        // Tray state.
        string trayText = snap.Enabled
            ? snap.Streaming ? "PhoneAudio — 正在接收手机音频" : "PhoneAudio — 已启用，等待播放"
            : "PhoneAudio — 未启用";
        try { _trayIcon.Text = trayText; } catch { }
        _trayToggleItem.Text = snap.Enabled ? "停止接收" : "启用并接收";
        _trayToggleItem.Enabled = snap.Enabled || (selected != null && !snap.StopRequested);
    }

    private void UpdateRecentLog()
    {
        var entries = _log.Recent(9);
        var sb = new StringBuilder();
        foreach (var entry in entries)
        {
            sb.Append(entry.Time.ToString("HH:mm:ss")).Append(' ').Append(entry.Message);
            if (entry.Level == "warn" || entry.Level == "error")
            {
                sb.Insert(sb.Length - entry.Message.Length, $"[{entry.Level}] ");
            }
            sb.AppendLine();
        }
        var text = sb.ToString();
        if (!string.Equals(text, _lastLogText, StringComparison.Ordinal))
        {
            _lastLogText = text;
            _logBox.Text = text;
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }
    }

    private static void SetText(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal)) label.Text = text;
    }

    private static void SetButtonColors(Button button, Color back, Color hover, Color down)
    {
        button.BackColor = back;
        button.FlatAppearance.BorderColor = back;
        button.FlatAppearance.MouseOverBackColor = hover;
        button.FlatAppearance.MouseDownBackColor = down;
    }

    private static string FormatMac(string address)
    {
        if (string.IsNullOrEmpty(address) || address.Length != 12) return address ?? "";
        var sb = new StringBuilder(17);
        for (int i = 0; i < 12; i += 2)
        {
            if (i > 0) sb.Append(':');
            sb.Append(address, i, 2);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ window, tray, external actions

    private void HideToTray()
    {
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            try { _trayIcon.ShowBalloonTip(2500, "PhoneAudio 仍在后台运行", "接收会继续进行。双击托盘图标可重新打开窗口，右键可选择退出。", ToolTipIcon.Info); } catch { }
        }
        ShowInTaskbar = false;
        Hide();
        _log.Info("ui-hide-to-tray", "Main window hidden to tray");
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        _log.Info("ui-show-window", "Main window restored from tray");
    }

    private void ExitApplication()
    {
        _reallyExit = true;
        try { _trayIcon.Visible = false; } catch { }
        Close();
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_reallyExit)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        _log.Info("ui-exit", "Application is exiting", new { reason = e.CloseReason.ToString() });
        _engine.Dispose();
    }

    private void OpenLogDirectory()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogDir}\"") { UseShellExecute = true });
            _log.Info("ui-open-logs", "Opened log directory", new { directory = AppPaths.LogDir });
        }
        catch (Exception ex)
        {
            _log.Error("ui-open-logs-failed", "Could not open log directory", new { error = ex.Message });
            MessageBox.Show(this, "无法打开日志目录：\n" + AppPaths.LogDir + "\n\n" + ex.Message, "PhoneAudio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenSoundSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
            _log.Info("ui-open-sound-settings", "Opened Windows sound settings");
        }
        catch (Exception ex)
        {
            _log.Error("ui-open-sound-settings-failed", "Could not open Windows sound settings", new { error = ex.Message });
            MessageBox.Show(this, "无法打开 Windows 声音设置：\n" + ex.Message, "PhoneAudio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private sealed class DeviceItem
    {
        public PhoneDevice Device { get; }
        public DeviceItem(PhoneDevice device) { Device = device; }
        public override string ToString()
        {
            return Device.BluetoothConnected ? $"{Device.DisplayName} · 蓝牙已连接" : Device.DisplayName;
        }
    }
}

internal sealed class CardPanel : Panel
{
    public CardPanel()
    {
        BackColor = UiTheme.CardBack;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(UiTheme.Border, 1);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}

internal sealed class LevelMeter : Control
{
    private float _value;
    private static readonly Color Accent = UiTheme.Accent;
    private static readonly Color Track = UiTheme.Track;

    public float Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0f, 1f);
            if (Math.Abs(value - _value) > 0.005f)
            {
                _value = value;
                Invalidate();
            }
        }
    }

    public LevelMeter()
    {
        DoubleBuffered = true;
        BackColor = UiTheme.CardBack;
        Height = 12;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var track = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = RoundedRect(track, Height / 2))
        using (var brush = new SolidBrush(Track))
        {
            g.FillPath(brush, path);
        }
        int fillWidth = (int)Math.Round(track.Width * _value);
        if (fillWidth > 0)
        {
            var fill = new Rectangle(0, 0, Math.Min(track.Width, Math.Max(fillWidth, Height - 1)), Height - 1);
            using var path = RoundedRect(fill, Height / 2);
            using var brush = new SolidBrush(Accent);
            g.FillPath(brush, path);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
