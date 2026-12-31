using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using CodeBridge.Core;

namespace CodeBridge.App;

internal sealed class MainForm : Form
{
    private const int DesignWidth = 680;
    private const int DesignHeight = 792;
    private const int TitleBarHeight = 40;
    private const int HeaderAreaHeight = 168;
    private const int HeroCardLeft = 24;
    private const int HeroCardTop = 48;
    private const int HeroCardWidth = 632;
    private const int HeroCardHeight = 116;
    private const int HotkeyId = 0x4342;
    private const int HistoryDisplayCount = 3;

    private readonly bool _startMinimized;
    private readonly AppConfig _config;
    private readonly List<CodeEntry> _entries = new();
    private List<NetworkAddress> _addresses = new();
    private readonly List<AddressChoice> _addressChoices = new();
    private int _choiceIndex;
    private BridgeServer? _server;
    private bool _serverRunning;
    private string? _listenError;
    private NtfyRelayClient? _relayClient;
    private PhoneLinkWatcher? _phoneLinkWatcher;
    private PhoneLinkState _phoneLinkState = PhoneLinkState.Unavailable;
    private RelayConnectionState _relayState = RelayConnectionState.Connecting;
    private string? _relayDetail;
    private string? _lastAcceptedCode;
    private DateTime _lastAcceptedAt;
    private bool _started;
    private bool _exiting;
    private bool _hidden;
    private bool _closeHintShown;
    private bool _closeHover;
    private bool _minHover;
    private bool _closePressed;
    private bool _minPressed;
    private bool _hotkeyRegistered;
    private bool _initializing = true;
    private bool _syncingStartup;
    private bool _dpiScaled;
    private string? _lastCode;
    private DateTime _lastCodeAt;

    private readonly Icon? _appIcon;
    private readonly Image? _logo;
    private readonly byte[]? _shortcutBytes;
    private readonly byte[]? _qrScriptBytes;
    private readonly string? _importPageHtml;
    private readonly Font _titleFont;
    private readonly Font _subtitleFont;
    private readonly Font _pillFont;
    private readonly Font _titleBarFont;
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _copyLatestItem;
    private readonly ToolStripMenuItem _copyUrlItem;
    private readonly ToolStripMenuItem _copyTokenItem;
    private readonly ToolStripMenuItem _relayMenu;
    private readonly List<(ToolStripMenuItem Item, string BaseUrl)> _relayPresetItems = new();
    private readonly ToolStripMenuItem _relayTopicItem;
    private readonly ToolStripMenuItem _startupTrayItem;
    private readonly ToolTip _toolTip;
    private readonly EventWaitHandle _showEvent;
    private readonly Thread _showThread;
    private readonly CancellationTokenSource _lifetime = new();

    private CardPanel _cardSetup = null!;
    private CardPanel _cardTutorial = null!;
    private CardPanel _cardHistory = null!;
    private ValueField _urlField = null!;
    private ValueField _tokenField = null!;
    private RoundedButton _copyUrlButton = null!;
    private RoundedButton _switchAddressButton = null!;
    private RoundedButton _copyTokenButton = null!;
    private RoundedButton _regenerateButton = null!;
    private RoundedButton _tutorialButton = null!;
    private RoundedButton _phoneLinkButton = null!;
    private EmptyState _emptyState = null!;
    private ToggleCheck _startupCheck = null!;
    private readonly List<HistoryRow> _rows = new();

    public MainForm(bool startMinimized)
    {
        _startMinimized = startMinimized;
        _config = ConfigStore.LoadOrCreate();
        _appIcon = LoadIcon();
        _logo = LoadLogo();
        _shortcutBytes = LoadEmbeddedBytes("CodeBridge.shortcut");
        _qrScriptBytes = LoadEmbeddedBytes("CodeBridge.qrcode.js");
        _importPageHtml = ReadEmbeddedText("CodeBridge.import.html");

        _titleFont = Ui.Font(20.5f, FontStyle.Bold);
        _subtitleFont = Ui.Font(9.1f);
        _pillFont = Ui.Font(8.5f, FontStyle.Bold);
        _titleBarFont = Ui.Font(9.5f, FontStyle.Bold);

        // Layout is scaled explicitly once the real DPI is known. The window is
        // frameless so the title bar can use Windows 11 rounded corners and a
        // modern custom caption area while still using DWM for the outer frame.
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(DesignWidth, DesignHeight);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        Text = "验证码桥";
        Icon = _appIcon;
        BackColor = Ui.Page;
        DoubleBuffered = true;
        KeyPreview = true;
        if (_startMinimized)
        {
            // Avoid a visible flash while Windows starts us at sign-in.
            Opacity = 0;
        }

        _toolTip = new ToolTip
        {
            AutoPopDelay = 8000,
            InitialDelay = 350,
            ReshowDelay = 150,
            ShowAlways = true,
        };

        BuildUi();

        _trayMenu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Font = Ui.Font(9.2f),
        };

        _openItem = new ToolStripMenuItem("打开主界面");
        _openItem.Click += (_, _) => ShowFromTray();
        _trayMenu.Items.Add(_openItem);

        _copyLatestItem = new ToolStripMenuItem("复制最近验证码");
        _copyLatestItem.Click += (_, _) => CopyLatestCode();
        _trayMenu.Items.Add(_copyLatestItem);

        _trayMenu.Items.Add(new ToolStripSeparator());

        _copyUrlItem = new ToolStripMenuItem("复制当前地址");
        _copyUrlItem.Click += (_, _) => CopyAddress(showBalloon: true);
        _trayMenu.Items.Add(_copyUrlItem);

        _copyTokenItem = new ToolStripMenuItem("复制配对令牌");
        _copyTokenItem.Click += (_, _) => CopyToken(showBalloon: true);
        _trayMenu.Items.Add(_copyTokenItem);

        var regenerateItem = new ToolStripMenuItem("重新生成配对令牌…");
        regenerateItem.Click += (_, _) => RegenerateToken();
        _trayMenu.Items.Add(regenerateItem);

        _relayMenu = new ToolStripMenuItem("云端中继线路");
        foreach (var (name, baseUrl) in new[]
                 {
                     ("ntfy.sh（官方）", "https://ntfy.sh"),
                     ("ntf-ai.app", "https://ntf-ai.app"),
                     ("ntfy.envs.net", "https://ntfy.envs.net"),
                     ("ntfy.mzte.de", "https://ntfy.mzte.de"),
                     ("ntfy.tedomum.fr", "https://ntfy.tedomum.fr"),
                 })
        {
            var baseUrlCopy = baseUrl;
            var item = new ToolStripMenuItem(name);
            item.Click += (_, _) => SwitchRelayServer(baseUrlCopy);
            _relayPresetItems.Add((item, baseUrlCopy));
            _relayMenu.DropDownItems.Add(item);
        }

        _relayMenu.DropDownItems.Add(new ToolStripSeparator());
        _relayTopicItem = new ToolStripMenuItem("换一个中继主题…");
        _relayTopicItem.Click += (_, _) => RotateRelayTopic();
        _relayMenu.DropDownItems.Add(_relayTopicItem);
        _trayMenu.Items.Add(_relayMenu);

        _trayMenu.Items.Add(new ToolStripSeparator());

        _startupTrayItem = new ToolStripMenuItem("开机自动启动")
        {
            CheckOnClick = false,
        };
        _startupTrayItem.Click += (_, _) => ToggleStartupFromTray();
        _trayMenu.Items.Add(_startupTrayItem);

        var tutorialItem = new ToolStripMenuItem("打开图文教程");
        tutorialItem.Click += (_, _) => OpenGuide();
        _trayMenu.Items.Add(tutorialItem);

