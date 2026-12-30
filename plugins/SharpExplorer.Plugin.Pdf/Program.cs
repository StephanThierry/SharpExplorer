using System.Globalization;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace SharpExplorer.Plugin.Pdf;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            await Console.Error.WriteLineAsync("Usage: SharpExplorer.Plugin.Pdf <pdf-path> [--max-width <px>]");
            return 1;
        }

        string pdfPath = Path.GetFullPath(args[0]);
        uint maxWidth = 960;
        uint pageNumber = 1; // 1-based
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--max-width", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsedW)
                && parsedW >= 64)
            {
                maxWidth = Math.Min(parsedW, 4096);
            }
            else if (string.Equals(args[i], "--page", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsedP)
                && parsedP >= 1)
            {
                pageNumber = parsedP;
            }
        }

        if (!File.Exists(pdfPath))
        {
            await Console.Error.WriteLineAsync($"PDF file not found: {pdfPath}");
            return 1;
        }

        try
        {
            using var fs = new FileStream(pdfPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using IRandomAccessStream rasIn = fs.AsRandomAccessStream();
            PdfDocument pdfDoc = await PdfDocument.LoadFromStreamAsync(rasIn);
            if (pdfDoc.PageCount == 0)
            {
                await Console.Error.WriteLineAsync("PDF contains no pages.");
                return 1;
            }

            uint pageIndex = Math.Min(pageNumber - 1, pdfDoc.PageCount - 1);
            using PdfPage page = pdfDoc.GetPage(pageIndex);
            double pageW = page.Size.Width;
            double pageH = page.Size.Height;
            if (pageW <= 0 || pageH <= 0)
            {
                await Console.Error.WriteLineAsync("PDF page has invalid dimensions.");
                return 1;
            }

            // Render at crisp DPI capped to maxWidth
            double targetW = Math.Min(maxWidth, Math.Max(pageW * 1.5, Math.Min(maxWidth, 480u)));
            double scale = targetW / pageW;
            uint destW = (uint)Math.Max(1, Math.Round(pageW * scale));
            uint destH = (uint)Math.Max(1, Math.Round(pageH * scale));

            var options = new PdfPageRenderOptions
            {
                DestinationWidth = destW,
                DestinationHeight = destH,
                BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
            };

            using var ras = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ras, options);
            ras.Seek(0);

            await Console.Error.WriteLineAsync($"SHARPEXPLORER_PAGES={pdfDoc.PageCount}");
            using Stream memStream = ras.AsStreamForRead();
            using Stream stdout = Console.OpenStandardOutput();
            await memStream.CopyToAsync(stdout);
            await stdout.FlushAsync();
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"PDF render failed: {ex.Message}");
            return 1;
        }
    }
}
