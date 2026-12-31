using System.Diagnostics;
using System.Windows.Automation;
using CodeBridge.Core;

namespace CodeBridge.App;

internal enum PhoneLinkState
{
    Unavailable,
    Attached,
}

internal sealed record PhoneLinkMessage(string Sender, string Text, string Code);

/// <summary>
/// Reads the conversation previews that Windows Phone Link already syncs from
/// the paired iPhone. Phone Link exposes no notification-forwarding API, so this
/// polls its accessibility tree. Local, Bluetooth-based fallback that works
/// independently of the cloud relay.
/// </summary>
internal sealed class PhoneLinkWatcher : IDisposable
{
    private const string PhoneLinkProcessName = "PhoneExperienceHost";
    private const string SmsTabAutomationId = "ChatNodeAutomationId";
    private const string ComposeButtonAutomationId = "NewMessageButton";
    private const string ConnectivityStatusAutomationId = "ConnectivityStatusTextBlock";
    private const int PollIntervalMs = 750;

    private static readonly PropertyCondition ListItemCondition =
        new(AutomationElement.ControlTypeProperty, ControlType.ListItem);

    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private Thread? _thread;
    private PhoneLinkState _state = PhoneLinkState.Unavailable;
    private bool _disposed;
    private AutomationElement? _window;
    private int _windowPid;
    private bool _primed;
    private int _failureCount;

    public event Action<PhoneLinkWatcher, PhoneLinkState>? StateChanged;

    public event Action<PhoneLinkWatcher, PhoneLinkMessage>? MessageReceived;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "CodeBridge-PhoneLink",
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _thread?.Join(1200);
        }
        catch (ThreadStateException)
        {
        }

        if (_thread is null || !_thread.IsAlive)
        {
            _cts.Dispose();
        }
    }

    private void Run()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var process = FindProcess();
                if (process is null)
                {
                    MarkUnavailable();
                    ResetWindow();
                    Wait(1200, token);
                    continue;
                }

                if (_window is null || _windowPid != process.Value.Id)
                {
                    ResetWindow();
                    _window = AutomationElement.FromHandle(process.Value.Handle);
                    _windowPid = process.Value.Id;
                    _primed = false;
                    _failureCount = 0;
                }

                if (_window is null)
                {
                    MarkUnavailable();
                    Wait(1200, token);
                    continue;
                }

                if (!IsPhoneConnected(_window))
                {
                    MarkUnavailable();
                    ResetWindow();
                    Wait(1000, token);
                    continue;
                }

                EnsureSmsTab(_window);

                if (!_primed)
                {
                    _seen.Clear();
                    WaitForConversationList(_window, token);
                    Wait(900, token);
                    foreach (var preview in ReadPreviews(_window))
                    {
                        _seen.Add(MakeKey(preview.Sender, preview.Preview));
                    }

                    _primed = true;
                    _failureCount = 0;
                    MarkAttached();
                }
                else
                {
                    foreach (var preview in ReadPreviews(_window))
                    {
                        var key = MakeKey(preview.Sender, preview.Preview);
                        if (!_seen.Add(key))
                        {
                            continue;
                        }

                        var code = CodeParser.Extract(preview.Preview);
                        if (code is not null)
                        {
                            MessageReceived?.Invoke(
                                this,
                                new PhoneLinkMessage(preview.Sender, preview.Preview, code));
                        }
                    }
                }

                Wait(PollIntervalMs, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _failureCount++;
                if (_failureCount == 1 || _failureCount % 30 == 0)
                {
                    Log.Warn($"读取电脑“手机连接”失败：{ex.GetType().Name}");
                }

                ResetWindow();
                if (_failureCount >= 3)
                {
                    MarkUnavailable();
                }

                Wait(1000, token);
            }
        }
    }

    private static (int Id, IntPtr Handle)? FindProcess()
    {
        foreach (var process in Process.GetProcessesByName(PhoneLinkProcessName))
        {
            try
            {
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    return (process.Id, process.MainWindowHandle);
                }
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                process.Dispose();
            }
        }

        return null;
    }

    private static bool IsPhoneConnected(AutomationElement window)
    {
        try
        {
            var status = window.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, ConnectivityStatusAutomationId));
            var text = status?.Current.Name;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            return !(text.Contains("未连接", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("not connected", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("disconnected", StringComparison.OrdinalIgnoreCase));
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    private static void EnsureSmsTab(AutomationElement window)
    {
        var tab = window.FindFirst(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, SmsTabAutomationId));
        if (tab is null)
        {
            return;
        }

        if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern))
        {
            var selection = (SelectionItemPattern)pattern;
            if (!selection.Current.IsSelected)
            {
                selection.Select();
            }
        }
    }

    private static void WaitForConversationList(AutomationElement window, CancellationToken token)
    {
        var deadline = Environment.TickCount64 + 3500;
        while (Environment.TickCount64 < deadline && !token.IsCancellationRequested)
        {
            try
            {
                var composeButton = window.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, ComposeButtonAutomationId));
                if (composeButton is not null)
                {
                    return;
                }
            }
            catch (ElementNotAvailableException)
            {
                return;
            }

            if (token.WaitHandle.WaitOne(200))
            {
                return;
            }
        }
    }

    private static List<(string Sender, string Preview)> ReadPreviews(AutomationElement window)
    {
        var result = new List<(string Sender, string Preview)>();
        var items = window.FindAll(TreeScope.Descendants, ListItemCondition);
        foreach (AutomationElement item in items)
        {
            string name;
            try
            {
                name = item.Current.Name;
            }
            catch (ElementNotAvailableException)
            {
                continue;
            }

            if (PhoneLinkPreviewParser.TryParseConversation(name, out var sender, out var preview))
            {
                result.Add((sender, preview));
            }
        }

        return result;
    }

    private static string MakeKey(string sender, string preview) => sender + "\u001F" + preview;

    private void MarkAttached()
    {
        if (_state == PhoneLinkState.Attached)
        {
            return;
        }

        _state = PhoneLinkState.Attached;
        StateChanged?.Invoke(this, _state);
    }

    private void MarkUnavailable()
    {
        if (_state == PhoneLinkState.Unavailable)
        {
            return;
        }

        _state = PhoneLinkState.Unavailable;
        StateChanged?.Invoke(this, _state);
    }

    private void ResetWindow()
    {
        _window = null;
        _windowPid = 0;
        _primed = false;
        _seen.Clear();
    }

    private void Wait(int milliseconds, CancellationToken token)
    {
        if (milliseconds <= 0)
        {
            return;
        }

        token.WaitHandle.WaitOne(milliseconds);
    }
}