        var folderItem = new ToolStripMenuItem("打开数据文件夹");
        folderItem.Click += (_, _) => OpenDataFolder();
        _trayMenu.Items.Add(folderItem);

        _trayMenu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem("退出验证码桥");
        exitItem.Click += (_, _) => ExitApplication();
        _trayMenu.Items.Add(exitItem);

        _trayMenu.Opening += (_, _) => UpdateTrayMenuState();

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Application,
            Text = "验证码桥",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();

        // Lets a second launch bring this window back instead of starting twice.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppPaths.ShowEventName);
        _showThread = new Thread(ShowEventLoop)
        {
            IsBackground = true,
            Name = "CodeBridge-ShowWindow",
        };
        _showThread.Start();

        _startupCheck.Checked = StartupManager.IsEnabled();
        _initializing = false;

        RefreshAddresses(cycle: false);
        UpdateHistory();
        UpdateTrayIconText();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WsPopup = unchecked((int)0x80000000);
            const int WsMaximizeBox = 0x00010000;
            const int WsMinimizeBox = 0x00020000;
            var cp = base.CreateParams;
            cp.Style |= WsPopup;
            cp.Style &= ~WsMaximizeBox;
            cp.Style &= ~WsMinimizeBox;
            return cp;
        }
    }

    // ------------------------------------------------------------------ UI build

    private void BuildUi()
    {
        SuspendLayout();

        // --- Card 1: recommended relay values to copy into the iPhone automation
        _cardSetup = new CardPanel
        {
            Location = new Point(24, 176),
            Size = new Size(632, 200),
        };

        _cardSetup.Controls.Add(MakeCardTitle("远程中继 · 推荐（任意网络）", 24, 14));

        _regenerateButton = MakeSecondaryButton("重新生成令牌", ButtonGlyph.Refresh, new Point(370, 9), new Size(134, 32));
        _regenerateButton.Click += (_, _) => RegenerateToken();
        _cardSetup.Controls.Add(_regenerateButton);

        _switchAddressButton = MakeSecondaryButton("换地址", ButtonGlyph.Swap, new Point(512, 9), new Size(96, 32));
        _switchAddressButton.Click += (_, _) => SwitchAddress();
        _cardSetup.Controls.Add(_switchAddressButton);

        _cardSetup.Controls.Add(MakeFieldLabel("地址", 24, 56));
        _urlField = new ValueField
        {
            Location = new Point(24, 76),
            Size = new Size(480, 38),
        };
        _cardSetup.Controls.Add(_urlField);

        _copyUrlButton = MakeCopyButton("复制", new Point(512, 76));
        _copyUrlButton.Click += (_, _) => CopyAddressFromUi();
        _cardSetup.Controls.Add(_copyUrlButton);

        _cardSetup.Controls.Add(MakeFieldLabel("令牌", 24, 128));
        _tokenField = new ValueField
        {
            Location = new Point(24, 146),
            Size = new Size(480, 38),
        };
        _cardSetup.Controls.Add(_tokenField);

        _copyTokenButton = MakeCopyButton("复制", new Point(512, 146));
        _copyTokenButton.Click += (_, _) => CopyTokenFromUi();
        _cardSetup.Controls.Add(_copyTokenButton);

        // --- Card 2: fallback when the phone is next to the PC ---------------
        _cardTutorial = new CardPanel
        {
            Location = new Point(24, 388),
            Size = new Size(632, 170),
        };

        _cardTutorial.Controls.Add(MakeCardTitle("手机连接 · 备用（手机在电脑旁）", 24, 14));

        _phoneLinkButton = new RoundedButton
        {
            Text = "打开手机连接",
            Glyph = ButtonGlyph.Phone,
            Font = Ui.Font(8.8f, FontStyle.Bold),
            Location = new Point(354, 9),
            Size = new Size(134, 32),
            SurfaceColor = Ui.White,
            FillColor = Ui.AccentSoft,
            HoverColor = Ui.AccentSoftHover,
            PressedColor = Ui.AccentSoftPressed,
            TextColor = Ui.AccentDark,
            CornerRadius = 9f,
        };
        _phoneLinkButton.Click += (_, _) => OpenPhoneLink();
        _cardTutorial.Controls.Add(_phoneLinkButton);

        _tutorialButton = MakeSecondaryButton("查看教程", ButtonGlyph.Book, new Point(496, 9), new Size(112, 32));
        _tutorialButton.Click += (_, _) => OpenGuide();
        _cardTutorial.Controls.Add(_tutorialButton);

        _cardTutorial.Controls.Add(new StepItem
        {
            Number = 1,
            MainText = "打开电脑“手机连接”，保持和 iPhone 已连接",
            DetailText = "蓝牙连接即可，手机尽量放在电脑附近",
            Location = new Point(24, 52),
            Size = new Size(584, 36),
        });
        _cardTutorial.Controls.Add(new StepItem
        {
            Number = 2,
            MainText = "收到新短信后，验证码桥会自动读取",
            DetailText = "会自己切到“手机连接”的短信页，不用点手机",
            Location = new Point(24, 88),
            Size = new Size(584, 36),
        });
        _cardTutorial.Controls.Add(new StepItem
        {
            Number = 3,
            MainText = "验证码自动复制，直接按 Ctrl+V 粘贴",
            DetailText = "无需在手机上点开短信，也无需再建快捷指令",
            Location = new Point(24, 124),
            Size = new Size(584, 36),
        });

        // --- Card 3: recent codes ----------------------------------------------
        _cardHistory = new CardPanel
        {
            Location = new Point(24, 570),
            Size = new Size(632, 176),
        };

        _cardHistory.Controls.Add(MakeCardTitle("最近验证码", 24, 14));

        _cardHistory.Controls.Add(new Label
        {
            Text = "仅存于内存 · 自动复制",
            Font = Ui.Font(8.4f),
            ForeColor = Ui.Muted,
            BackColor = Ui.White,
            Location = new Point(340, 14),
            Size = new Size(268, 22),
            TextAlign = ContentAlignment.MiddleRight,
            UseMnemonic = false,
        });

        _emptyState = new EmptyState
        {
            Location = new Point(24, 46),
            Size = new Size(584, 120),
        };
        _cardHistory.Controls.Add(_emptyState);

        // --- Footer ------------------------------------------------------------
        _startupCheck = new ToggleCheck
        {
            Label = "登录 Windows 时自动启动",
            Location = new Point(28, 756),
            Size = new Size(260, 26),
            SurfaceColor = Ui.Page,
            TextColor = Ui.Muted,
            AccentColor = Ui.Accent,
        };
        _startupCheck.CheckedChanged += OnStartupCheckedChanged;

        var privacyLabel = new Label
        {
            Text = "本机不留短信正文 · 令牌校验",
            Font = Ui.Font(8.4f),
            ForeColor = Ui.Faint,
            BackColor = Ui.Page,
            Location = new Point(346, 756),
            Size = new Size(310, 26),
            TextAlign = ContentAlignment.MiddleRight,
            UseMnemonic = false,
        };

        Controls.Add(_cardSetup);
        Controls.Add(_cardTutorial);
        Controls.Add(_cardHistory);
        Controls.Add(_startupCheck);
        Controls.Add(privacyLabel);

        _toolTip.SetToolTip(_copyUrlButton, "复制地址，粘贴到 iPhone 自动化的 URL 字段");
        _toolTip.SetToolTip(_tokenField, "配对令牌：填到自动化 JSON 请求体的 token 字段");
        _toolTip.SetToolTip(_copyTokenButton, "复制令牌");
        _toolTip.SetToolTip(_switchAddressButton, "切换地址：云端中继（任意网络） / 局域网直连（同一 Wi-Fi 更快）");
        _toolTip.SetToolTip(_regenerateButton, "生成新令牌。之后需要同步更新 iPhone 自动化");
        _toolTip.SetToolTip(_tutorialButton, "查看图文教程：推荐的中继模式和备用手机连接方案");
        _toolTip.SetToolTip(_phoneLinkButton, "打开 Windows“手机连接”，保持电脑与 iPhone 的连接");
        _toolTip.SetToolTip(_startupCheck, "登录 Windows 后在后台自动运行验证码桥");

        ResumeLayout(true);
    }

    private static Label MakeCardTitle(string text, int x, int y) => new()
    {
        Text = text,
        Font = Ui.Font(11.5f, FontStyle.Bold),
        ForeColor = Ui.Text,
        BackColor = Ui.White,
        Location = new Point(x, y),
        AutoSize = true,
        UseMnemonic = false,
    };

    private static Label MakeFieldLabel(string text, int x, int y) => new()
    {
        Text = text,
        Font = Ui.Font(8.8f),
        ForeColor = Ui.Muted,
        BackColor = Ui.White,
        Location = new Point(x, y),
        AutoSize = true,
        UseMnemonic = false,
    };

    private static RoundedButton MakeCopyButton(string text, Point location) => new()
    {
        Text = text,
        Glyph = ButtonGlyph.Copy,
        Font = Ui.Font(9.0f, FontStyle.Bold),
        Location = location,
        Size = new Size(96, 38),
        SurfaceColor = Ui.White,
        FillColor = Ui.Accent,
        HoverColor = Ui.AccentDark,
        PressedColor = Ui.AccentPressed,
        TextColor = Ui.White,
        CornerRadius = 10f,
    };

    private static RoundedButton MakeSecondaryButton(string text, ButtonGlyph glyph, Point location, Size size) => new()
    {
        Text = text,
        Glyph = glyph,
        Font = Ui.Font(8.8f, FontStyle.Bold),
        Location = location,
        Size = size,
        SurfaceColor = Ui.White,
        FillColor = Color.White,
        HoverColor = Ui.Hex("#F6F9FF"),
        PressedColor = Ui.Hex("#EAF1FF"),
        TextColor = Ui.Hex("#25324A"),
        BorderColor = Ui.Hex("#DDE5F0"),
        BorderWidth = 1f,
        CornerRadius = 9f,
    };

    // ------------------------------------------------------------- runtime start

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // The form is resized once the real DPI is known in OnHandleCreated, so
        // WinForms' own StartPosition=CenterScreen would still use the 96-DPI
        // dimensions. Center explicitly here, before the window is shown.
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        var top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        Location = new Point(left, top);
        ActiveControl = null;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = null;

        if (_startMinimized)
        {
            HideToTray(initial: true);
            Opacity = 1;
        }

        if (_started)
        {
            return;
        }

        _started = true;
        StartRuntime();
    }

    private void StartRuntime()
    {
        StartRelay();
        StartServer();
        StartPhoneLink();
        RefreshAddresses(cycle: false);
        RegisterHotkey();
        UpdateTrayMenuState();
        UpdateTrayIconText();
        UpdateEmptyHint();
    }

    private void StartRelay()
    {
        StopRelay();

        var client = new NtfyRelayClient(_config.RelayBaseUrl, _config.RelayTopic);
        client.StatusChanged += status => OnRelayStatus(client, status);
        client.MessageReceived += message => OnRelayMessage(client, message);
        _relayClient = client;
        _relayState = RelayConnectionState.Connecting;
        _relayDetail = null;
        Log.Info("正在连接云端中继");
        client.Start();
        UpdateNetworkStatusUi();
    }

    private void StopRelay()
    {
        var client = _relayClient;
        _relayClient = null;
        client?.Dispose();
    }

    private void StartPhoneLink()
    {
        StopPhoneLink();

        var watcher = new PhoneLinkWatcher();
        watcher.StateChanged += OnPhoneLinkState;
        watcher.MessageReceived += OnPhoneLinkMessage;
        _phoneLinkWatcher = watcher;
        watcher.Start();
    }

    private void StopPhoneLink()
    {
        var watcher = _phoneLinkWatcher;
        _phoneLinkWatcher = null;
        if (watcher is null)
        {
            return;
        }

        watcher.StateChanged -= OnPhoneLinkState;
        watcher.MessageReceived -= OnPhoneLinkMessage;
        watcher.Dispose();
    }

    private void OnPhoneLinkState(PhoneLinkWatcher source, PhoneLinkState state)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(source, _phoneLinkWatcher) || _phoneLinkState == state)
                {
                    return;
                }

                _phoneLinkState = state;
                Log.Info(state == PhoneLinkState.Attached
                    ? "电脑“手机连接”已接入，开始读取短信会话"
                    : "电脑“手机连接”已断开，停止读取短信会话");
                UpdateNetworkStatusUi();
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void OnPhoneLinkMessage(PhoneLinkWatcher source, PhoneLinkMessage message)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(source, _phoneLinkWatcher))
                {
                    return;
                }

                Log.Info($"电脑“手机连接”收到验证码（来自 {message.Sender}）");
                HandleIncomingCode(new CodeReceivedEventArgs
                {
                    Code = message.Code,
                    Sender = message.Sender,
                    ClientAddress = IPAddress.None,
                    ReceivedAt = DateTimeOffset.Now,
                });
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void OnRelayStatus(NtfyRelayClient source, RelayStatus status)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated || !ReferenceEquals(source, _relayClient))
            {
                return;
            }

            BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(source, _relayClient))
                {
                    HandleRelayStatus(status);
                }
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void HandleRelayStatus(RelayStatus status)
    {
        if (_relayState != status.State)
        {
            var detail = string.IsNullOrEmpty(status.Detail) ? string.Empty : "（" + status.Detail + "）";
            Log.Info($"云端中继状态：{status.State}{detail}");
        }

        _relayState = status.State;
        _relayDetail = status.Detail;
        UpdateNetworkStatusUi();
    }

    private void OnRelayMessage(NtfyRelayClient source, RelayIncomingMessage message)
    {
        if (!ReferenceEquals(source, _relayClient))
        {
            return;
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var age = nowUnix - message.TimeUnix;
        if (message.TimeUnix <= 0 || age > 300)
        {
            Log.Info($"云端中继收到过期消息，已忽略（{age} 秒前）");
            return;
        }

        var decision = RelayProtocol.Evaluate(message.Message, _config.Token);
        if (decision.Kind == RelayDecisionKind.Unauthorized)
        {
            Log.Warn("云端中继消息令牌不匹配，已拒绝");
            return;
        }

        if (decision.Kind == RelayDecisionKind.NoCode)
        {
            Log.Info($"云端中继消息未识别到验证码（正文 {decision.TextLength} 字）");
            return;
        }

        try
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            Log.Info($"云端中继收到验证码（延迟 {Math.Max(0, age)} 秒内）");
            BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(source, _relayClient))
                {
                    return;
                }

                HandleIncomingCode(new CodeReceivedEventArgs
                {
                    Code = decision.Code!,
                    Sender = decision.Sender,
                    ClientAddress = IPAddress.None,
                    ReceivedAt = DateTimeOffset.Now,
                });
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void StartServer()
    {
        if (_server is not null)
        {
            return;
        }

        var ports = new List<int> { _config.Port };
        for (var i = 0; i < 20; i++)
        {
            var candidate = BridgeServer.DefaultPort + i;
            if (!ports.Contains(candidate))
            {
                ports.Add(candidate);
            }
        }

        Exception? lastError = null;
        foreach (var port in ports)
        {
            var candidate = new BridgeServer(port, _config.Token);
            candidate.ShortcutBytes = _shortcutBytes;
            candidate.ImportPageHtml = _importPageHtml;
            candidate.QrScriptBytes = _qrScriptBytes;
            candidate.Diagnostic += OnServerDiagnostic;
            candidate.CodeReceived += OnCodeReceived;
            try
            {
                candidate.Start();
                _server = candidate;
                _serverRunning = true;
                _listenError = null;
                if (port != _config.Port)
                {
                    _config.Port = port;
                    ConfigStore.Save(_config);
                    Log.Info($"局域网端口被占用，已改用 {port}");
                }
                else
                {
                    Log.Info($"局域网直连监听 0.0.0.0:{port}");
                }

                UpdateAddressUi();
                return;
            }
            catch (Exception ex) when (ex is SocketException or InvalidOperationException or ObjectDisposedException)
            {
                lastError = ex;
                candidate.Diagnostic -= OnServerDiagnostic;
                candidate.CodeReceived -= OnCodeReceived;
                candidate.Dispose();
            }
        }

        _serverRunning = false;
        _listenError = lastError?.Message ?? "无法绑定任何端口";
        Log.Error("局域网直连监听未启动（云端中继不受影响）", lastError);
        UpdateAddressUi();
        UpdateEmptyHint();
    }

    private void RegisterHotkey()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        _hotkeyRegistered = Native.RegisterHotKey(
            Handle,
            HotkeyId,
            Native.ModControl | Native.ModAlt | Native.ModNoRepeat,
            (uint)Keys.O);
        if (!_hotkeyRegistered)
        {
            Log.Warn("Ctrl+Alt+O 热键注册失败，可能已被其他程序占用");
        }
    }

    private void OnServerDiagnostic(string message)
    {
        Log.Info("server: " + message);
    }

    private void OnCodeReceived(CodeReceivedEventArgs args)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(new Action(() => HandleIncomingCode(args)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void HandleIncomingCode(CodeReceivedEventArgs args)
    {
        // Direct LAN and cloud relay can both deliver the same SMS. Never copy or
        // notify twice just because two paths happened to be available.
        if (string.Equals(_lastAcceptedCode, args.Code, StringComparison.Ordinal) &&
            (DateTime.Now - _lastAcceptedAt).TotalSeconds < 8)
        {
            Log.Info("双通道重复验证码已忽略");
            return;
        }

        _lastAcceptedCode = args.Code;
        _lastAcceptedAt = DateTime.Now;
        _lastCode = args.Code;
        _lastCodeAt = DateTime.Now;

        _entries.Insert(0, new CodeEntry(args.Code, args.Sender, args.ReceivedAt));
        if (_entries.Count > 20)
        {
            _entries.RemoveRange(20, _entries.Count - 20);
        }

        var copied = TrySetClipboard(args.Code);
        if (!copied)
        {
            Log.Warn("剪贴板写入失败");
        }

        UpdateHistory();

        var title = copied ? $"验证码已复制 · {args.Code}" : $"收到验证码 · {args.Code}";
        var sender = string.IsNullOrWhiteSpace(args.Sender) ? null : args.Sender;
        var body = copied
            ? sender is null ? "直接按 Ctrl+V 粘贴" : $"来自 {sender} · 直接按 Ctrl+V 粘贴"
            : "自动复制没有成功，请在“最近验证码”里点一下复制";
        ShowBalloon(title, body);
        UpdateTrayMenuState();
    }

    // -------------------------------------------------------------- code handling

    private bool TrySetClipboard(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            Clipboard.SetDataObject(text, copy: true, retryTimes: 10, retryDelay: 60);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ThreadStateException)
        {
            Log.Warn("写入剪贴板异常：" + ex.GetType().Name);
            return false;
        }
    }

    private void CopyLatestCode()
    {
        if (!HasFreshCode())
        {
            ShowBalloon("没有可用的验证码", "等待 iPhone 收到新验证码后再试。");
            return;
        }

        var code = _lastCode!;
        if (TrySetClipboard(code))
        {
            ShowBalloon($"验证码已复制 · {code}", "直接按 Ctrl+V 粘贴");
        }
        else
        {
            ShowBalloon("复制失败", "剪贴板被其他程序占用，请再试一次。");
        }
    }

    private bool HasFreshCode()
    {
        return !string.IsNullOrEmpty(_lastCode) &&
               (DateTime.Now - _lastCodeAt).TotalMinutes < 5;
    }

    private async void CopyAddressFromUi()
    {
        var url = CurrentUrl;
        if (url is null)
        {
            ShowBalloon("还没有可用的电脑地址", "请先让电脑连接网络，再点“换地址”刷新。");
            return;
        }

        await CopyWithFeedbackAsync(_copyUrlButton, url);
    }

    private async void CopyTokenFromUi()
    {
        await CopyWithFeedbackAsync(_copyTokenButton, _config.Token);
    }

    private void CopyAddress(bool showBalloon)
    {
        var url = CurrentUrl;
        if (url is null)
        {
            if (showBalloon)
            {
                ShowBalloon("还没有可用的电脑地址", "请先让电脑连接网络，再打开主界面点“换地址”刷新。");
            }

            return;
        }

        if (TrySetClipboard(url) && showBalloon)
        {
            ShowBalloon("电脑地址已复制", url);
        }
    }

    private void CopyToken(bool showBalloon)
    {
        if (TrySetClipboard(_config.Token) && showBalloon)
        {
            ShowBalloon("配对令牌已复制", "把它填进 iPhone 自动化的 token 字段");
        }
    }

    private async Task CopyWithFeedbackAsync(RoundedButton button, string value)
    {
        if (string.IsNullOrEmpty(value) || !button.Enabled)
        {
            return;
        }

        if (!TrySetClipboard(value))
        {
            ShowBalloon("复制失败", "剪贴板被其他程序占用，请再试一次。");
            return;
        }

        var originalText = button.Text;
        var originalGlyph = button.Glyph;
        var originalFill = button.FillColor;
        var originalHover = button.HoverColor;
        var originalPressed = button.PressedColor;
        var originalTextColor = button.TextColor;

        button.Text = "已复制";
        button.Glyph = ButtonGlyph.Check;
        button.FillColor = Ui.GreenSoft;
        button.HoverColor = Ui.GreenSoft;
        button.PressedColor = Ui.GreenSoft;
        button.TextColor = Ui.Green;
        button.Invalidate();

        await Task.Delay(1300);
        if (button.IsDisposed)
        {
            return;
        }

        button.Text = originalText;
        button.Glyph = originalGlyph;
        button.FillColor = originalFill;
        button.HoverColor = originalHover;
        button.PressedColor = originalPressed;
        button.TextColor = originalTextColor;
        button.Invalidate();
    }

    private void CopyFromHistory(string code)
    {
        if (!TrySetClipboard(code))
        {
            ShowBalloon("复制失败", "剪贴板被其他程序占用，请再试一次。");
        }
    }

    private void UpdateHistory()
    {
        foreach (var row in _rows)
        {
            _cardHistory.Controls.Remove(row);
            row.Dispose();
        }

        _rows.Clear();

        if (_entries.Count == 0)
        {
            _emptyState.Visible = true;
            _emptyState.Invalidate();
            return;
        }

        _emptyState.Visible = false;

        var count = Math.Min(HistoryDisplayCount, _entries.Count);
        var left = Ui.Px(_cardHistory, 24f);
        var width = _cardHistory.ClientSize.Width - left * 2;
        var rowHeight = Ui.Px(_cardHistory, 40f);
        var top = Ui.Px(_cardHistory, 46f);

        for (var i = 0; i < count; i++)
        {
            var entry = _entries[i];
            var sender = string.IsNullOrWhiteSpace(entry.Sender) ? "iPhone 短信" : entry.Sender;
            var time = entry.ReceivedAt.LocalDateTime.Date == DateTime.Today
                ? entry.ReceivedAt.LocalDateTime.ToString("HH:mm:ss")
                : entry.ReceivedAt.LocalDateTime.ToString("MM-dd HH:mm");

            var row = new HistoryRow
            {
                Code = entry.Code,
                Sender = sender,
                TimeText = time,
                Location = new Point(left, top + i * rowHeight),
                Size = new Size(width, rowHeight),
                AccessibleName = $"验证码 {entry.Code}，点击复制",
            };
            row.CopyRequested += CopyFromHistory;
            _rows.Add(row);
            _cardHistory.Controls.Add(row);
            row.BringToFront();
        }
    }

    private void UpdateEmptyHint()
    {
        _emptyState.SubText = _hotkeyRegistered
            ? "收到后自动复制 · Ctrl+Alt+O 可直接输入"
            : "收到后将自动复制到剪贴板";
        _emptyState.Invalidate();
    }

    // ---------------------------------------------------------------- address UI

    private string CloudUrl => $"{_config.RelayBaseUrl.TrimEnd('/')}/{_config.RelayTopic}";

    private AddressChoice? CurrentChoice =>
        _choiceIndex >= 0 && _choiceIndex < _addressChoices.Count ? _addressChoices[_choiceIndex] : null;

    private string? CurrentUrl => CurrentChoice?.Url;

    private bool LanAvailable => _serverRunning && _addresses.Count > 0;

    private string? LanImportUrl
    {
        get
        {
            if (!_serverRunning)
            {
                return null;
            }

            var local = _addressChoices.FirstOrDefault(choice => !choice.IsCloud);
            if (local is null || !Uri.TryCreate(local.Url, UriKind.Absolute, out var uri))
            {
                return null;
            }

            return $"{uri.GetLeftPart(UriPartial.Authority)}/import";
        }
    }

    private void RefreshAddresses(bool cycle)
    {
        var previous = CurrentUrl;
        List<NetworkAddress> found;
        try
        {
            found = NetworkAddresses.GetCandidates().ToList();
        }
        catch (Exception ex)
        {
            Log.Warn("检测局域网地址失败：" + ex.GetType().Name);
            found = new List<NetworkAddress>();
        }

        _addresses = found;

        var choices = new List<AddressChoice>
        {
            new(CloudUrl, "云端中继", true),
        };
        if (_serverRunning)
        {
            foreach (var address in _addresses)
            {
                choices.Add(new AddressChoice(
                    $"http://{address.Address}:{_config.Port}/otp",
                    address.Label,
                    false));
            }
        }

        _addressChoices.Clear();
        _addressChoices.AddRange(choices);

        var oldIndex = previous is null
            ? -1
            : _addressChoices.FindIndex(choice => string.Equals(choice.Url, previous, StringComparison.Ordinal));

        if (oldIndex >= 0)
        {
            _choiceIndex = cycle && _addressChoices.Count > 1
                ? (oldIndex + 1) % _addressChoices.Count
                : oldIndex;
        }
        else
        {
            _choiceIndex = 0;
        }

        UpdateAddressUi();
    }

    private void SwitchAddress()
    {
        RefreshAddresses(cycle: true);

        if (_addressChoices.Count > 1)
        {
            return;
        }

        if (!_serverRunning)
        {
            ShowBalloon("局域网直连未启动", "云端中继仍然可用（“复制”按钮复制的云端地址继续有效）。如需同 Wi-Fi 直连，请查看日志。");
        }
        else if (_addresses.Count == 0)
        {
            ShowBalloon("未发现局域网地址", "当前使用云端中继，任意网络可用。需要同 Wi-Fi 直连时，请连接 Wi-Fi 后再点“换地址”。");
        }
        else
        {
            ShowBalloon("已重新检测", "当前为云端中继地址；点“换地址”可切到局域网直连地址。");
        }
    }

    private void UpdateAddressUi()
    {
        var choice = CurrentChoice;
        if (choice is null)
        {
            _urlField.SetValue("正在准备地址…", placeholder: true);
            _copyUrlButton.Enabled = false;
        }
        else
        {
            _urlField.SetValue(choice.Url);
            _copyUrlButton.Enabled = true;
            _toolTip.SetToolTip(
                _urlField,
                choice.IsCloud
                    ? "云端中继地址：手机和电脑不在同一网络也能用。点“换地址”可切换到局域网直连地址。"
                    : $"当前网卡：{choice.Label}。同一 Wi-Fi 下延迟更低；点“换地址”切换地址。");
        }

        _tokenField.SetValue(_config.Token);
        _switchAddressButton.Enabled = _addressChoices.Count > 0;
        _toolTip.SetToolTip(
            _switchAddressButton,
            _addressChoices.Count > 1
                ? "切换地址：云端中继（任意网络） / 局域网直连（同一 Wi-Fi 更快）"
                : "重新检测地址；电脑连上 Wi-Fi 后会出现局域网直连选项");
        UpdateNetworkStatusUi();
    }

    private void UpdateNetworkStatusUi()
    {
        UpdateTrayMenuState();
        UpdateTrayIconText();
        Invalidate(new Rectangle(0, 0, Width, Ui.Px(this, HeaderAreaHeight)));
    }

    private HeaderStatus GetHeaderStatus()
    {
        var lan = LanAvailable;
        if (_relayState == RelayConnectionState.Connected)
        {
            var text = _phoneLinkState == PhoneLinkState.Attached
                ? "云端中继在线 · 手机连接已接入"
                : lan ? "云端中继在线 · 局域网备用" : "云端中继在线";
            return new HeaderStatus(
                text,
                Ui.GreenBright,
                Ui.GreenSoft,
                Ui.Hex("#0B6A35"));
        }

        if (_phoneLinkState == PhoneLinkState.Attached)
        {
            return new HeaderStatus(
                "手机连接已接入 · 本地自动同步",
                Ui.GreenBright,
                Ui.GreenSoft,
                Ui.Hex("#0B6A35"));
        }

        switch (_relayState)
        {
            case RelayConnectionState.Connecting:
                return new HeaderStatus(
                    lan ? "云端中继连接中 · 局域网可用" : "云端中继连接中…",
                    Ui.Yellow,
                    Ui.AmberSoft,
                    Ui.AmberText);
            case RelayConnectionState.Reconnecting:
                return new HeaderStatus(
                    lan ? "云端中继重连中 · 局域网可用" : "云端中继重连中…",
                    Ui.Yellow,
                    Ui.AmberSoft,
                    Ui.AmberText);
            default:
                return lan
                    ? new HeaderStatus("云端中继未启动 · 局域网直连", Ui.Yellow, Ui.AmberSoft, Ui.AmberText)
                    : new HeaderStatus("网络尚未连接", Ui.Hex("#F87171"), Ui.RedSoft, Ui.Hex("#A4262C"));
        }
    }

    private void UpdateTrayIconText()
    {
        if (_relayState == RelayConnectionState.Connected)
        {
            _trayIcon.Text = "验证码桥 · 云端中继在线";
            return;
        }

        if (_phoneLinkState == PhoneLinkState.Attached)
        {
            _trayIcon.Text = "验证码桥 · 手机连接已接入";
            return;
        }

        var lan = LanAvailable;
        var text = _relayState switch
        {
            RelayConnectionState.Connecting => "验证码桥 · 云端中继连接中",
            RelayConnectionState.Reconnecting => "验证码桥 · 云端中继重连中",
            _ => lan ? "验证码桥 · 局域网直连" : "验证码桥 · 等待网络",
        };
        if (_relayState != RelayConnectionState.Connected && lan)
        {
            text += " · 局域网可用";
        }

        if (text.Length > 63)
        {
            text = text[..60] + "…";
        }

        _trayIcon.Text = text;
    }

    private void UpdateTrayMenuState()
    {
        _copyLatestItem.Enabled = HasFreshCode();
        _copyUrlItem.Enabled = CurrentUrl is not null;
        _copyTokenItem.Enabled = true;
        _startupTrayItem.Checked = _startupCheck.Checked;
        foreach (var (item, baseUrl) in _relayPresetItems)
        {
            item.Checked = string.Equals(
                NtfyRelayClient.NormalizeBaseUrl(baseUrl),
                _config.RelayBaseUrl,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    // --------------------------------------------------------------- token/guide

    private void RegenerateToken()
    {
        if (_initializing)
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            "重新生成后，iPhone 自动化里的旧令牌会立即失效，需要换成新令牌。\n\n确定要重新生成吗？",
            "重新生成配对令牌",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        _config.Token = BridgeServer.GenerateToken();
        ConfigStore.Save(_config);
        _server?.SetToken(_config.Token);
        _tokenField.SetValue(_config.Token);
        Log.Info("配对令牌已重新生成");
        ShowBalloon("配对令牌已更新", "请在 iPhone 自动化里换成新令牌，否则验证码不会到达电脑。");
    }

    private void SwitchRelayServer(string baseUrl)
    {
        if (_initializing)
        {
            return;
        }

        var normalized = NtfyRelayClient.NormalizeBaseUrl(baseUrl);
        if (string.Equals(normalized, _config.RelayBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"切换到中继服务器：\n{normalized}\n\n中继主题会重新生成，旧地址立即失效。切换后需要把电脑界面上的新地址填回 iPhone 自动化。\n\n确定切换吗？",
            "切换云端中继",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        _config.RelayBaseUrl = normalized;
        _config.RelayTopic = NtfyRelayClient.NewTopic();
        ConfigStore.Save(_config);
        Log.Info($"云端中继服务器已切换为 {normalized}");

        StartRelay();
        RefreshAddresses(cycle: false);
        _choiceIndex = 0;
        UpdateAddressUi();
        ShowBalloon("云端中继已切换", "请把界面上的新地址更新到 iPhone 自动化。");
    }

    private void RotateRelayTopic()
    {
        if (_initializing)
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            "换一个中继主题？\n\n旧地址立即失效，换好后需要把界面上的新地址填回 iPhone 自动化。\n\n确定更换吗？",
            "更换中继主题",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        _config.RelayTopic = NtfyRelayClient.NewTopic();
        ConfigStore.Save(_config);
        Log.Info("中继主题已更新");

        StartRelay();
        RefreshAddresses(cycle: false);
        _choiceIndex = 0;
        UpdateAddressUi();
        ShowBalloon("中继主题已更新", "请把界面上的新地址更新到 iPhone 自动化。");
    }

    private void OpenPhoneLink()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = @"shell:AppsFolder\Microsoft.YourPhone_8wekyb3d8bbwe!App",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn("打开电脑“手机连接”失败：" + ex.GetType().Name);
            ShowBalloon("无法打开“手机连接”", "请从开始菜单打开 Windows“手机连接”，连接 iPhone 后再试。");
        }
    }

    private void OpenImportPage()
    {
        var url = LanImportUrl;
        if (url is null || _shortcutBytes is null || _importPageHtml is null)
        {
            ShowBalloon("暂时无法手机导入",
                "电脑现在没有可用的局域网地址，或局域网直连未启动。可以先把“快捷指令”文件夹里的 验证码桥.shortcut 发到手机导入；连上 Wi-Fi 后再点“手机导入”。");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn("打开手机导入页失败：" + ex.GetType().Name);
            ShowBalloon("无法打开手机导入页", $"请在电脑浏览器里打开 {url}，或用微信把快捷指令文件发到手机。");
        }
    }

    private void OpenGuide()
    {
        try
        {
            var text = ReadEmbeddedText("CodeBridge.guide.html");
            if (text is null)
            {
                ShowBalloon("找不到教程", "请重新运行验证码桥安装程序。");
                return;
            }

            File.WriteAllText(AppPaths.GuidePath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            WriteGuideImages();
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.GuidePath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Log.Warn("打开图文教程失败：" + ex.GetType().Name);
            ShowBalloon("无法打开教程", "请到数据文件夹查看 使用教程.html。");
        }
    }

    private static void WriteGuideImages()
    {
        const string prefix = "CodeBridge.guide.images.";
        var imageDirectory = Path.Combine(AppPaths.DataDirectory, "images");
        Directory.CreateDirectory(imageDirectory);
        var assembly = Assembly.GetExecutingAssembly();

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var fileName = resourceName[prefix.Length..];
            if (fileName.Length == 0 || fileName != Path.GetFileName(fileName))
            {
                continue;
            }

            using var input = assembly.GetManifestResourceStream(resourceName);
            if (input is null)
            {
                continue;
            }

            using var output = File.Create(Path.Combine(imageDirectory, fileName));
            input.CopyTo(output);
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{AppPaths.DataDirectory}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn("打开数据文件夹失败：" + ex.GetType().Name);
        }
    }

    // --------------------------------------------------------------- startup flag

    private void OnStartupCheckedChanged(object? sender, EventArgs e)
    {
        if (_initializing || _syncingStartup)
        {
            return;
        }

        var wanted = _startupCheck.Checked;
        if (!StartupManager.Set(wanted, out var error))
        {
            _syncingStartup = true;
            _startupCheck.Checked = !wanted;
            _syncingStartup = false;
            MessageBox.Show(
                this,
                "无法修改开机启动设置：\n" + (error ?? "未知错误"),
                "验证码桥",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        UpdateTrayMenuState();
    }

    private void ToggleStartupFromTray()
    {
        var wanted = !StartupManager.IsEnabled();
        if (!StartupManager.Set(wanted, out var error))
        {
            ShowBalloon("无法修改开机启动设置", error ?? "请查看日志");
            return;
        }

        _syncingStartup = true;
        _startupCheck.Checked = wanted;
        _syncingStartup = false;
        UpdateTrayMenuState();
    }

    // ------------------------------------------------------------ tray / showing

    private void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try
        {
            _trayIcon.BalloonTipTitle = title.Length > 63 ? title[..60] + "…" : title;
            _trayIcon.BalloonTipText = text;
            _trayIcon.BalloonTipIcon = icon;
            _trayIcon.ShowBalloonTip(5000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void HideToTray(bool initial = false)
    {
        if (_exiting)
        {
            return;
        }

        if (!Visible && _hidden)
        {
            return;
        }

        Hide();
        _hidden = true;

        if (!initial && !_closeHintShown)
        {
            _closeHintShown = true;
            ShowBalloon("验证码桥仍在后台运行", "收到验证码后仍会自动复制。双击托盘图标可重新打开；右键可退出。");
        }
    }

    private void ShowFromTray()
    {
        if (_exiting || IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(ShowFromTray));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }

            return;
        }

        if (!Visible)
        {
            Show();
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        _hidden = false;
        Activate();
        BringToFront();
        TopMost = true;
        TopMost = false;
    }

    private void ShowEventLoop()
    {
        while (!_lifetime.IsCancellationRequested)
        {
            bool signaled;
            try
            {
                signaled = _showEvent.WaitOne(250);
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (!signaled || _lifetime.IsCancellationRequested)
            {
                continue;
            }

            try
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(new Action(ShowFromTray));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }
        }
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
        {
            _exiting = true;
        }

        if (!_exiting)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _lifetime.Cancel();
        if (_hotkeyRegistered && IsHandleCreated)
        {
            try
            {
                Native.UnregisterHotKey(Handle, HotkeyId);
            }
            catch (Exception)
            {
            }
        }

        StopRelay();
        StopPhoneLink();
        _server?.Dispose();
        _server = null;

        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayMenu.Dispose();
        _toolTip.Dispose();
        _showEvent.Dispose();

        _titleFont.Dispose();
        _subtitleFont.Dispose();
        _pillFont.Dispose();
        _logo?.Dispose();
        _appIcon?.Dispose();

        base.OnFormClosed(e);
    }

    // ------------------------------------------------------------- hotkey & input

    private void HandleHotkey()
    {
        if (!HasFreshCode())
        {
            ShowBalloon("没有可用的验证码", "请等 iPhone 收到新的验证码。");
            return;
        }

        if (Native.GetForegroundWindow() == Handle)
        {
            ShowBalloon("请先切换窗口", "把光标放到要输入验证码的输入框里，再按 Ctrl+Alt+O。");
            return;
        }

        var ok = Native.TypeUnicode(_lastCode!);
        Log.Info(ok ? "已通过热键输入最近验证码" : "热键输入失败");
    }

    // ------------------------------------------------------------------- window UI

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyInitialDpiScale();
        Native.ApplyWindowChrome(Handle, Ui.Page);
    }

    private void ApplyInitialDpiScale()
    {
        var scale = DeviceDpi / 96f;
        if (_dpiScaled || scale < 1.01f)
        {
            return;
        }

        _dpiScaled = true;
        SuspendLayout();
        ClientSize = new Size(
            (int)Math.Round(DesignWidth * scale),
            (int)Math.Round(DesignHeight * scale));
        ScaleDesignControls(this, scale);
        ResumeLayout(performLayout: true);
        PerformLayout();
        Invalidate();
    }

    /// <summary>
    /// At this point every child is still at its 96-DPI design coordinates.
    /// Fonts are point-based and therefore already render at the real DPI, so
    /// only bounds need to be multiplied. Auto-sized labels are left to size
    /// themselves and only have their location moved.
    /// </summary>
    private static void ScaleDesignControls(Control parent, float scale)
    {
        foreach (Control child in parent.Controls)
        {
            var location = new Point(
                (int)Math.Round(child.Left * scale),
                (int)Math.Round(child.Top * scale));
            var autoSized = child is Label { AutoSize: true } or CheckBox { AutoSize: true };
            child.Location = location;
            if (!autoSized)
            {
                child.Size = new Size(
                    (int)Math.Round(child.Width * scale),
                    (int)Math.Round(child.Height * scale));
            }

            if (child.HasChildren)
            {
                ScaleDesignControls(child, scale);
            }
        }
    }

    private Rectangle CloseButtonRect
    {
        get
        {
            var width = Ui.Px(this, 38f);
            var height = Ui.Px(this, 28f);
            return new Rectangle(Width - Ui.Px(this, 10f) - width, Ui.Px(this, 6f), width, height);
        }
    }

    private Rectangle MinimizeButtonRect
    {
        get
        {
            var close = CloseButtonRect;
            var width = Ui.Px(this, 38f);
            return new Rectangle(close.Left - width - Ui.Px(this, 2f), close.Top, width, close.Height);
        }
    }

    private void InvalidateCaptionButtons()
    {
        var close = CloseButtonRect;
        close.Inflate(Ui.Px(this, 3f), Ui.Px(this, 3f));
        var minimize = MinimizeButtonRect;
        minimize.Inflate(Ui.Px(this, 3f), Ui.Px(this, 3f));
        Invalidate(close);
        Invalidate(minimize);
    }

    private void ResetCaptionHover()
    {
        if (_closeHover || _minHover || _closePressed || _minPressed)
        {
            _closeHover = false;
            _minHover = false;
            _closePressed = false;
            _minPressed = false;
            InvalidateCaptionButtons();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var close = CloseButtonRect.Contains(e.Location);
        var minimize = MinimizeButtonRect.Contains(e.Location);
        if (close != _closeHover || minimize != _minHover)
        {
            _closeHover = close;
            _minHover = minimize;
            InvalidateCaptionButtons();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        ResetCaptionHover();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (CloseButtonRect.Contains(e.Location))
            {
                _closePressed = true;
                InvalidateCaptionButtons();
                return;
            }

            if (MinimizeButtonRect.Contains(e.Location))
            {
                _minPressed = true;
                InvalidateCaptionButtons();
                return;
            }
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && (_closePressed || _minPressed))
        {
            var close = _closePressed && CloseButtonRect.Contains(e.Location);
            var minimize = _minPressed && MinimizeButtonRect.Contains(e.Location);
            _closePressed = false;
            _minPressed = false;
            InvalidateCaptionButtons();
            if (close)
            {
                HideToTray();
            }
            else if (minimize)
            {
                WindowState = FormWindowState.Minimized;
            }

            return;
        }

        base.OnMouseUp(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WmHotkey && m.WParam.ToInt32() == HotkeyId)
        {
            HandleHotkey();
            return;
        }

        if (m.Msg == Native.WmNcHitTest)
        {
            base.WndProc(ref m);
            if ((int)m.Result == Native.HtClient)
            {
                var screenPoint = new Point(
                    unchecked((short)(long)m.LParam),
                    unchecked((short)((long)m.LParam >> 16)));
                var clientPoint = PointToClient(screenPoint);
                if (CloseButtonRect.Contains(clientPoint) || MinimizeButtonRect.Contains(clientPoint))
                {
                    m.Result = (IntPtr)Native.HtClient;
                    return;
                }

                if (clientPoint.Y < Ui.Px(this, TitleBarHeight) && clientPoint.Y >= 0)
                {
                    m.Result = (IntPtr)Native.HtCaption;
                    return;
                }
            }

            return;
        }

        if (m.Msg == Native.WmNcMouseMove)
        {
            ResetCaptionHover();
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == Native.WmNcLButtonDblClk)
        {
            // The custom title bar is a drag handle only, never a maximize handle.
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Page);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        PaintHero(g);
        PaintTitleBar(g);

        base.OnPaint(e);
    }

    private void PaintTitleBar(Graphics g)
    {
        if (_logo is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(
                _logo,
                new Rectangle(Ui.Px(this, 24f), Ui.Px(this, 10f), Ui.Px(this, 20f), Ui.Px(this, 20f)));
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }

        TextRenderer.DrawText(
            g,
            "验证码桥",
            _titleBarFont,
            new Rectangle(Ui.Px(this, 50f), Ui.Px(this, 6f), Ui.Px(this, 300f), Ui.Px(this, 28f)),
            Ui.TextSoft,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        var close = CloseButtonRect;
        if (_closeHover || _closePressed)
        {
            using var path = Ui.Round(
                new RectangleF(close.X, close.Y, close.Width, close.Height), Ui.F(this, 7f));
            using var brush = new SolidBrush(_closePressed ? Ui.Hex("#B42318") : Ui.Hex("#C42B1C"));
            g.FillPath(brush, path);
        }

        var closeColor = _closeHover || _closePressed ? Color.White : Ui.Hex("#475467");
        using (var pen = new Pen(closeColor, Math.Max(1.2f, Ui.F(this, 1.45f)))
               {
                   StartCap = LineCap.Round,
                   EndCap = LineCap.Round,
               })
        {
            var centerX = close.Left + close.Width / 2f;
            var centerY = close.Top + close.Height / 2f;
            var arm = Ui.F(this, 4.8f);
            g.DrawLine(pen, centerX - arm, centerY - arm, centerX + arm, centerY + arm);
            g.DrawLine(pen, centerX + arm, centerY - arm, centerX - arm, centerY + arm);
        }

        var minimize = MinimizeButtonRect;
        if (_minHover || _minPressed)
        {
            using var path = Ui.Round(
                new RectangleF(minimize.X, minimize.Y, minimize.Width, minimize.Height), Ui.F(this, 7f));
            using var brush = new SolidBrush(_minPressed ? Ui.Hex("#DDE4EE") : Ui.Hex("#E8EDF5"));
            g.FillPath(brush, path);
        }

        using (var pen = new Pen(Ui.Hex("#475467"), Math.Max(1.2f, Ui.F(this, 1.45f)))
               {
                   StartCap = LineCap.Round,
                   EndCap = LineCap.Round,
               })
        {
            var centerY = minimize.Top + minimize.Height / 2f;
            g.DrawLine(pen, minimize.Left + Ui.F(this, 14f), centerY, minimize.Right - Ui.F(this, 14f), centerY);
        }
    }

    private void PaintHero(Graphics g)
    {
        var hero = new RectangleF(
            Ui.F(this, HeroCardLeft),
            Ui.F(this, HeroCardTop),
            Ui.F(this, HeroCardWidth),
            Ui.F(this, HeroCardHeight));
        var radius = Ui.F(this, 22f);

        using (var heroPath = Ui.Round(hero, radius))
        {
            using (var gradient = new LinearGradientBrush(hero, Ui.HeaderTop, Ui.HeaderBottom, 18f))
            {
                gradient.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Ui.HeaderTop, Ui.HeaderMid, Ui.HeaderBottom },
                    Positions = new[] { 0f, 0.56f, 1f },
                };
                g.FillPath(gradient, heroPath);
            }

            var state = g.Save();
            g.SetClip(heroPath, CombineMode.Intersect);

            using (var glow = new SolidBrush(Color.FromArgb(72, 56, 189, 248)))
            {
                g.FillEllipse(glow, hero.Right - Ui.F(this, 150f), hero.Top - Ui.F(this, 120f), Ui.F(this, 280f), Ui.F(this, 280f));
            }

            using (var glow = new SolidBrush(Color.FromArgb(42, 129, 140, 248)))
            {
                g.FillEllipse(glow, hero.Right - Ui.F(this, 330f), hero.Top + Ui.F(this, 36f), Ui.F(this, 240f), Ui.F(this, 240f));
            }

            using (var glow = new SolidBrush(Color.FromArgb(28, 125, 211, 252)))
            {
                g.FillEllipse(glow, hero.Left - Ui.F(this, 80f), hero.Bottom - Ui.F(this, 120f), Ui.F(this, 210f), Ui.F(this, 210f));
            }

            using (var pen = new Pen(Color.FromArgb(26, 255, 255, 255), Math.Max(1f, Ui.F(this, 1.2f))))
            {
                g.DrawEllipse(pen, hero.Right - Ui.F(this, 228f), hero.Top - Ui.F(this, 40f), Ui.F(this, 250f), Ui.F(this, 250f));
                g.DrawEllipse(pen, hero.Right - Ui.F(this, 148f), hero.Top + Ui.F(this, 8f), Ui.F(this, 120f), Ui.F(this, 120f));
            }

            g.Restore(state);
        }

        if (_logo is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(
                _logo,
                new Rectangle(Ui.Px(this, 46f), Ui.Px(this, 70f), Ui.Px(this, 44f), Ui.Px(this, 44f)));
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }

        TextRenderer.DrawText(
            g,
            "验证码桥",
            _titleFont,
            new Rectangle(Ui.Px(this, 108f), Ui.Px(this, 60f), Ui.Px(this, 320f), Ui.Px(this, 34f)),
            Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);

        TextRenderer.DrawText(
            g,
            "iPhone 短信验证码，自动复制到这台电脑",
            _subtitleFont,
            new Rectangle(Ui.Px(this, 109f), Ui.Px(this, 95f), Ui.Px(this, 400f), Ui.Px(this, 19f)),
            Color.FromArgb(200, 226, 236, 255),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);

        var status = GetHeaderStatus();
        var measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var measure = TextRenderer.MeasureText(g, status.Text, _pillFont, new Size(10000, 100), measureFlags);
        var chipHeight = Ui.F(this, 26f);
        var chipWidth = (float)measure.Width + Ui.F(this, 38f);
        var chipX = Ui.F(this, 108f);
        var chipY = Ui.F(this, 116f);
        var chipRect = new RectangleF(chipX, chipY, chipWidth, chipHeight);

        using (var path = Ui.Round(chipRect, chipHeight / 2f))
        using (var brush = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
        {
            g.FillPath(brush, path);
        }

        using (var brush = new SolidBrush(status.Dot))
        {
            var dot = Ui.F(this, 3.2f);
            g.FillEllipse(brush, chipX + Ui.F(this, 13f), chipY + (chipHeight - dot * 2) / 2f, dot * 2, dot * 2);
        }

        TextRenderer.DrawText(
            g,
            status.Text,
            _pillFont,
            new Rectangle(
                (int)(chipX + Ui.F(this, 23f)),
                (int)chipY,
                Math.Max(1, (int)(chipWidth - Ui.F(this, 33f))),
                (int)chipHeight),
            Color.FromArgb(238, 246, 250, 255),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        // A small glass chip on the right balances the hero and shows the flow.
        var flowFont = Ui.Font(8.3f, FontStyle.Bold);
        using var flow = flowFont;
        var flowFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var flowText = "iPhone  →  PC";
        var flowMeasure = TextRenderer.MeasureText(g, flowText, flow, new Size(10000, 100), flowFlags);
        var flowHeight = Ui.F(this, 26f);
        var flowWidth = (float)flowMeasure.Width + Ui.F(this, 30f);
        var flowRect = new RectangleF(
            hero.Right - Ui.F(this, 22f) - flowWidth,
            hero.Top + Ui.F(this, 18f),
            flowWidth,
            flowHeight);
        using (var path = Ui.Round(flowRect, flowHeight / 2f))
        using (var brush = new SolidBrush(Color.FromArgb(24, 255, 255, 255)))
        {
            g.FillPath(brush, path);
        }

        TextRenderer.DrawText(
            g,
            flowText,
            flow,
            Rectangle.Round(flowRect),
            Color.FromArgb(222, 233, 243, 255),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    // --------------------------------------------------------------------- helpers

    private static Icon? LoadIcon()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodeBridge.app.ico");
            return stream is null ? null : new Icon(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? LoadEmbeddedBytes(string resourceName)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                return null;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Image? LoadLogo()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodeBridge.app-icon.png");
            if (stream is null)
            {
                return null;
            }

            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? ReadEmbeddedText(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private sealed record CodeEntry(string Code, string? Sender, DateTimeOffset ReceivedAt);

    private sealed record AddressChoice(string Url, string Label, bool IsCloud);

    private sealed record HeaderStatus(string Text, Color Dot, Color Background, Color Foreground);
}
