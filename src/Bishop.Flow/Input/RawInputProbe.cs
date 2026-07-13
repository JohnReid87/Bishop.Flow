using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Serilog;

namespace Bishop.Flow.Input;

/// <summary>
/// #173 spike: throwaway Raw Input (<c>WM_INPUT</c>) characterization. Card #172 proved MB4 under
/// firmware rebinding never reaches the low-level keyboard hook (<c>WH_KEYBOARD_LL</c>), so this probe
/// listens one layer lower — registering for the keyboard, mouse, and Consumer Control HID collections
/// and logging every raw report — to identify the usage page / usage the mouse actually emits.
/// </summary>
/// <remarks>
/// Creates a hidden message-only window so it can receive <c>WM_INPUT</c> without stealing focus, and
/// registers with <c>RIDEV_INPUTSINK</c> so reports arrive even though the tray app is never in the
/// foreground. Entirely temporary — reverted together with the #172 instrumentation once MB4 is
/// characterized. No permanent Raw Input capability is intended.
/// </remarks>
[ExcludeFromCodeCoverage]
internal sealed class RawInputProbe : IDisposable
{
    private const int WM_INPUT = 0x00FF;

    // HWND_MESSAGE — parenting an HwndSource to it yields a message-only window (receives messages,
    // never shown, never focusable).
    private static readonly IntPtr HwndMessage = new(-3);

    // RAWINPUTDEVICE.dwFlags: receive input even when the target window is not in the foreground. The
    // only way a background tray app sees these reports at all.
    private const int RIDEV_INPUTSINK = 0x00000100;

    // RAWINPUTDEVICE.dwFlags: stop receiving reports for the collection (hwndTarget must be zero).
    private const int RIDEV_REMOVE = 0x00000001;

    // HID usage pages / usages for the top-level collections a remapped mouse button could emit on.
    private const ushort UsagePageGenericDesktop = 0x01;
    private const ushort UsagePageConsumer = 0x0C;
    private const ushort UsageKeyboard = 0x06;
    private const ushort UsageMouse = 0x02;
    private const ushort UsageConsumerControl = 0x01;

    // GetRawInputData command: fetch the full RAWINPUT payload (header + device data).
    private const uint RID_INPUT = 0x10000003;

    private const uint RIM_TYPEMOUSE = 0;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const uint RIM_TYPEHID = 2;

    private HwndSource? _source;
    private bool _disposed;

    /// <summary>
    /// Creates the message-only window and registers the keyboard / mouse / Consumer Control
    /// collections for raw input. Must be called on a thread with a running message pump (the WPF UI
    /// thread) so the <c>WM_INPUT</c> messages are dispatched.
    /// </summary>
    /// <exception cref="Win32Exception">Device registration failed.</exception>
    public void Install()
    {
        if (_source is not null)
        {
            return;
        }

        var parameters = new HwndSourceParameters("Bishop.Flow RawInput Probe")
        {
            ParentWindow = HwndMessage,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        RAWINPUTDEVICE[] devices =
        [
            Device(UsagePageGenericDesktop, UsageKeyboard, RIDEV_INPUTSINK, _source.Handle),
            Device(UsagePageGenericDesktop, UsageMouse, RIDEV_INPUTSINK, _source.Handle),
            Device(UsagePageConsumer, UsageConsumerControl, RIDEV_INPUTSINK, _source.Handle),
        ];

        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        Log.Information("RawInput probe installed (keyboard + mouse + consumer-control, INPUTSINK)");
    }

    private static RAWINPUTDEVICE Device(ushort usagePage, ushort usage, int flags, IntPtr target) => new()
    {
        usUsagePage = usagePage,
        usUsage = usage,
        dwFlags = (uint)flags,
        hwndTarget = target,
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT)
        {
            LogRawInput(lParam);
        }

        return IntPtr.Zero;
    }

    private static void LogRawInput(IntPtr hRawInput)
    {
        uint size = 0;
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0)
        {
            return;
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, headerSize) != size)
            {
                return;
            }

            RAWINPUTHEADER header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            IntPtr dataPtr = buffer + (int)headerSize;

            switch (header.dwType)
            {
                case RIM_TYPEKEYBOARD:
                    RAWKEYBOARD kb = Marshal.PtrToStructure<RAWKEYBOARD>(dataPtr);
                    Log.Information(
                        "RawInput KEYBOARD vk=0x{Vk:X2} make=0x{Make:X2} flags=0x{Flags:X} msg=0x{Msg:X} extra=0x{Extra:X} device=0x{Device:X}",
                        kb.VKey, kb.MakeCode, kb.Flags, kb.Message, kb.ExtraInformation, header.hDevice.ToInt64());
                    break;

                case RIM_TYPEMOUSE:
                    RAWMOUSE mouse = Marshal.PtrToStructure<RAWMOUSE>(dataPtr);
                    Log.Information(
                        "RawInput MOUSE flags=0x{Flags:X} buttons=0x{Buttons:X} rawButtons=0x{RawButtons:X} device=0x{Device:X}",
                        mouse.usFlags, mouse.ulButtons, mouse.ulRawButtons, header.hDevice.ToInt64());
                    break;

                case RIM_TYPEHID:
                    RAWHID hid = Marshal.PtrToStructure<RAWHID>(dataPtr);
                    string bytes = HidBytesToHex(dataPtr + Marshal.SizeOf<RAWHID>(), hid.dwSizeHid, hid.dwCount);
                    Log.Information(
                        "RawInput HID sizeHid={SizeHid} count={Count} bytes=[{Bytes}] device=0x{Device:X}",
                        hid.dwSizeHid, hid.dwCount, bytes, header.hDevice.ToInt64());
                    break;

                default:
                    Log.Information("RawInput UNKNOWN type={Type} device=0x{Device:X}", header.dwType, header.hDevice.ToInt64());
                    break;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // Hex-dumps the HID report bytes (dwCount reports of dwSizeHid bytes each) so the exact usage bytes
    // the mouse emits are readable in the log.
    private static string HidBytesToHex(IntPtr firstByte, uint sizeHid, uint count)
    {
        int total = (int)(sizeHid * count);
        if (total <= 0)
        {
            return string.Empty;
        }

        byte[] raw = new byte[total];
        Marshal.Copy(firstByte, raw, 0, total);
        return Convert.ToHexString(raw);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_source is not null)
        {
            // Unregister the collections (hwndTarget must be zero for RIDEV_REMOVE) before tearing the
            // window down, so the OS stops routing WM_INPUT to a window that is about to vanish.
            RAWINPUTDEVICE[] devices =
            [
                Device(UsagePageGenericDesktop, UsageKeyboard, RIDEV_REMOVE, IntPtr.Zero),
                Device(UsagePageGenericDesktop, UsageMouse, RIDEV_REMOVE, IntPtr.Zero),
                Device(UsagePageConsumer, UsageConsumerControl, RIDEV_REMOVE, IntPtr.Zero),
            ];
            RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWMOUSE
    {
        public ushort usFlags;
        public ushort usButtonsAlign; // padding to the union DWORD boundary
        public uint ulButtons;        // low word usButtonFlags, high word usButtonData
        public uint ulRawButtons;
        public int lLastX;
        public int lLastY;
        public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWHID
    {
        public uint dwSizeHid;
        public uint dwCount;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
}
