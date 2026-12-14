using System;
using System.Drawing;

namespace bearlp
{
    /// <summary>Process-owned brand resources, shared by forms and image controls.</summary>
    internal static class BrandAssets
    {
        internal const string Name = "bearlp";
        internal static readonly Image LogoImage = LoadLogo();
        private static readonly Icon icon = LoadIcon();

        private static Image LoadLogo()
        {
            using (var stream = typeof(BrandAssets).Assembly.GetManifestResourceStream("bearlp.Brand.logo.png"))
            {
                if (stream == null) throw new InvalidOperationException("Brand image resource is missing.");
                using (var source = Image.FromStream(stream)) return new Bitmap(source);
            }
        }

        private static Icon LoadIcon()
        {
            using (var stream = typeof(BrandAssets).Assembly.GetManifestResourceStream("bearlp.Brand.logo.ico"))
            {
                if (stream == null) throw new InvalidOperationException("Brand icon resource is missing.");
                using (var source = new Icon(stream)) return (Icon)source.Clone();
            }
        }

        internal static Icon AppIcon() { return icon; }
    }
}
