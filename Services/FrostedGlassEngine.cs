using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DropHold.Native;
using Forms = System.Windows.Forms;

namespace DropHold.Services;

internal sealed class FrostedGlassEngine : IDisposable
{
    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _dibBits;
    private int _capAllocW;
    private int _capAllocH;

    private WriteableBitmap? _outputBitmap;
    private int _outW;
    private int _outH;

    private int[] _bufA = [];
    private int[] _bufB = [];

    public WriteableBitmap? UpdateBlur(
        int screenPxX,
        int screenPxY,
        int screenPxW,
        int screenPxH,
        int downsampleFactor = 3,
        int blurRadius = 4,
        double tintOpacity = 0.20,
        byte tintR = 0,
        byte tintG = 0,
        byte tintB = 0)
    {
        if (screenPxW <= 2 || screenPxH <= 2) return _outputBitmap;

        downsampleFactor = Math.Clamp(downsampleFactor, 2, 8);
        blurRadius = Math.Clamp(blurRadius, 2, 12);

        var vs = Forms.SystemInformation.VirtualScreen;
        int vsRight = vs.Left + vs.Width;
        int vsBottom = vs.Top + vs.Height;

        int capLeft = Math.Clamp(screenPxX, vs.Left, vsRight - 1);
        int capTop = Math.Clamp(screenPxY, vs.Top, vsBottom - 1);
        int capRight = Math.Clamp(screenPxX + screenPxW, vs.Left + 1, vsRight);
        int capBottom = Math.Clamp(screenPxY + screenPxH, vs.Top + 1, vsBottom);

        int capW = Math.Max(1, capRight - capLeft);
        int capH = Math.Max(1, capBottom - capTop);

        EnsureCaptureDib(capW, capH);
        if (_memDc == IntPtr.Zero || _dibBits == IntPtr.Zero) return _outputBitmap;

        IntPtr desktopDc = Win32Interop.GetDC(IntPtr.Zero);
        if (desktopDc == IntPtr.Zero) return _outputBitmap;
        try
        {
            Win32Interop.BitBlt(_memDc, 0, 0, capW, capH, desktopDc, capLeft, capTop, Win32Interop.SRCCOPY);
        }
        finally
        {
            Win32Interop.ReleaseDC(IntPtr.Zero, desktopDc);
        }

        int bw = Math.Max(8, screenPxW / downsampleFactor);
        int bh = Math.Max(8, screenPxH / downsampleFactor);
        EnsureBlurBuffers(bw, bh);

        DownsampleRegion(
            screenPxX, screenPxY, screenPxW, screenPxH,
            capLeft, capTop, capW, capH,
            bw, bh);

        int clampedRadius = Math.Min(blurRadius, Math.Max(2, Math.Min(bw, bh) / 2));
        for (int pass = 0; pass < 3; pass++)
        {
            BoxBlurHorizontal(_bufA, _bufB, bw, bh, clampedRadius);
            BoxBlurVertical(_bufB, _bufA, bw, bh, clampedRadius);
        }

        WriteToBitmap(bw, bh, tintOpacity, tintR, tintG, tintB);
        return _outputBitmap;
    }

    public void TrimMemory()
    {
        ReleaseDib();
        _capAllocW = 0;
        _capAllocH = 0;
        _bufA = [];
        _bufB = [];
        _outputBitmap = null;
        _outW = 0;
        _outH = 0;
    }

