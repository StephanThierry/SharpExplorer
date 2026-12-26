namespace SharpExplorer.Core.Cache;

public readonly record struct GalleryRect(double X, double Y, double Width, double Height);

/// <summary>
/// Pure, allocation-light layout and aspect-fill cropping math for Large-Icon folder mini-galleries.
/// </summary>
public static class FolderGalleryLayout
{
    public static GalleryRect[] ComputeCellRects(
        int count,
        double x,
        double y,
        double width,
        double height,
        double gap)
    {
        if (count <= 0 || width <= 0 || height <= 0)
            return [];

        int n = Math.Clamp(count, 1, 4);
        double g = Math.Max(0, gap);

        switch (n)
        {
            case 1:
                return [new GalleryRect(x, y, width, height)];

            case 2:
            {
                double halfW = Math.Max(0, (width - g) / 2.0);
                return
                [
                    new GalleryRect(x, y, halfW, height),
                    new GalleryRect(x + halfW + g, y, Math.Max(0, width - halfW - g), height)
                ];
            }

            case 3:
            {
                double usableW = Math.Max(0, width - g);
                double leftW = usableW * 0.58;
                double rightW = Math.Max(0, usableW - leftW);
                double rightX = x + leftW + g;
                double topH = Math.Max(0, (height - g) / 2.0);
                double botH = Math.Max(0, height - topH - g);
                return
                [
                    new GalleryRect(x, y, leftW, height),
                    new GalleryRect(rightX, y, rightW, topH),
                    new GalleryRect(rightX, y + topH + g, rightW, botH)
                ];
            }

            default:
            {
                double halfW = Math.Max(0, (width - g) / 2.0);
                double rightW = Math.Max(0, width - halfW - g);
                double halfH = Math.Max(0, (height - g) / 2.0);
                double botH = Math.Max(0, height - halfH - g);
                return
                [
                    new GalleryRect(x, y, halfW, halfH),
                    new GalleryRect(x + halfW + g, y, rightW, halfH),
                    new GalleryRect(x, y + halfH + g, halfW, botH),
                    new GalleryRect(x + halfW + g, y + halfH + g, rightW, botH)
                ];
            }
        }
    }

    public static GalleryRect ComputeCenterCropSourceRect(
        double srcWidth,
        double srcHeight,
        double destWidth,
        double destHeight)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || destWidth <= 0 || destHeight <= 0)
            return new GalleryRect(0, 0, Math.Max(0, srcWidth), Math.Max(0, srcHeight));

        double srcAspect = srcWidth / srcHeight;
        double destAspect = destWidth / destHeight;

        if (srcAspect > destAspect)
        {
            // Source is wider than destination — crop left and right evenly.
            double cropW = srcHeight * destAspect;
            double cropX = (srcWidth - cropW) / 2.0;
            return new GalleryRect(cropX, 0, cropW, srcHeight);
        }
        else if (srcAspect < destAspect)
        {
            // Source is taller than destination — crop top and bottom evenly.
            double cropH = srcWidth / destAspect;
            double cropY = (srcHeight - cropH) / 2.0;
            return new GalleryRect(0, cropY, srcWidth, cropH);
        }
        else
        {
            return new GalleryRect(0, 0, srcWidth, srcHeight);
        }
    }
}
