using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace DesktopFences
{
    internal static partial class NativeMethods
    {
        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UnregisterHotKey(IntPtr hWnd, int id);

        internal enum AccentState
        {
            ACCENT_DISABLED = 0,
            ACCENT_ENABLE_GRADIENT = 1,
            ACCENT_ENABLE_TRANSPARENTGRADIENT = 2,
            ACCENT_ENABLE_BLURBEHIND = 3,
            ACCENT_ENABLE_ACRYLICBLURBEHIND = 4,
            ACCENT_INVALID_STATE = 5
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AccentPolicy
        {
            public AccentState AccentState;
            public uint AccentFlags;
            public uint GradientColor;
            public uint AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowCompositionAttributeData
        {
            public WindowCompositionAttribute Attribute;
            public IntPtr Data;
            public UIntPtr SizeOfData;
        }

        internal enum WindowCompositionAttribute { WCA_ACCENT_POLICY = 19 }
        internal enum DWMWINDOWATTRIBUTE
        {
            DWMWA_EXCLUDED_FROM_PEEK = 12,
            DWMWA_WINDOW_CORNER_PREFERENCE = 33,
            DWMWA_BORDER_COLOR = 34
        }
        internal enum DWM_WINDOW_CORNER_PREFERENCE { DWMWCP_DEFAULT = 0, DWMWCP_DONOTROUND = 1, DWMWCP_ROUND = 2, DWMWCP_ROUNDSMALL = 3 }
        internal const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);

        [LibraryImport("dwmapi.dll")]
        internal static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [LibraryImport("user32.dll")]
        internal static partial int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        internal const int GWL_STYLE = -16;
        internal const int GWL_EXSTYLE = -20;
        internal const int GWLP_HWNDPARENT = -8;
        internal const int WS_MINIMIZEBOX = 0x00020000;
        internal const int WS_MAXIMIZEBOX = 0x00010000;
        internal const int WS_EX_TOOLWINDOW = 0x00000080;
        internal const int WM_SYSCOMMAND = 0x0112;
        internal const int SC_SIZE = 0xF000;
        internal const int SC_MINIMIZE = 0xF020;
        internal const int HWND_TOP = 0;
        internal const int HWND_BOTTOM = 1;
        internal const uint SWP_NOSIZE = 0x0001;
        internal const uint SWP_NOMOVE = 0x0002;
        internal const uint SWP_NOZORDER = 0x0004;
        internal const uint SWP_NOACTIVATE = 0x0010;
        internal const uint SWP_FRAMECHANGED = 0x0020;
        internal const uint SWP_SHOWWINDOW = 0x0040;
        internal const int WM_WINDOWPOSCHANGING = 0x0046;
        internal const int WM_SETTINGCHANGE = 0x001A;
        internal const int SPI_SETDESKWALLPAPER = 0x0014;
        internal const uint GW_HWNDPREV = 3;
        internal const uint GA_ROOT = 2;
        internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        internal const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        public static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);
        }

        [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static partial IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);

        [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static partial IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        public static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8
                ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
                : new IntPtr(SetWindowLong32(hWnd, nIndex, unchecked((int)(nint)dwNewLong)));
        }

        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static partial int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static partial IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
        internal static partial IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ReleaseCapture();

        [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        internal static partial IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        internal static partial IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

        [LibraryImport("user32.dll", SetLastError = true)]
        internal static partial IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [LibraryImport("user32.dll")]
        internal static partial IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsWindow(IntPtr hWnd);

        [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        internal static partial uint RegisterWindowMessage(string lpString);

        [LibraryImport("user32.dll")]
        internal static unsafe partial IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, int, uint, uint, void> pfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UnhookWinEvent(IntPtr hWinEventHook);

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [GeneratedComInterface, Guid("bcc18b79-ba16-442f-80c4-8a59c30d463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal partial interface IShellItemImageFactory { void GetImage(NativeSize size, int flags, out IntPtr phbm); }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeSize { public int Width; public int Height; }

        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, in Guid riid, out IShellItemImageFactory ppv);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

        [LibraryImport("shell32.dll", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int SHDefExtractIcon(string pszIconFile, int iIndex, uint uFlags, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIconSize);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SHFILEOPSTRUCT64
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }

        [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
        private static partial int SHFileOperation32(ref SHFILEOPSTRUCT32 FileOp);

        [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
        private static partial int SHFileOperation64(ref SHFILEOPSTRUCT64 FileOp);

        private static string EnsureDoubleNullTerminated(string value) =>
            value.EndsWith("\0\0", StringComparison.Ordinal) ? value : value.TrimEnd('\0') + "\0\0";

        internal static int PerformFileOperation(IntPtr hwnd, uint wFunc, string? pFrom, string? pTo, ushort fFlags)
            => PerformFileOperation(hwnd, wFunc, pFrom, pTo, fFlags, out _);

        internal static int PerformFileOperation(IntPtr hwnd, uint wFunc, string? pFrom, string? pTo, ushort fFlags, out bool aborted)
        {
            aborted = false;
            IntPtr pFromPtr = IntPtr.Zero;
            IntPtr pToPtr = IntPtr.Zero;
            try
            {
                if (pFrom != null) pFromPtr = Marshal.StringToHGlobalUni(EnsureDoubleNullTerminated(pFrom));
                if (pTo != null) pToPtr = Marshal.StringToHGlobalUni(EnsureDoubleNullTerminated(pTo));

                if (IntPtr.Size == 4)
                {
                    var shf = new SHFILEOPSTRUCT32
                    {
                        hwnd = hwnd,
                        wFunc = wFunc,
                        pFrom = pFromPtr,
                        pTo = pToPtr,
                        fFlags = fFlags
                    };
                    int res = SHFileOperation32(ref shf);
                    aborted = shf.fAnyOperationsAborted != 0;
                    return res;
                }
                else
                {
                    var shf = new SHFILEOPSTRUCT64
                    {
                        hwnd = hwnd,
                        wFunc = wFunc,
                        pFrom = pFromPtr,
                        pTo = pToPtr,
                        fFlags = fFlags
                    };
                    int res = SHFileOperation64(ref shf);
                    aborted = shf.fAnyOperationsAborted != 0;
                    return res;
                }
            }
            finally
            {
                if (pFromPtr != IntPtr.Zero) Marshal.FreeHGlobal(pFromPtr);
                if (pToPtr != IntPtr.Zero) Marshal.FreeHGlobal(pToPtr);
            }
        }
    }
}