    private unsafe void DownsampleRegion(
        int reqX, int reqY, int reqW, int reqH,
        int capX, int capY, int capW, int capH,
        int bw, int bh)
    {
        uint* src = (uint*)_dibBits;
        int stride = _capAllocW;

        for (int y = 0; y < bh; y++)
        {
            int sy0 = reqY + (y * reqH) / bh - capY;
            int sy1 = reqY + ((y + 1) * reqH) / bh - capY;
            if (sy1 <= sy0) sy1 = sy0 + 1;

            for (int x = 0; x < bw; x++)
            {
                int sx0 = reqX + (x * reqW) / bw - capX;
                int sx1 = reqX + ((x + 1) * reqW) / bw - capX;
                if (sx1 <= sx0) sx1 = sx0 + 1;

                int rSum = 0, gSum = 0, bSum = 0, count = 0;

                for (int sy = sy0; sy < sy1; sy++)
                {
                    int csy = Math.Clamp(sy, 0, capH - 1);
                    uint* row = src + csy * stride;
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int csx = Math.Clamp(sx, 0, capW - 1);
                        uint px = row[csx];
                        bSum += (int)(px & 0xFF);
                        gSum += (int)((px >> 8) & 0xFF);
                        rSum += (int)((px >> 16) & 0xFF);
                        count++;
                    }
                }

                int idx = (y * bw + x) * 3;
                _bufA[idx] = rSum / count;
                _bufA[idx + 1] = gSum / count;
                _bufA[idx + 2] = bSum / count;
            }
        }
    }

    private static void BoxBlurHorizontal(int[] src, int[] dst, int w, int h, int radius)
    {
        int diam = radius * 2 + 1;
        int half = diam >> 1;
        for (int y = 0; y < h; y++)
        {
            int rowBase = y * w * 3;
            int rSum = 0, gSum = 0, bSum = 0;

            for (int i = -radius; i <= radius; i++)
            {
                int cx = Math.Clamp(i, 0, w - 1);
                int idx = rowBase + cx * 3;
                rSum += src[idx];
                gSum += src[idx + 1];
                bSum += src[idx + 2];
            }

            for (int x = 0; x < w; x++)
            {
                int outIdx = rowBase + x * 3;
                dst[outIdx] = (rSum + half) / diam;
                dst[outIdx + 1] = (gSum + half) / diam;
                dst[outIdx + 2] = (bSum + half) / diam;

                int xAdd = Math.Min(x + radius + 1, w - 1);
                int xSub = Math.Max(x - radius, 0);
                int addIdx = rowBase + xAdd * 3;
                int subIdx = rowBase + xSub * 3;

                rSum += src[addIdx] - src[subIdx];
                gSum += src[addIdx + 1] - src[subIdx + 1];
                bSum += src[addIdx + 2] - src[subIdx + 2];
            }
        }
    }

    private static void BoxBlurVertical(int[] src, int[] dst, int w, int h, int radius)
    {
        int diam = radius * 2 + 1;
        int half = diam >> 1;
        int stride = w * 3;

        for (int x = 0; x < w; x++)
        {
            int colBase = x * 3;
            int rSum = 0, gSum = 0, bSum = 0;

            for (int i = -radius; i <= radius; i++)
            {
                int cy = Math.Clamp(i, 0, h - 1);
                int idx = cy * stride + colBase;
                rSum += src[idx];
                gSum += src[idx + 1];
                bSum += src[idx + 2];
            }

            for (int y = 0; y < h; y++)
            {
                int outIdx = y * stride + colBase;
                dst[outIdx] = (rSum + half) / diam;
                dst[outIdx + 1] = (gSum + half) / diam;
                dst[outIdx + 2] = (bSum + half) / diam;

                int yAdd = Math.Min(y + radius + 1, h - 1);
                int ySub = Math.Max(y - radius, 0);
                int addIdx = yAdd * stride + colBase;
                int subIdx = ySub * stride + colBase;

                rSum += src[addIdx] - src[subIdx];
                gSum += src[addIdx + 1] - src[subIdx + 1];
                bSum += src[addIdx + 2] - src[subIdx + 2];
            }
        }
    }

    private unsafe void WriteToBitmap(int bw, int bh, double tintOpacity, byte tintR, byte tintG, byte tintB)
    {
        if (_outputBitmap == null || _outW != bw || _outH != bh)
        {
            _outputBitmap = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Bgra32, null);
            _outW = bw;
            _outH = bh;
        }

        double keep = Math.Clamp(1.0 - tintOpacity, 0.0, 1.0);
        double tintWeight = 1.0 - keep;
        int addR = (int)(tintR * tintWeight);
        int addG = (int)(tintG * tintWeight);
        int addB = (int)(tintB * tintWeight);

        _outputBitmap.Lock();
        try
        {
            byte* back = (byte*)_outputBitmap.BackBuffer;
            int stride = _outputBitmap.BackBufferStride;

            for (int y = 0; y < bh; y++)
            {
                uint* dstRow = (uint*)(back + y * stride);
                int srcRow = y * bw * 3;
                for (int x = 0; x < bw; x++)
                {
                    int idx = srcRow + x * 3;
                    int r = _bufA[idx];
                    int g = _bufA[idx + 1];
                    int b = _bufA[idx + 2];

                    int outR = tintOpacity <= 0.001 ? Math.Clamp(r, 0, 255) : Math.Clamp((int)(r * keep) + addR, 0, 255);
                    int outG = tintOpacity <= 0.001 ? Math.Clamp(g, 0, 255) : Math.Clamp((int)(g * keep) + addG, 0, 255);
                    int outB = tintOpacity <= 0.001 ? Math.Clamp(b, 0, 255) : Math.Clamp((int)(b * keep) + addB, 0, 255);

                    dstRow[x] = 0xFF000000u | ((uint)outR << 16) | ((uint)outG << 8) | (uint)outB;
                }
            }

            _outputBitmap.AddDirtyRect(new Int32Rect(0, 0, bw, bh));
        }
        finally
        {
            _outputBitmap.Unlock();
        }
    }

    private void EnsureBlurBuffers(int bw, int bh)
    {
        int len = bw * bh * 3;
        if (_bufA.Length < len)
        {
            _bufA = new int[len];
            _bufB = new int[len];
        }
    }

    private void EnsureCaptureDib(int w, int h)
    {
        if (_memDc == IntPtr.Zero)
        {
            IntPtr screenDc = Win32Interop.GetDC(IntPtr.Zero);
            _memDc = Win32Interop.CreateCompatibleDC(screenDc);
            Win32Interop.ReleaseDC(IntPtr.Zero, screenDc);
        }

        if (_dibBitmap != IntPtr.Zero && _capAllocW >= w && _capAllocH >= h)
        {
            return;
        }

        ReleaseDib();

        _capAllocW = Math.Max(w, 64);
        _capAllocH = Math.Max(h, 64);

        var bmi = new Win32Interop.BITMAPINFO
        {
            bmiHeader = new Win32Interop.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<Win32Interop.BITMAPINFOHEADER>(),
                biWidth = _capAllocW,
                biHeight = -_capAllocH,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            }
        };

        _dibBitmap = Win32Interop.CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
        if (_dibBitmap != IntPtr.Zero)
        {
            _oldBitmap = Win32Interop.SelectObject(_memDc, _dibBitmap);
        }
    }

    private void ReleaseDib()
    {
        if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
        {
            Win32Interop.SelectObject(_memDc, _oldBitmap);
            _oldBitmap = IntPtr.Zero;
        }
        if (_dibBitmap != IntPtr.Zero)
        {
            Win32Interop.DeleteObject(_dibBitmap);
            _dibBitmap = IntPtr.Zero;
        }
        _dibBits = IntPtr.Zero;
    }

    public void Dispose()
    {
        ReleaseDib();
        if (_memDc != IntPtr.Zero)
        {
            Win32Interop.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
    }
}
