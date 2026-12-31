using System.Runtime.InteropServices;

namespace CodeBridge.App;

internal static class Native
{
    public const int WmHotkey = 0x0312;
    public const uint ModControl = 0x0001;
    public const uint ModAlt = 0x0002;
    public const uint ModNoRepeat = 0x4000;

    public const int WmNcMouseMove = 0x00A0;
    public const int WmNcLButtonDblClk = 0x00A3;
    public const int WmNcHitTest = 0x0084;
    public const int HtClient = 1;
    public const int HtCaption = 2;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// Ask DWM for smooth rounded corners and a border colour that matches the
    /// page background. On some Windows 11 builds DWMWA_COLOR_NONE still shows
    /// a one-pixel light outline, so matching the page makes that outline
    /// invisible instead. Older Windows versions simply ignore the attributes.
    /// </summary>
    public static void ApplyWindowChrome(IntPtr hwnd, Color border)
    {
        try
        {
            const int cornerPreference = 33; // DWMWA_WINDOW_CORNER_PREFERENCE
            const int borderColorAttribute = 34; // DWMWA_BORDER_COLOR
            const int round = 2;             // DWMWCP_ROUND

            var preference = round;
            DwmSetWindowAttribute(hwnd, cornerPreference, ref preference, sizeof(int));
            var colorRef = border.R | (border.G << 8) | (border.B << 16);
            DwmSetWindowAttribute(hwnd, borderColorAttribute, ref colorRef, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    public static bool TypeUnicode(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var inputs = new List<INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            inputs.Add(new INPUT
            {
                type = 1,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = 0x0004,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero,
                    },
                },
            });
            inputs.Add(new INPUT
            {
                type = 1,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = 0x0004 | 0x0002,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero,
                    },
                },
            });
        }

        var array = inputs.ToArray();
        var sent = SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>());
        return sent == array.Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;

        [FieldOffset(0)]
        public KEYBDINPUT ki;

        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }
}
