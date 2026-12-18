using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PassionRemote
{
    internal class MonitorDescriptor
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public Rectangle Bounds { get; set; }
        public bool IsPrimary { get; set; }
    }

    internal class CapturedTile
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public byte[] JpegBytes { get; set; }
    }

    internal class EncodedScreenUpdate
    {
        public bool IsFullFrame { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public byte MonitorIndex { get; set; }
        public byte[] FullJpeg { get; set; }
        public List<CapturedTile> Tiles { get; set; }
    }

    internal class ScreenCaptureEngine : IDisposable
    {
        private const int GridCols = 8;
        private const int GridRows = 6;

        private Bitmap _rawBitmap;
        private Bitmap _scaledBitmap;
        private byte[] _pixelBuffer;
        private ulong[] _prevHashes;
        private int _lastW;
        private int _lastH;
        private int _lastMonitorIdx = -1;

        private readonly ImageCodecInfo _jpegCodec;

        public ScreenCaptureEngine()
        {
            foreach (var codec in ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID == ImageFormat.Jpeg.Guid)
                {
                    _jpegCodec = codec;
                    break;
                }
            }
        }

        public static List<MonitorDescriptor> GetMonitors()
        {
            var list = new List<MonitorDescriptor>();
            var screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                list.Add(new MonitorDescriptor
                {
                    Index = i,
                    Name = (sc.Primary ? "Màn hình chính " : "Màn hình ") + (i + 1) + " (" + sc.Bounds.Width + "x" + sc.Bounds.Height + ")",
                    Bounds = sc.Bounds,
                    IsPrimary = sc.Primary
                });
            }
            if (screens.Length > 1)
            {
                int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
                int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
                int vw = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
                int vh = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
                list.Add(new MonitorDescriptor
                {
                    Index = screens.Length,
                    Name = "Tất cả màn hình (" + vw + "x" + vh + ")",
                    Bounds = new Rectangle(vx, vy, vw, vh),
                    IsPrimary = false
                });
            }
            return list;
        }

        public static Rectangle GetMonitorBounds(int monitorIndex)
        {
            var monitors = GetMonitors();
            if (monitors.Count == 0)
                return new Rectangle(0, 0, 1920, 1080);
            if (monitorIndex < 0 || monitorIndex >= monitors.Count)
                monitorIndex = 0;
            return monitors[monitorIndex].Bounds;
        }

        public void ResetDiffState()
        {
            _prevHashes = null;
        }

        public EncodedScreenUpdate CaptureNext(int monitorIndex, int scalePercent, int jpegQuality, bool forceFull)
        {
            Rectangle bounds = GetMonitorBounds(monitorIndex);
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;

            if (scalePercent < 40) scalePercent = 40;
            if (scalePercent > 100) scalePercent = 100;
            if (jpegQuality < 30) jpegQuality = 30;
            if (jpegQuality > 95) jpegQuality = 95;

            int srcW = bounds.Width;
            int srcH = bounds.Height;
            int dstW = Math.Max(320, (srcW * scalePercent) / 100);
            int dstH = Math.Max(180, (srcH * scalePercent) / 100);
            // Make dimensions even for cleaner scaling
            dstW &= ~1;
            dstH &= ~1;

            EnsureBitmaps(srcW, srcH, dstW, dstH);

            if (!CaptureRawWithBitBlt(bounds, _rawBitmap))
                return null;

            DrawCursorOnBitmap(_rawBitmap, bounds);

            Bitmap targetBitmap;
            if (dstW == srcW && dstH == srcH)
            {
                targetBitmap = _rawBitmap;
            }
            else
            {
                using (var g = Graphics.FromImage(_scaledBitmap))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.CompositingQuality = CompositingQuality.HighSpeed;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(_rawBitmap, new Rectangle(0, 0, dstW, dstH), new Rectangle(0, 0, srcW, srcH), GraphicsUnit.Pixel);
                }
                targetBitmap = _scaledBitmap;
            }

            bool geometryChanged = (_lastW != dstW || _lastH != dstH || _lastMonitorIdx != monitorIndex || _prevHashes == null);
            if (geometryChanged)
            {
                _lastW = dstW;
                _lastH = dstH;
                _lastMonitorIdx = monitorIndex;
                _prevHashes = new ulong[GridCols * GridRows];
                forceFull = true;
            }

            ulong[] currentHashes = ComputeTileHashes(targetBitmap, dstW, dstH);

            if (forceFull)
            {
                Array.Copy(currentHashes, _prevHashes, currentHashes.Length);
                return new EncodedScreenUpdate
                {
                    IsFullFrame = true,
                    Width = dstW,
                    Height = dstH,
                    MonitorIndex = (byte)monitorIndex,
                    FullJpeg = EncodeJpeg(targetBitmap, jpegQuality)
                };
            }

            var dirtyIndices = new List<int>();
            for (int i = 0; i < currentHashes.Length; i++)
            {
                if (currentHashes[i] != _prevHashes[i])
                {
                    dirtyIndices.Add(i);
                }
            }

            if (dirtyIndices.Count == 0)
            {
                return null; // Nothing changed on screen -> 0 bandwidth!
            }

            Array.Copy(currentHashes, _prevHashes, currentHashes.Length);

            // If more than 55% of tiles changed, sending 1 full JPEG is faster and smaller
            if (dirtyIndices.Count >= (GridCols * GridRows * 55) / 100)
            {
                return new EncodedScreenUpdate
                {
                    IsFullFrame = true,
                    Width = dstW,
                    Height = dstH,
                    MonitorIndex = (byte)monitorIndex,
                    FullJpeg = EncodeJpeg(targetBitmap, jpegQuality)
                };
            }

            var tiles = new List<CapturedTile>(dirtyIndices.Count);
            foreach (int idx in dirtyIndices)
            {
                int row = idx / GridCols;
                int col = idx % GridCols;
                int x = (col * dstW) / GridCols;
                int y = (row * dstH) / GridRows;
                int nextX = ((col + 1) * dstW) / GridCols;
                int nextY = ((row + 1) * dstH) / GridRows;
                int tw = nextX - x;
                int th = nextY - y;
                if (tw <= 0 || th <= 0) continue;

                using (var tileBmp = targetBitmap.Clone(new Rectangle(x, y, tw, th), PixelFormat.Format24bppRgb))
                {
                    tiles.Add(new CapturedTile
                    {
                        X = x,
                        Y = y,
                        Width = tw,
                        Height = th,
                        JpegBytes = EncodeJpeg(tileBmp, jpegQuality)
                    });
                }
            }

            return new EncodedScreenUpdate
            {
                IsFullFrame = false,
                Width = dstW,
                Height = dstH,
                MonitorIndex = (byte)monitorIndex,
                Tiles = tiles
            };
        }

        private void EnsureBitmaps(int srcW, int srcH, int dstW, int dstH)
        {
            if (_rawBitmap == null || _rawBitmap.Width != srcW || _rawBitmap.Height != srcH)
            {
                if (_rawBitmap != null) _rawBitmap.Dispose();
                _rawBitmap = new Bitmap(srcW, srcH, PixelFormat.Format24bppRgb);
            }
            if (_scaledBitmap == null || _scaledBitmap.Width != dstW || _scaledBitmap.Height != dstH)
            {
                if (_scaledBitmap != null) _scaledBitmap.Dispose();
                _scaledBitmap = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
            }
        }

        private bool CaptureRawWithBitBlt(Rectangle bounds, Bitmap dest)
        {
            IntPtr desktopDc = IntPtr.Zero;
            Graphics g = null;
            IntPtr destDc = IntPtr.Zero;
            try
            {
                desktopDc = NativeMethods.GetDC(IntPtr.Zero);
                if (desktopDc == IntPtr.Zero) return false;
                g = Graphics.FromImage(dest);
                destDc = g.GetHdc();
                return NativeMethods.BitBlt(
                    destDc, 0, 0, bounds.Width, bounds.Height,
                    desktopDc, bounds.X, bounds.Y,
                    NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (g != null && destDc != IntPtr.Zero)
                {
                    try { g.ReleaseHdc(destDc); } catch { }
                }
                if (g != null) g.Dispose();
                if (desktopDc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, desktopDc);
            }
        }

        private void DrawCursorOnBitmap(Bitmap bmp, Rectangle bounds)
        {
            try
            {
                var ci = new NativeMethods.CURSORINFO();
                ci.cbSize = Marshal.SizeOf(typeof(NativeMethods.CURSORINFO));
                if (!NativeMethods.GetCursorInfo(ref ci)) return;
                if ((ci.flags & NativeMethods.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;

                int cx = ci.ptScreenPos.X - bounds.X;
                int cy = ci.ptScreenPos.Y - bounds.Y;
                if (cx < -32 || cy < -32 || cx > bounds.Width + 32 || cy > bounds.Height + 32) return;

                IntPtr hIcon = NativeMethods.CopyIcon(ci.hCursor);
                if (hIcon == IntPtr.Zero) return;
                try
                {
                    NativeMethods.ICONINFO ii;
                    if (NativeMethods.GetIconInfo(hIcon, out ii))
                    {
                        try
                        {
                            using (var g = Graphics.FromImage(bmp))
                            {
                                IntPtr hdc = g.GetHdc();
                                try
                                {
                                    NativeMethods.DrawIconEx(
                                        hdc, cx - ii.xHotspot, cy - ii.yHotspot,
                                        hIcon, 0, 0, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
                                }
                                finally
                                {
                                    g.ReleaseHdc(hdc);
                                }
                            }
                        }
                        finally
                        {
                            if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
                            if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
                        }
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
            catch { }
        }

        private ulong[] ComputeTileHashes(Bitmap bmp, int width, int height)
        {
            ulong[] hashes = new ulong[GridCols * GridRows];
            for (int i = 0; i < hashes.Length; i++) hashes[i] = 14695981039346656037UL;

            var rect = new Rectangle(0, 0, width, height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                int totalBytes = stride * height;
                if (_pixelBuffer == null || _pixelBuffer.Length < totalBytes)
                    _pixelBuffer = new byte[totalBytes];

                Marshal.Copy(data.Scan0, _pixelBuffer, 0, totalBytes);

                // Sample every 2nd row and every 4th pixel for ultra-fast change detection (<1.5ms at 1080p)
                for (int row = 0; row < GridRows; row++)
                {
                    int yStart = (row * height) / GridRows;
                    int yEnd = ((row + 1) * height) / GridRows;

                    for (int col = 0; col < GridCols; col++)
                    {
                        int xStart = (col * width) / GridCols;
                        int xEnd = ((col + 1) * width) / GridCols;
                        ulong h = 14695981039346656037UL;

                        for (int y = yStart; y < yEnd; y += 2)
                        {
                            int rowBase = y * stride;
                            for (int x = xStart; x < xEnd; x += 4)
                            {
                                int p = rowBase + x * 3;
                                uint rgb = (uint)_pixelBuffer[p] | ((uint)_pixelBuffer[p + 1] << 8) | ((uint)_pixelBuffer[p + 2] << 16);
                                h ^= rgb;
                                h *= 1099511628211UL;
                            }
                        }
                        hashes[row * GridCols + col] = h;
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return hashes;
        }

        private byte[] EncodeJpeg(Bitmap bmp, int quality)
        {
            using (var ms = new MemoryStream(65536))
            {
                if (_jpegCodec != null)
                {
                    using (var ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                        bmp.Save(ms, _jpegCodec, ep);
                    }
                }
                else
                {
                    bmp.Save(ms, ImageFormat.Jpeg);
                }
                return ms.ToArray();
            }
        }

        public static Rectangle GetAllMonitorsVirtualBounds()
        {
            var screens = Screen.AllScreens;
            if (screens.Length <= 1) return GetMonitorBounds(0);

            int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int vw = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            int vh = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
            if (vw > 0 && vh > 0)
                return new Rectangle(vx, vy, vw, vh);
            return GetMonitorBounds(0);
        }

        public byte[] CaptureSnapshotJpeg(int maxWidth, int jpegQuality)
        {
            var screens = Screen.AllScreens;
            bool multiMonitor = screens.Length > 1;
            Rectangle bounds = multiMonitor ? GetAllMonitorsVirtualBounds() : GetMonitorBounds(0);
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;

            // Automatically give multi-monitor PCs wider resolution so BOTH monitors stay crisp & readable!
            int targetMaxW = multiMonitor ? Math.Max(maxWidth, 1600) : Math.Max(maxWidth, 1080);
            double scale = (bounds.Width > targetMaxW) ? ((double)targetMaxW / bounds.Width) : 1.0;
            int dstW = Math.Max(320, ((int)Math.Round(bounds.Width * scale)) & ~1);
            int dstH = Math.Max(180, ((int)Math.Round(bounds.Height * scale)) & ~1);

            using (var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb))
            {
                if (multiMonitor)
                {
                    using (var gClear = Graphics.FromImage(raw))
                        gClear.Clear(Color.FromArgb(12, 12, 16));
                }

                if (!CaptureRawWithBitBlt(bounds, raw)) return null;
                DrawCursorOnBitmap(raw, bounds);

                // Draw clean subtle monitor separator & corner tag M1 / M2 when multi-monitor
                if (multiMonitor)
                {
                    using (var g = Graphics.FromImage(raw))
                    using (var badgeBg = new SolidBrush(Color.FromArgb(170, 9, 9, 11)))
                    using (var badgeFg = new SolidBrush(Color.FromArgb(56, 189, 248)))
                    using (var divPen = new Pen(Color.FromArgb(180, 56, 189, 248), 3f))
                    using (var fnt = new Font("Segoe UI", 16f, FontStyle.Bold))
                    {
                        for (int i = 0; i < screens.Length; i++)
                        {
                            var sb = screens[i].Bounds;
                            int rx = sb.X - bounds.X;
                            int ry = sb.Y - bounds.Y;
                            if (i > 0)
                                g.DrawLine(divPen, rx, ry, rx, ry + sb.Height);
                            g.FillRectangle(badgeBg, rx + 10, ry + 10, 56, 32);
                            g.DrawString("M" + (i + 1), fnt, badgeFg, rx + 18, ry + 12);
                        }
                    }
                }

                if (dstW == bounds.Width && dstH == bounds.Height)
                {
                    return EncodeJpeg(raw, jpegQuality);
                }

                using (var scaled = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(scaled))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(raw, new Rectangle(0, 0, dstW, dstH), new Rectangle(0, 0, bounds.Width, bounds.Height), GraphicsUnit.Pixel);
                    }
                    return EncodeJpeg(scaled, jpegQuality);
                }
            }
        }

        public void Dispose()
        {
            if (_rawBitmap != null) { _rawBitmap.Dispose(); _rawBitmap = null; }
            if (_scaledBitmap != null) { _scaledBitmap.Dispose(); _scaledBitmap = null; }
            _pixelBuffer = null;
        }
    }
}
