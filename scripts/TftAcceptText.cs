using System;
using System.Drawing;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Point = System.Drawing.Point;

// Only inspect the TFT prompt region. No frames or OCR text leave this helper.
internal static class TftAcceptText
{
    internal static string Locate(byte[] pixels, int width, int height, long deadline, out Point center)
    {
        center = Point.Empty;
        if (width <= 0 || height <= 0 || width > OcrEngine.MaxImageDimension ||
            height > OcrEngine.MaxImageDimension || pixels.Length != (long)width * height)
            return "invalid-frame";

        string result = ReadLabel(pixels, width, height, deadline, out center);
        // A two-character label can be too small for the recognizer at native resolution.
        foreach (int percent in new int[] { 160, 200 })
        {
            if (result != "button-mismatch" || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= deadline)
                break;
            int w = width * percent / 100, h = height * percent / 100;
            if (w > OcrEngine.MaxImageDimension || h > OcrEngine.MaxImageDimension || (long)w * h > 3500000)
                break;
            byte[] enlarged = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int row = y * 100 / percent * width;
                for (int x = 0; x < w; x++)
                    enlarged[y * w + x] = pixels[row + x * 100 / percent];
            }
            result = ReadLabel(enlarged, w, h, deadline, out center);
            if (result == "found")
                center = new Point(center.X * 100 / percent, center.Y * 100 / percent);
        }
        return result;
    }

    private static string ReadLabel(byte[] pixels, int width, int height, long deadline, out Point center)
    {
        center = Point.Empty;
        using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            CryptographicBuffer.CreateFromByteArray(pixels), BitmapPixelFormat.Gray8, width, height))
        {
            bool available = false;
            foreach (var language in OcrEngine.AvailableRecognizerLanguages)
            {
                string tag = language.LanguageTag.Split('-')[0];
                if (tag != "zh" && tag != "en" && tag != "de" && tag != "fr") continue;
                var engine = OcrEngine.TryCreateFromLanguage(language);
                if (engine == null) continue;
                available = true;
                var operation = engine.RecognizeAsync(bitmap);
                try
                {
                    while (operation.Status == AsyncStatus.Started &&
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < deadline)
                        Thread.Sleep(10);
                    if (operation.Status == AsyncStatus.Started)
                    {
                        operation.Cancel();
                        return "recognition-timeout";
                    }
                    if (operation.Status != AsyncStatus.Completed) continue;
                    var result = operation.GetResults();
                    foreach (var line in result.Lines)
                    {
                        string label = line.Text.Replace(" ", "").Trim().ToUpperInvariant();
                        if (label != "ACCEPT" && label != "ACCEPTMATCH" && label != "接受" &&
                            label != "接受对局" && label != "接受對局" && label != "ANNEHMEN" &&
                            label != "ACCEPTER") continue;

                        Rectangle bounds = Rectangle.Empty;
                        foreach (var word in line.Words)
                        {
                            var box = word.BoundingRect;
                            var rect = Rectangle.FromLTRB((int)box.X, (int)box.Y,
                                (int)(box.X + box.Width), (int)(box.Y + box.Height));
                            bounds = bounds.IsEmpty ? rect : Rectangle.Union(bounds, rect);
                        }
                        if (bounds.Height < 8 || bounds.Height > height / 5 ||
                            bounds.Width < 12 || bounds.Width > width / 2) continue;
                        if (!center.IsEmpty) return "ambiguous-button";
                        center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                    }
                    if (!center.IsEmpty) return "found";
                }
                finally
                {
                    if (operation.Status != AsyncStatus.Started) operation.Close();
                }
            }
            return available ? "button-mismatch" : "ocr-unavailable";
        }
    }
}
