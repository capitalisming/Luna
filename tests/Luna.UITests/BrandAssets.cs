using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luna.UITests;

internal static class BrandAssets
{
    public static void Export(FrameworkElement view)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 80, 96, 128, 256];
        foreach (var (name, ink, paper) in new[]
        {
            ("MoonSound", Brushes.Black, Brushes.FloralWhite),
            ("TrayDark", Brushes.White, Brushes.Transparent),
            ("TrayLight", Brushes.Black, Brushes.Transparent)
        })
        {
            using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".ico"));
            using var writer = new BinaryWriter(file);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            foreach (var size in sizes)
            {
                var mark = (Geometry)view.FindResource(size <= 48 ? "Compact" : "MoonSound");
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawRoundedRectangle(paper, null, new Rect(0, 0, size, size), size * .2, size * .2);
                    var bounds = mark.Bounds;
                    double scale = size * (paper == Brushes.Transparent ? .96 : .83) / bounds.Height;
                    context.PushTransform(new TranslateTransform((size - bounds.Width * scale) / 2 - bounds.X * scale,
                        (size - bounds.Height * scale) / 2 - bounds.Y * scale));
                    context.PushTransform(new ScaleTransform(scale, scale));
                    context.DrawGeometry(ink, null, mark);
                    context.Pop();
                    context.Pop();
                }
                var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var buffer = new MemoryStream();
                png.Save(buffer);
                writer.Write((byte)(size % 256));
                writer.Write((byte)(size % 256));
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)32);
                writer.Write((int)buffer.Length);
                writer.Write(offset);
                var position = file.Position;
                file.Position = offset;
                buffer.WriteTo(file);
                offset += (int)buffer.Length;
                file.Position = position;
            }
            file.Position = 0;
            var decoder = new IconBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (!decoder.Frames.Select(frame => frame.PixelWidth).Order().SequenceEqual(sizes))
                throw new InvalidDataException(name);
        }
    }
}
