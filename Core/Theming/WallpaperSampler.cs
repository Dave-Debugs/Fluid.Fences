using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopFences.Core.Theming
{
    public enum WallpaperSource
    {
        None,
        StaticFile,
        DesktopLayer,
        ScreenCapture
    }

    public sealed record WallpaperSample(byte[] Bgra, int Width, int Height, WallpaperSource Source);

    public static partial class WallpaperSampler
    {
        private const int SPI_GETDESKWALLPAPER = 0x0073;
        private const int COLORONCOLOR = 3;

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SystemParametersInfo(int uAction, int uParam, [Out] char[] lpvParam, int fuWinIni);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true, EntryPoint = "FindWindowW")]
        private static partial IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true, EntryPoint = "FindWindowExW")]
        private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

        [LibraryImport("user32.dll")]
        private static partial IntPtr GetDesktopWindow();

        [LibraryImport("user32.dll")]
        private static partial IntPtr GetDC(IntPtr hWnd);

        [LibraryImport("user32.dll")]
        private static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [LibraryImport("gdi32.dll")]
        private static partial IntPtr CreateCompatibleDC(IntPtr hdc);

        [LibraryImport("gdi32.dll")]
        private static partial IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);

        [LibraryImport("gdi32.dll")]
        private static partial IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DeleteObject(IntPtr obj);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DeleteDC(IntPtr hdc);

        [LibraryImport("gdi32.dll")]
        private static partial int SetStretchBltMode(IntPtr hdc, int mode);

        [LibraryImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
                                               IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

        [LibraryImport("user32.dll", SetLastError = true, EntryPoint = "SendMessageTimeoutW")]
        private static partial IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
                                                         uint flags, uint timeout, out IntPtr result);

        private const uint SRCCOPY = 0x00CC0020;

        public static WallpaperSample? CaptureSingle(bool allowScreenCapture = false, uint? monitorIndex = null, Rect? region = null)
            => Capture(allowScreenCapture, monitorIndex, region);

        public static WallpaperSample? Capture(bool allowScreenCapture = false, uint? monitorIndex = null, Rect? region = null)
        {
            var fromFile = TryStaticFile(monitorIndex);
            if (fromFile is not null) return fromFile;

            var fromDesktop = TryDesktopLayer();
            if (fromDesktop is not null) return fromDesktop;

            if (allowScreenCapture)
            {
                var fromScreen = TryScreenCapture(region);
                if (fromScreen is not null) return fromScreen;
            }

            return null;
        }

        private static byte[] DownsampleFrameBgra(byte[] bgra, int width, int height, out int sampledWidth, out int sampledHeight)
        {
            const int MaxSamples = 8_192;
            int totalPixels = width * height;
            if (totalPixels <= MaxSamples)
            {
                sampledWidth = width;
                sampledHeight = height;
                return bgra;
            }

            int step = Math.Max(1, (int)Math.Sqrt(totalPixels / (double)MaxSamples));
            sampledWidth = (width + step - 1) / step;
            sampledHeight = (height + step - 1) / step;
            var compact = new byte[sampledWidth * sampledHeight * 4];

            int dst = 0;
            for (int y = 0; y < height; y += step)
            {
                int srcRow = y * width * 4;
                for (int x = 0; x < width; x += step)
                {
                    int src = srcRow + x * 4;
                    if (src + 3 < bgra.Length && dst + 3 < compact.Length)
                    {
                        compact[dst++] = bgra[src];
                        compact[dst++] = bgra[src + 1];
                        compact[dst++] = bgra[src + 2];
                        compact[dst++] = bgra[src + 3];
                    }
                    else
                    {
                        dst += 4;
                    }
                }
            }
            return compact;
        }

        public static async Task<WallpaperSample?> CaptureManyAsync(
            int frames = 5,
            int delayMs = 300,
            Rect? region = null,
            bool allowScreenCapture = true,
            uint? monitorIndex = null,
            CancellationToken cancellationToken = default)
        {
            frames = Math.Clamp(frames, 1, 12);

            byte[]? pooled = null;
            int offset = 0;
            int frameBytes = 0;
            int width = 0, height = 0;
            WallpaperSource source = WallpaperSource.None;

            for (int i = 0; i < frames; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var frame = await Task.Run(() => Capture(allowScreenCapture, monitorIndex, region), cancellationToken)
                                      .ConfigureAwait(false);
                if (frame is null) continue;

                if (frame.Source == WallpaperSource.StaticFile) return frame;

                byte[] compact = DownsampleFrameBgra(frame.Bgra, frame.Width, frame.Height, out int w, out int h);
                if (pooled is null)
                {
                    width = w;
                    height = h;
                    frameBytes = compact.Length;
                    source = frame.Source;
                    pooled = new byte[frames * frameBytes];
                }
                if (w != width || h != height || compact.Length != frameBytes) continue;

                Buffer.BlockCopy(compact, 0, pooled, offset, frameBytes);
                offset += frameBytes;

                if (i < frames - 1)
                    await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }

            if (pooled is null || offset == 0 || width == 0) return null;

            byte[] finalBytes = offset == pooled.Length ? pooled : pooled[..offset];
            int pooledHeight = offset / 4 / width;
            ThemeLog.Info("WallpaperSampler",
                $"pooled {offset / frameBytes} frame(s) from {source}");

            return new WallpaperSample(finalBytes, width, pooledHeight, source);
        }

        private static WallpaperSample? TryScreenCapture(Rect? region = null)
        {
            IntPtr screenDc = IntPtr.Zero, memoryDc = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return null;

                int srcX, srcY, srcW, srcH;
                if (region is Rect r && r.Width >= 1 && r.Height >= 1)
                {
                    srcX = (int)r.X; srcY = (int)r.Y;
                    srcW = (int)r.Width; srcH = (int)r.Height;
                }
                else
                {
                    var primary = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
                    srcX = primary?.X ?? 0;
                    srcY = primary?.Y ?? 0;
                    srcW = primary?.Width ?? (int)SystemParameters.PrimaryScreenWidth;
                    srcH = primary?.Height ?? (int)SystemParameters.PrimaryScreenHeight;
                }
                if (srcW <= 0 || srcH <= 0) return null;

                int captureW = Math.Min(srcW, 640);
                int captureH = Math.Max(1, (int)(srcH * (captureW / (double)srcW)));

                memoryDc = CreateCompatibleDC(screenDc);
                if (memoryDc == IntPtr.Zero) return null;

                bitmap = CreateCompatibleBitmap(screenDc, captureW, captureH);
                if (bitmap == IntPtr.Zero) return null;

                previous = SelectObject(memoryDc, bitmap);

                _ = SetStretchBltMode(memoryDc, COLORONCOLOR);

                if (!StretchBlt(memoryDc, 0, 0, captureW, captureH,
                                screenDc, srcX, srcY, srcW, srcH, SRCCOPY))
                    return null;

                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    bitmap, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();

                var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                converted.Freeze();

                int stride = converted.PixelWidth * 4;
                var pixels = new byte[converted.PixelHeight * stride];
                converted.CopyPixels(pixels, stride, 0);

                MaskExcludedWindow(pixels, captureW, captureH, stride, srcX, srcY, srcW, srcH);

                if (IsEffectivelyBlank(pixels)) return null;

                return new WallpaperSample(pixels, converted.PixelWidth, converted.PixelHeight,
                                           WallpaperSource.ScreenCapture);
            }
            catch (Exception ex)
            {
                ThemeLog.Warn("WallpaperSampler", $"Screen capture route failed: {ex.Message}");
                return null;
            }
            finally
            {
                if (previous != IntPtr.Zero) _ = SelectObject(memoryDc, previous);
                if (bitmap != IntPtr.Zero) _ = DeleteObject(bitmap);
                if (memoryDc != IntPtr.Zero) _ = DeleteDC(memoryDc);
                if (screenDc != IntPtr.Zero) _ = ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID,
                              [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

            [return: MarshalAs(UnmanagedType.LPWStr)]
            string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID);

            [return: MarshalAs(UnmanagedType.LPWStr)]
            string GetMonitorDevicePathAt(uint monitorIndex);

            uint GetMonitorDevicePathCount();
        }

        [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
        private class DesktopWallpaperClass { }

        public static string? GetWallpaperPathForMonitor(uint monitorIndex)
        {
            object? com = null;
            try
            {
                com = new DesktopWallpaperClass();
                if (com is not IDesktopWallpaper wallpaper) return null;

                uint count = wallpaper.GetMonitorDevicePathCount();
                if (count == 0 || monitorIndex >= count) return null;

                string monitorId = wallpaper.GetMonitorDevicePathAt(monitorIndex);
                if (string.IsNullOrWhiteSpace(monitorId)) return null;

                string path = wallpaper.GetWallpaper(monitorId);
                return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : path;
            }
            catch (Exception ex)
            {
                ThemeLog.Warn("WallpaperSampler", $"Per-monitor wallpaper unavailable: {ex.Message}");
                return null;
            }
            finally
            {
                if (com is not null && Marshal.IsComObject(com))
                {
                    try { Marshal.ReleaseComObject(com); } catch { }
                }
            }
        }

        public static uint GetMonitorCount()
        {
            object? com = null;
            try
            {
                com = new DesktopWallpaperClass();
                return com is IDesktopWallpaper w ? w.GetMonitorDevicePathCount() : 0;
            }
            catch { return 0; }
            finally
            {
                if (com is not null && Marshal.IsComObject(com))
                {
                    try { Marshal.ReleaseComObject(com); } catch { }
                }
            }
        }

        private static WallpaperSample? TryStaticFile(uint? monitorIndex = null)
        {
            try
            {
                string? path = null;

                if (monitorIndex is uint index) path = GetWallpaperPathForMonitor(index);

                if (string.IsNullOrWhiteSpace(path))
                {
                    char[] buffer = ArrayPool<char>.Shared.Rent(520);
                    try
                    {
                        if (!SystemParametersInfo(SPI_GETDESKWALLPAPER, 520, buffer, 0))
                            return null;

                        int end = buffer.AsSpan(0, 520).IndexOf('\0');
                        path = new string(buffer, 0, end < 0 ? 520 : end);
                    }
                    finally
                    {
                        ArrayPool<char>.Shared.Return(buffer);
                    }
                }

                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = fs;
                bitmap.DecodePixelWidth = 320;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();

                var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                converted.Freeze();

                int stride = converted.PixelWidth * 4;
                var pixels = new byte[converted.PixelHeight * stride];
                converted.CopyPixels(pixels, stride, 0);

                return new WallpaperSample(pixels, converted.PixelWidth, converted.PixelHeight,
                                           WallpaperSource.StaticFile);
            }
            catch (Exception ex)
            {
                ThemeLog.Warn("WallpaperSampler", $"Static file route failed: {ex.Message}");
                return null;
            }
        }

        private static WallpaperSample? TryDesktopLayer()
        {
            IntPtr source = FindWallpaperWindow();
            IntPtr hdcSource = IntPtr.Zero, hdcMemory = IntPtr.Zero, hBitmap = IntPtr.Zero, oldObject = IntPtr.Zero;

            try
            {
                if (!GetWindowRect(source, out RECT rect)) return null;

                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                if (width <= 0 || height <= 0) return null;

                int captureW = Math.Min(width, 640);
                int captureH = Math.Max(1, (int)(height * (captureW / (double)width)));

                hdcSource = GetDC(source);
                if (hdcSource == IntPtr.Zero) return null;

                hdcMemory = CreateCompatibleDC(hdcSource);
                if (hdcMemory == IntPtr.Zero) return null;

                hBitmap = CreateCompatibleBitmap(hdcSource, captureW, captureH);
                if (hBitmap == IntPtr.Zero) return null;

                oldObject = SelectObject(hdcMemory, hBitmap);

                _ = SetStretchBltMode(hdcMemory, COLORONCOLOR);

                if (!StretchBlt(hdcMemory, 0, 0, captureW, captureH, hdcSource, 0, 0, width, height, SRCCOPY))
                    return null;

                var bmpSource = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bmpSource.Freeze();

                var converted = new FormatConvertedBitmap(bmpSource, PixelFormats.Bgra32, null, 0);
                converted.Freeze();

                int stride = converted.PixelWidth * 4;
                var pixels = new byte[converted.PixelHeight * stride];
                converted.CopyPixels(pixels, stride, 0);

                if (IsEffectivelyBlank(pixels))
                {
                    ThemeLog.Warn("WallpaperSampler", "Desktop layer blitted blank; live renderer likely bypasses GDI.");
                    return null;
                }

                return new WallpaperSample(pixels, converted.PixelWidth, converted.PixelHeight,
                                           WallpaperSource.DesktopLayer);
            }
            catch (Exception ex)
            {
                ThemeLog.Warn("WallpaperSampler", $"Desktop layer route failed: {ex.Message}");
                return null;
            }
            finally
            {
                if (oldObject != IntPtr.Zero) _ = SelectObject(hdcMemory, oldObject);
                if (hBitmap != IntPtr.Zero) _ = DeleteObject(hBitmap);
                if (hdcMemory != IntPtr.Zero) _ = DeleteDC(hdcMemory);
                if (hdcSource != IntPtr.Zero) _ = ReleaseDC(source, hdcSource);
            }
        }

        private static IntPtr FindWallpaperWindow()
        {
            try
            {
                IntPtr progman = FindWindow("Progman", null);
                if (progman != IntPtr.Zero)
                {
                    _ = SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);

                    IntPtr worker = IntPtr.Zero;
                    IntPtr candidate = IntPtr.Zero;
                    while ((candidate = FindWindowEx(IntPtr.Zero, candidate, "WorkerW", null)) != IntPtr.Zero)
                    {
                        if (FindWindowEx(candidate, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero)
                            worker = candidate;
                    }
                    if (worker != IntPtr.Zero) return worker;

                    return progman;
                }
            }
            catch (Exception ex) { ThemeLog.Warn("WallpaperSampler", $"WorkerW lookup failed: {ex.Message}"); }

            return GetDesktopWindow();
        }

        private static bool IsEffectivelyBlank(byte[] bgra)
        {
            if (bgra.Length < 64) return true;

            byte minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
            for (int i = 0; i + 3 < bgra.Length; i += 4 * 37)
            {
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                if (r < minR) minR = r; if (r > maxR) maxR = r;
                if (g < minG) minG = g; if (g > maxG) maxG = g;
                if (b < minB) minB = b; if (b > maxB) maxB = b;
            }
            return (maxR - minR) < 6 && (maxG - minG) < 6 && (maxB - minB) < 6;
        }

        private static nint _excludedWindowHandle;

        internal static IntPtr ExcludedWindowHandle
        {
            get => Volatile.Read(ref _excludedWindowHandle);
            set => Volatile.Write(ref _excludedWindowHandle, value);
        }

        internal static void ClearExcludedWindowHandleIfMatches(IntPtr hwnd)
        {
            Interlocked.CompareExchange(ref _excludedWindowHandle, 0, hwnd);
        }

        private static void MaskExcludedWindow(byte[] pixels, int captureW, int captureH, int stride,
                                                int srcX, int srcY, int srcW, int srcH)
        {
            IntPtr hwnd = ExcludedWindowHandle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT exRect)) return;

            int exLeft = Math.Clamp((int)((exRect.Left - srcX) * (captureW / (double)srcW)), 0, captureW);
            int exRight = Math.Clamp((int)((exRect.Right - srcX) * (captureW / (double)srcW)), 0, captureW);
            int exTop = Math.Clamp((int)((exRect.Top - srcY) * (captureH / (double)srcH)), 0, captureH);
            int exBottom = Math.Clamp((int)((exRect.Bottom - srcY) * (captureH / (double)srcH)), 0, captureH);
            int exArea = Math.Max(0, exRight - exLeft) * Math.Max(0, exBottom - exTop);

            if (exArea > 0 && exArea < (captureW * captureH * 9 / 10))
            {
                for (int y = exTop; y < exBottom; y++)
                {
                    int rowOffset = y * stride;
                    for (int x = exLeft; x < exRight; x++)
                    {
                        pixels[rowOffset + x * 4 + 3] = 0;
                    }
                }
            }
        }

        public static Color? AverageColorFromSample(WallpaperSample sample)
        {
            if (sample is null) return null;

            double r = 0, g = 0, b = 0;
            int n = 0;
            for (int i = 0; i + 3 < sample.Bgra.Length; i += 4)
            {
                if (sample.Bgra[i + 3] < 8) continue;
                r += ColorSpace.ToLinear(sample.Bgra[i + 2]);
                g += ColorSpace.ToLinear(sample.Bgra[i + 1]);
                b += ColorSpace.ToLinear(sample.Bgra[i]);
                n++;
            }
            if (n == 0) return null;

            return Color.FromRgb(
                (byte)Math.Round(Math.Clamp(ColorSpace.ToSrgb(r / n) * 255, 0, 255)),
                (byte)Math.Round(Math.Clamp(ColorSpace.ToSrgb(g / n) * 255, 0, 255)),
                (byte)Math.Round(Math.Clamp(ColorSpace.ToSrgb(b / n) * 255, 0, 255)));
        }
    }
}
