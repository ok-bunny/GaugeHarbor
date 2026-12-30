using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Build both Windows icon resources from the shared application artwork.
static class MakeIcon
{
    static void Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        using (var original = Image.FromFile(args[0]))
        using (var output = new BinaryWriter(File.Create(Path.Combine(args[1], "app.ico"))))
        {
            var images = new byte[sizes.Length][];
            output.Write((short)0);
            output.Write((short)1);
            output.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; ++i)
            {
                int n = sizes[i];
                using (var image = new Bitmap(n, n))
                using (var stream = new MemoryStream())
                {
                    using (var g = Graphics.FromImage(image))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(original, new Rectangle(0, 0, n, n));
                    }
                    image.Save(stream, ImageFormat.Png);
                    images[i] = stream.ToArray();
                    if (n == 96) File.WriteAllBytes(Path.Combine(args[1], "logo.png"), images[i]);
                }
                output.Write((byte)n);
                output.Write((byte)n);
                output.Write((short)0);
                output.Write((short)1);
                output.Write((short)32);
                output.Write(images[i].Length);
                output.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] png in images) output.Write(png);
        }
    }
}
