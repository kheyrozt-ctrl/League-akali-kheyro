using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

internal static class TftReadyCheck
{
    private const int SampleWidth = 96;
    private const int SampleHeight = 24;
    private const int SampleSize = SampleWidth * SampleHeight;
    private const string TftProcessName = "TFTClient-Win64-Shipping";
    private const uint WmMouseMove = 0x0200;
    private const uint WmLeftButtonDown = 0x0201;
    private const uint WmLeftButtonUp = 0x0202;

    [MTAThread]
    private static void Main(string[] args)
    {
        // Keep coordinates in physical pixels, including on monitors with different DPI settings.
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        long deadline;
        if (args.Length < 2 || !long.TryParse(args[1], out deadline) || !IsFresh(deadline))
            return;

        try
        {
            if (args[0] == "capture")
                Capture(deadline);
            else if (args[0] == "accept" && args.Length == 3)
                Accept(deadline, args[2]);
        }
        catch (ArgumentException) { }
        catch (ExternalException) { }
        catch (InvalidOperationException) { }
        catch (FormatException) { }
        catch (EntryPointNotFoundException) { }
    }

    private static void Capture(long deadline)
    {
        IntPtr target = GetForegroundWindow();
        uint processId = WindowProcessId(target);
        if (processId == 0) return;
        using (Process process = Process.GetProcessById((int)processId))
        {
            if (!string.Equals(process.ProcessName, TftProcessName, StringComparison.OrdinalIgnoreCase))
                return;
        }

        Rect client;
        Point origin = new Point();
        Point cursor;
        if (!GetClientRect(target, out client) || !ClientToScreen(target, ref origin) ||
            !GetCursorPos(out cursor) || !IsSampleVisible(target, client, origin, cursor))
            return;

        byte[] sample = ReadSample(cursor);
        if (IsFresh(deadline) && GetForegroundWindow() == target &&
            AtOriginalPosition(target, client, origin) &&
            IsSampleVisible(target, client, origin, cursor) && Contrast(sample) >= 12)
        {
            Console.WriteLine(string.Join("|", client.Right, client.Bottom,
                cursor.X - origin.X, cursor.Y - origin.Y, Convert.ToBase64String(sample)));
        }
    }

    private static void Accept(long deadline, string template)
    {
        string[] fields = template.Split('|');
        int width, height, x, y;
        if (fields.Length != 5 || !int.TryParse(fields[0], out width) ||
            !int.TryParse(fields[1], out height) || !int.TryParse(fields[2], out x) ||
            !int.TryParse(fields[3], out y) || x < 0 || y < 0 || x >= width || y >= height)
            return;

        uint processId;
        IntPtr target = FindVisibleTftWindow(width, height, out processId);
        if (target == IntPtr.Zero) return;

        Rect client;
        Point origin = new Point();
        if (!GetClientRect(target, out client) ||
            client.Right != width || client.Bottom != height || !ClientToScreen(target, ref origin))
            return;

        Point button = new Point { X = origin.X + x, Y = origin.Y + y };
        Rectangle sample = SampleBounds(button);
        Rectangle clientOnScreen = new Rectangle(origin.X, origin.Y, width, height);
        if (!clientOnScreen.Contains(sample)) return;
        byte[] expected = Convert.FromBase64String(fields[4]);
        if (expected.Length != SampleSize || Contrast(expected) < 12) return;

        bool verifiedOnDesktop = IsSampleVisible(target, client, origin, button);
        if (verifiedOnDesktop)
        {
            if (!SameText(expected, ReadSample(button))) return;
            Thread.Sleep(55);
            if (!IsFresh(deadline) || !AtOriginalPosition(target, client, origin)) return;

            verifiedOnDesktop = IsSampleVisible(target, client, origin, button);
            if (verifiedOnDesktop && !SameText(expected, ReadSample(button))) return;
        }
        if (!verifiedOnDesktop &&
            !TftWindowCapture.MatchesButton(target, clientOnScreen, sample,
                (pixels) => SameText(expected, pixels), deadline))
            return;

        Point messageOrigin = origin, messageButton = button;
        if (!PhysicalToLogicalPointForPerMonitorDPI(target, ref messageOrigin) ||
            !PhysicalToLogicalPointForPerMonitorDPI(target, ref messageButton))
            return;

        if (IsFresh(deadline) && WindowProcessId(target) == processId &&
            AtOriginalPosition(target, client, origin) &&
            IsWindowVisible(target) && !IsIconic(target) &&
            (!verifiedOnDesktop || IsSampleVisible(target, client, origin, button)) &&
            PostClick(target, messageButton.X - messageOrigin.X, messageButton.Y - messageOrigin.Y))
            Console.WriteLine("posted");
    }

