using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

internal static class TftWindowCapture
{
    private const int DwmExtendedFrameBounds = 9;
    private const uint D3D11CreateDeviceBgraSupport = 0x20;
    private static readonly Guid DxgiDeviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid CaptureItemId = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    internal static bool MatchesButton(IntPtr window, Rectangle client, Rectangle sample,
        Func<byte[], bool> matches, long deadline)
    {
        if (!GraphicsCaptureSession.IsSupported()) return false;

        // Graphics Capture reads only this HWND, including when another window obscures it.
        GraphicsCaptureItem item = CreateCaptureItem(window);
        var size = item.Size;
        Rectangle region;
        if (!TryGetRegion(window, size.Width, size.Height, client, sample, out region))
            return false;

        long captureDeadline = Math.Min(deadline, Now() + 900);
        using (IDirect3DDevice device = CreateDevice())
        using (var frames = Direct3D11CaptureFramePool.CreateFreeThreaded(device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size))
        using (GraphicsCaptureSession session = frames.CreateCaptureSession(item))
        {
            session.IsCursorCaptureEnabled = false;
            session.StartCapture();
            return ReadMatchingFrame(frames, size.Width, size.Height, region, matches, captureDeadline);
        }
    }

    private static bool TryGetRegion(IntPtr window, int width, int height, Rectangle client,
        Rectangle sample, out Rectangle region)
    {
        // The captured frame can consist of either the client or the extended window frame.
        Rectangle frame = client;
        if (width != client.Width || height != client.Height)
        {
            Rect bounds;
            if (DwmGetWindowAttribute(window, DwmExtendedFrameBounds, out bounds,
                Marshal.SizeOf(typeof(Rect))) < 0)
            {
                region = Rectangle.Empty;
                return false;
            }
            frame = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        }

        region = new Rectangle(sample.X - frame.X, sample.Y - frame.Y, sample.Width, sample.Height);
        return frame.Width == width && frame.Height == height && frame.Contains(sample);
    }

    private static bool ReadMatchingFrame(Direct3D11CaptureFramePool pool, int width, int height,
        Rectangle region, Func<byte[], bool> matches, long deadline)
    {
        while (Now() < deadline)
        {
            using (Direct3D11CaptureFrame frame = pool.TryGetNextFrame())
            {
                if (frame != null)
                {
                    if (frame.ContentSize.Width != width || frame.ContentSize.Height != height)
                        return false;

                    using (SoftwareBitmap bitmap = CopyFrame(frame, deadline))
                    {
                        if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height ||
                            bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
                            return false;
                        byte[] sample = ReadRegion(bitmap, region);
                        if (sample != null && matches(sample)) return true;
                    }
                }
            }
            Thread.Sleep(15);
        }
        return false;
    }

    private static SoftwareBitmap CopyFrame(Direct3D11CaptureFrame frame, long deadline)
    {
        var copy = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
        while (copy.Status == AsyncStatus.Started && Now() < deadline)
            Thread.Sleep(15);

        if (copy.Status == AsyncStatus.Started)
        {
            copy.Cancel();
            return null;
        }

        try { return copy.Status == AsyncStatus.Completed ? copy.GetResults() : null; }
        finally { copy.Close(); }
    }

    private static byte[] ReadRegion(SoftwareBitmap bitmap, Rectangle region)
    {
        using (BitmapBuffer bitmapBuffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read))
        using (IMemoryBufferReference reference = bitmapBuffer.CreateReference())
        {
            BitmapPlaneDescription plane = bitmapBuffer.GetPlaneDescription(0);
            IntPtr pixels;
            uint capacity;
            Marshal.ThrowExceptionForHR(((IMemoryBufferByteAccess)reference).GetBuffer(out pixels, out capacity));
            int first = plane.StartIndex + region.Y * plane.Stride + region.X * 4;
            int last = first + (region.Height - 1) * plane.Stride;
            if (pixels == IntPtr.Zero || Math.Min(first, last) < 0 ||
                (long)Math.Max(first, last) + region.Width * 4 > capacity)
                return null;

            byte[] sample = new byte[region.Width * region.Height];
            for (int y = 0; y < region.Height; y++)
            {
                int offset = first + y * plane.Stride;
                for (int x = 0; x < region.Width; x++)
                {
                    int bgra = Marshal.ReadInt32(pixels, offset + x * 4);
                    sample[y * region.Width + x] = TftReadyCheck.Luminance((bgra >> 16) & 255,
                        (bgra >> 8) & 255, bgra & 255);
                }
            }
            return sample;
        }
    }

    private static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }

    private static GraphicsCaptureItem CreateCaptureItem(IntPtr window)
    {
        var factory = WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
        var interop = (IGraphicsCaptureItemInterop)factory;
        Guid iid = CaptureItemId;
        IntPtr item;
        Marshal.ThrowExceptionForHR(interop.CreateForWindow(window, ref iid, out item));
        try { return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(item); }
        finally { Marshal.Release(item); }
    }

    private static IDirect3DDevice CreateDevice()
    {
        IntPtr device = IntPtr.Zero, dxgi = IntPtr.Zero, runtime = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero,
                D3D11CreateDeviceBgraSupport, IntPtr.Zero, 0, 7, out device, IntPtr.Zero, IntPtr.Zero));
            Guid iid = DxgiDeviceId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, ref iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out runtime));
            return (IDirect3DDevice)Marshal.GetObjectForIUnknown(runtime);
        }
        finally
        {
            if (runtime != IntPtr.Zero) Marshal.Release(runtime);
            if (dxgi != IntPtr.Zero) Marshal.Release(dxgi);
            if (device != IntPtr.Zero) Marshal.Release(device);
        }
    }

    [ComImport, Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr item);
    }

    [ComImport, Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        [PreserveSig] int GetBuffer(out IntPtr bytes, out uint capacity);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect bounds, int size);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags,
        IntPtr levels, uint numLevels, uint sdkVersion, out IntPtr device, IntPtr level, IntPtr context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
}
