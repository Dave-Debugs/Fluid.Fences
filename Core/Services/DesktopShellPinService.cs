using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DesktopFences.Core.Services
{
    internal static unsafe class DesktopShellPinService
    {
        private static IntPtr _winEventHook;
        private static Action<IntPtr>? _onDesktopForeground;

        internal static long ComputeNonMinimizableStyle(long style) =>
            style & ~(long)(NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_MAXIMIZEBOX);

        internal static bool IsMinimizeSysCommand(IntPtr wParam) =>
            (((nint)wParam) & 0xFFF0) == NativeMethods.SC_MINIMIZE;

        internal static IntPtr FindDesktopShellHost()
        {
            IntPtr progman = NativeMethods.FindWindow("Progman", null);
            if (progman != IntPtr.Zero &&
                NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                return progman;
            }

            // Wallpaper slideshows and Win11 24H2 reparent SHELLDLL_DefView under a sibling WorkerW instead of Progman.
            IntPtr workerW = IntPtr.Zero;
            while ((workerW = NativeMethods.FindWindowEx(IntPtr.Zero, workerW, "WorkerW", null)) != IntPtr.Zero)
            {
                if (NativeMethods.FindWindowEx(workerW, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                {
                    return workerW;
                }
            }

            return progman;
        }

        internal static bool IsDesktopShellWindow(IntPtr hwnd, IntPtr desktopHost)
        {
            if (hwnd == IntPtr.Zero || desktopHost == IntPtr.Zero) return false;
            return hwnd == desktopHost || NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) == desktopHost;
        }

        internal static IntPtr? SelectInsertAfterAboveDesktop(
            IntPtr targetHwnd,
            IntPtr desktopHost,
            Func<IntPtr, IntPtr> getPrevWindow,
            Func<IntPtr, bool> isOwnFence,
            int maxWalk = 512)
        {
            if (targetHwnd == IntPtr.Zero || desktopHost == IntPtr.Zero) return null;

            HashSet<IntPtr>? visited = null;
            IntPtr cursor = desktopHost;
            for (int i = 0; i < maxWalk; i++)
            {
                IntPtr prev = getPrevWindow(cursor);
                if (prev == IntPtr.Zero || prev == desktopHost) break;
                if (prev == targetHwnd) return null;

                visited ??= [desktopHost];
                if (!visited.Add(prev)) break;
                cursor = prev;
            }

            visited = null;
            cursor = desktopHost;
            for (int i = 0; i < maxWalk; i++)
            {
                IntPtr prev = getPrevWindow(cursor);
                if (prev == IntPtr.Zero || prev == desktopHost)
                {
                    return new IntPtr(NativeMethods.HWND_TOP);
                }

                visited ??= [desktopHost];
                if (!visited.Add(prev))
                {
                    return new IntPtr(NativeMethods.HWND_TOP);
                }

                if (!isOwnFence(prev))
                {
                    return prev;
                }

                cursor = prev;
            }

            return new IntPtr(NativeMethods.HWND_TOP);
        }

        internal static void PinWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;

            long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
            long cleanedStyle = ComputeNonMinimizableStyle(style);
            if (cleanedStyle != style)
            {
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, new IntPtr(cleanedStyle));
            }

            // Keep Aero Peek (Win+,) from turning pinned fences into hollow glass outlines.
            int excludeFromPeek = 1;
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                (int)NativeMethods.DWMWINDOWATTRIBUTE.DWMWA_EXCLUDED_FROM_PEEK,
                ref excludeFromPeek,
                sizeof(int));

            // Owning the fence to the desktop host keeps it visible across Win+D without forcing Topmost over normal apps.
            IntPtr desktopHost = FindDesktopShellHost();
            if (desktopHost != IntPtr.Zero && desktopHost != hwnd)
            {
                IntPtr currentOwner = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT);
                if (currentOwner != desktopHost)
                {
                    NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT, desktopHost);
                }
            }
        }

        internal static void EnsureAboveDesktopHost(IntPtr hwnd, IntPtr desktopHost, IReadOnlySet<IntPtr> fenceHwnds)
        {
            if (hwnd == IntPtr.Zero || desktopHost == IntPtr.Zero || !NativeMethods.IsWindow(desktopHost)) return;

            IntPtr currentOwner = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT);
            if (currentOwner != desktopHost)
            {
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT, desktopHost);
            }

            IntPtr? insertAfter = SelectInsertAfterAboveDesktop(
                hwnd,
                desktopHost,
                static h => NativeMethods.GetWindow(h, NativeMethods.GW_HWNDPREV),
                fenceHwnds.Contains);

            if (insertAfter.HasValue)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    insertAfter.Value,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
        }

        internal static void StartMonitoring(Action<IntPtr> onDesktopForeground)
        {
            StopMonitoring();
            _onDesktopForeground = onDesktopForeground;
            _winEventHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                &OnWinEvent,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        internal static void StopMonitoring()
        {
            _onDesktopForeground = null;
            if (_winEventHook != IntPtr.Zero)
            {
                _ = NativeMethods.UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static void OnWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint idEventThread,
            uint dwmsEventTime)
        {
            try
            {
                if (eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND || hwnd == IntPtr.Zero) return;

                IntPtr desktopHost = FindDesktopShellHost();
                if (IsDesktopShellWindow(hwnd, desktopHost))
                {
                    _onDesktopForeground?.Invoke(desktopHost);
                }
            }
            catch
            {
            }
        }
    }
}