    private static IntPtr FindVisibleTftWindow(int width, int height, out uint processId)
    {
        processId = 0;
        var processIds = new HashSet<uint>();
        foreach (Process process in Process.GetProcessesByName(TftProcessName))
        {
            using (process) processIds.Add((uint)process.Id);
        }
        if (processIds.Count == 0) return IntPtr.Zero;

        IntPtr target = IntPtr.Zero;
        uint targetProcessId = 0;
        bool completed = EnumWindows(delegate (IntPtr window, IntPtr unused)
        {
            Rect client;
            uint owner = WindowProcessId(window);
            if (!processIds.Contains(owner) || !IsWindowVisible(window) || IsIconic(window) ||
                !GetClientRect(window, out client) || client.Right != width || client.Bottom != height)
                return true;

            if (target != IntPtr.Zero) return false;
            target = window;
            targetProcessId = owner;
            return true;
        }, IntPtr.Zero);
        if (!completed) return IntPtr.Zero;

        processId = targetProcessId;
        return target;
    }

    private static bool PostClick(IntPtr target, int x, int y)
    {
        if (target == IntPtr.Zero || x < 0 || x > short.MaxValue || y < 0 || y > short.MaxValue)
            return false;

        IntPtr coordinates = new IntPtr((y << 16) | x);
        if (!PostMessage(target, WmMouseMove, UIntPtr.Zero, coordinates) ||
            !PostMessage(target, WmLeftButtonDown, new UIntPtr(1), coordinates))
            return false;

        // Once the press is queued, do not send another press on this ready check.
        if (!PostMessage(target, WmLeftButtonUp, UIntPtr.Zero, coordinates))
            PostMessage(target, WmLeftButtonUp, UIntPtr.Zero, coordinates);
        return true;
    }

    private static uint WindowProcessId(IntPtr window)
    {
        uint processId;
        return GetWindowThreadProcessId(window, out processId) == 0 ? 0 : processId;
    }

    private static bool IsFresh(long deadline)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return deadline > now && deadline - now <= 9500;
    }

    private static bool OwnsPoint(IntPtr target, Point point)
    {
        return GetAncestor(WindowFromPoint(point), 2) == target;
    }

    private static bool AtOriginalPosition(IntPtr target, Rect client, Point origin)
    {
        Rect current;
        Point topLeft = new Point();
        return GetClientRect(target, out current) && ClientToScreen(target, ref topLeft) &&
            current.Right == client.Right && current.Bottom == client.Bottom &&
            topLeft.X == origin.X && topLeft.Y == origin.Y;
    }

    private static bool IsSampleVisible(IntPtr target, Rect rect, Point origin, Point center)
    {
        Point first = new Point { X = center.X - SampleWidth / 2, Y = center.Y - SampleHeight / 2 };
        Point last = new Point { X = first.X + SampleWidth - 1, Y = first.Y + SampleHeight - 1 };
        return first.X >= origin.X && first.Y >= origin.Y &&
            last.X < origin.X + rect.Right && last.Y < origin.Y + rect.Bottom &&
            OwnsPoint(target, center) && OwnsPoint(target, first) && OwnsPoint(target, last) &&
            OwnsPoint(target, new Point { X = first.X, Y = last.Y }) &&
            OwnsPoint(target, new Point { X = last.X, Y = first.Y });
    }

    private static byte[] ReadSample(Point center)
    {
        using (Bitmap image = new Bitmap(SampleWidth, SampleHeight, PixelFormat.Format32bppRgb))
        {
            using (Graphics graphics = Graphics.FromImage(image))
                graphics.CopyFromScreen(center.X - SampleWidth / 2, center.Y - SampleHeight / 2,
                    0, 0, image.Size);
            byte[] sample = new byte[SampleSize];
            for (int y = 0; y < SampleHeight; y++)
                for (int x = 0; x < SampleWidth; x++)
                {
                    Color color = image.GetPixel(x, y);
                    sample[y * SampleWidth + x] = Luminance(color.R, color.G, color.B);
                }
            return sample;
        }
    }

    private static Rectangle SampleBounds(Point center)
    {
        return new Rectangle(center.X - SampleWidth / 2, center.Y - SampleHeight / 2, SampleWidth, SampleHeight);
    }

    internal static byte Luminance(int red, int green, int blue)
    {
        return (byte)((red * 30 + green * 59 + blue * 11) / 100);
    }

    private static double Contrast(byte[] sample)
    {
        double mean = 0, squares = 0;
        foreach (byte value in sample)
        {
            mean += value;
            squares += value * value;
        }
        mean /= sample.Length;
        return Math.Sqrt(squares / sample.Length - mean * mean);
    }

    // Normalized correlation tolerates the brightness change on hover while requiring the same glyphs.
    private static bool SameText(byte[] expected, byte[] actual)
    {
        double expectedSum = 0, actualSum = 0, product = 0;
        for (int i = 0; i < SampleSize; i++)
        {
            expectedSum += expected[i];
            actualSum += actual[i];
            product += expected[i] * actual[i];
        }
        double denominator = Contrast(expected) * Contrast(actual) * SampleSize;
        return denominator > 0 && (product - expectedSum * actualSum / SampleSize) / denominator >= 0.94;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr unused);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool PhysicalToLogicalPointForPerMonitorDPI(IntPtr window, ref Point point);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
}
