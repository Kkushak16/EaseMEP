using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SmartMepRouter.Revit
{
    /// <summary>
    /// Draws simple vector ribbon icons at runtime, so the add-in ships without image resources.
    /// Each icon is a rounded tile in the command's colour with a short glyph.
    /// </summary>
    internal static class RibbonIcons
    {
        public static BitmapSource Create(string glyph, Color color, int size)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                double r = size * 0.18;
                var tile = new SolidColorBrush(color);
                tile.Freeze();
                dc.DrawRoundedRectangle(tile, null, new Rect(0.5, 0.5, size - 1, size - 1), r, r);

                var typeface = new Typeface(new FontFamily("Segoe UI Symbol, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                double em = glyph.Length > 1 ? size * 0.42 : size * 0.62;
#pragma warning disable CS0618 // pixelsPerDip overload is not available on net48 for all hosts
                var text = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, em, Brushes.White);
#pragma warning restore CS0618
                dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
            }

            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }
    }
}
