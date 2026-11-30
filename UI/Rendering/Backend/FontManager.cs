using System.Reflection;
using System.Text;
using OpenTK.Mathematics;
using Typography.OpenFont;
using static StbTrueTypeSharp.StbTrueType;
using OTK.LiteUI.UI.Utilities;

namespace OTK.LiteUI.UI.Rendering.Backend
{
    /// <summary>
    /// Stores a font atlas and the glyph metrics required to render text.
    /// </summary>
    public class FontData
    {
        /// <summary>
        /// The texture atlas containing the font's glyphs.
        /// </summary>
        public ImageData Bitmap { get; set; } = new();

        /// <summary>
        /// Maps each character to its normalized texture coordinates in the atlas,
        /// represented as left, bottom, right, and top.
        /// </summary>
        public Dictionary<char, Vector4> GlyphUVs = new();

        /// <summary>
        /// Maps each character to its pixel bounds within the font atlas,
        /// represented as left, bottom, right, and top.
        /// </summary>
        public Dictionary<char, Vector4> GlyphBounds = new();

        /// <summary>
        /// maps horizontal advances for each glyph
        /// </summary>
        public Dictionary<char, float> GlyphAdvances = new();

        /// <summary>
        /// Maps each character to its rendering offset from the glyph's origin.
        /// </summary>
        public Dictionary<char, Vector2> Offsets = new();

        /// <summary>
        /// Maps character pairs to their kerning adjustment.
        /// </summary>
        public Dictionary<(char, char), float> Kerning = new();

        /// <summary>
        /// The pixel height of the reference glyph used to normalize font measurements.
        /// </summary>
        public float ScaleFactor = 1;
    }
}

namespace OTK.LiteUI.UI.Rendering.Backend
{
    /// <summary>
    /// Loads font files, generates font atlases and glyph metrics, and manages
    /// font data for use by text-rendering components.
    /// </summary>
    public class FontManager
    {
        private const float INF = 1e20f;
        internal Dictionary<string, FontData> Fonts = new();

        /// <summary>
        /// This is set whenever LoadFont is called for the first time. Used by Label as a way to avoid having to manually set its font every time. 
        /// </summary>
        public string DefaultFontKey { get; private set; } = "";

        /// <summary>
        /// Generates relevant FontData based on the provided parameters and stores it for access by Label.
        /// </summary>
        /// <param name="manager">The TextureManager that handles the generated font atlas.</param>
        /// <param name="filePath">The path to the .ttf font file you want to load.</param>
        /// <param name="enableKerning">enables kerning to be retrieved from the legacy kern table if true, or sets it to zero if false</param>
        /// <param name="fontSize">The desired pixel height of each glyph when baked.</param>
        /// <param name="resolution">The total width and height in pixels of the generated font atlas texture.</param>
        /// <param name="firstChar">The first Unicode character to include in the generated font atlas. 
        /// Only characters from firstChar to lastChar (inclusive) will be baked.</param>
        /// <param name="lastChar">The last Unicode character to include in the generated font atlas. 
        /// Only characters from firstChar to lastChar (inclusive) will be baked.</param>
        /// <exception cref="Exception">Thrown if baking the bitmap fails</exception>
        public void LoadFont(TextureManager manager, string filePath, bool enableKerning, int fontSize = 32, TextureResolution resolution = TextureResolution.R512, char firstChar = ' ', char lastChar = '~')
        {
            var bytes = ResourceIO.GetBytes(filePath);
            if (bytes is null)
            {
                return;
            }
            byte[] ttf = bytes;
            int numChars = lastChar - firstChar + 1;
            stbtt_bakedchar[] bakedChars = new stbtt_bakedchar[lastChar - firstChar + 1];
            int atlasSize = TextureManager.FindResolution(resolution);
            byte[] bitmap = new byte[atlasSize * atlasSize];

            var result = stbtt_BakeFontBitmap(ttf, 0, fontSize, bitmap, atlasSize, atlasSize, firstChar, numChars, bakedChars);
            if (!result)
                throw new Exception("Font Baking failed");

            Dictionary<char, Vector4> glyphUVData = new();
            Dictionary<char, Vector4> glyphBoundsData = new();
            Dictionary<char, Vector2> offsets = new();
            Dictionary<char, float> glyphAdvances = new();
            for (int i = 0; i < numChars; i++)
            {
                var bc1 = bakedChars[i];
                var inset = 0.00f;
                float UVLeft = (bc1.x0 + inset) / (float)atlasSize;
                float UVTop = (bc1.y0 - inset) / (float)atlasSize;
                float UVRight = (bc1.x1 - inset) / (float)atlasSize;
                float UVBottom = (bc1.y1 + inset) / (float)atlasSize;
                Vector4 glyphUVs = new(UVLeft, UVTop, UVRight, UVBottom);
                Vector4 glyphBounds = new(bc1.x0, bc1.y0, bc1.x1, bc1.y1);
                glyphUVData.Add((char)(firstChar + i), glyphUVs);
                glyphBoundsData.Add((char)(firstChar + i), glyphBounds);
                offsets.Add((char)(firstChar + i), new Vector2(bc1.xoff, bc1.yoff));
                glyphAdvances.Add((char)(firstChar + i), bc1.xadvance);
                Console.WriteLine($"character: {(char)(firstChar + i)}, advance: {bc1.xadvance}");
            }

            var image = new ImageData()
            {
                Width = atlasSize,
                Height = atlasSize,
                Pixels = bitmap,
                Channels = 1
            };

            image = ConvertFromAlphaToRGBA(image);
            image.ConvertToResolution(manager.GetTextureResolution);
            string fontKey = Path.GetFileNameWithoutExtension(filePath);

            if (DefaultFontKey is "") DefaultFontKey = fontKey;

            FontData fontData = new FontData()
            {
                Bitmap = image,
                GlyphUVs = glyphUVData,
                GlyphBounds = glyphBoundsData,
                GlyphAdvances = glyphAdvances,
                Offsets = offsets,
                Kerning = GenerateKerningTable(filePath, enableKerning, firstChar, lastChar),
                ScaleFactor = bakedChars['H' - firstChar].y1 - bakedChars['H' - firstChar].y0
            };

            Fonts.Add(fontKey, fontData);
            manager.UploadTexture(image, fontKey);
        }

        private static ImageData ConvertFromAlphaToRGBA(ImageData data)
        {
            if (data.Channels != 1)
                throw new Exception("Provided bitmap has incorrect number of channels");

            byte[] pixels = new byte[data.Width * data.Height * 4];
            for (int i = 0; i < data.Pixels.Length; i++)
            {
                byte value = data.Pixels[i];
                int rgbaIndex = i * 4;

                pixels[rgbaIndex] = 255;
                pixels[rgbaIndex + 1] = 255;
                pixels[rgbaIndex + 2] = 255;
                pixels[rgbaIndex + 3] = value;
            }
            return new ImageData()
            {
                Width = data.Width,
                Height = data.Height,
                Pixels = pixels,
                Channels = 4
            };
        }

        private static ImageData ConvertToSDF(ImageData data)
        {
            int w = data.Width;
            int h = data.Height;
            int channels = data.Channels;
            int alpha = channels - 1;

            float[,] grid = new float[w, h];
            float[,] dist = new float[w, h];

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int idx = (y * w + x) * channels + alpha;
                    grid[x, y] = data.Pixels[idx] > 128 ? 0.0f : INF;
                }

            float[] f = new float[Math.Max(w, h)];
            float[] d = new float[Math.Max(w, h)];

            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++) f[y] = grid[x, y];
                DistanceTransform1D(f, h, d);
                for (int y = 0; y < h; y++) dist[x, y] = d[y];
            }

            float maxDist = 0f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) f[x] = dist[x, y];
                DistanceTransform1D(f, w, d);

                for (int x = 0; x < w; x++)
                {
                    float value = MathF.Sqrt(d[x]);
                    bool inside = grid[x, y] == 0f;
                    value = inside ? -value : value;
                    dist[x, y] = value;
                    maxDist = MathF.Max(maxDist, MathF.Abs(value));
                }
            }

            byte[] outPixels = new byte[w * h * channels];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float n = 0.5f + dist[x, y] / (2f * maxDist);
                    byte b = (byte)(Math.Clamp(n, 0f, 1f) * 255f);

                    int idx = (y * w + x) * channels;
                    for (int c = 0; c < channels; c++)
                        outPixels[idx + c] = b;
                }


            return new ImageData
            {
                Width = w,
                Height = h,
                Channels = channels,
                Pixels = outPixels
            };
        }

        static void DistanceTransform1D(float[] f, int n, float[] d)
        {
            int[] v = new int[n];
            float[] z = new float[n + 1];

            int k = 0;
            v[0] = 0;
            z[0] = -INF;
            z[1] = INF;

            for (int q = 1; q < n; q++)
            {
                float s;
                do
                {
                    int vk = v[k];
                    s = ((f[q] + q * q) - (f[vk] + vk * vk)) / (2f * (q - vk));
                    if (s <= z[k]) k--;
                }
                while (s <= z[k]);

                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = INF;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                float dx = q - v[k];
                d[q] = dx * dx + f[v[k]];
            }
        }

        private static Dictionary<(char, char), float> GenerateKerningTable(string filePath, bool enableKerning, char firstChar, char lastChar)
        {
            Dictionary<(char, char), float> kerning = new();

            using Stream? fontStream = ResourceIO.GetLoadingStream(filePath);
            if (fontStream == null)
                throw new FileNotFoundException($"Font file not found: {filePath}");

            var reader = new OpenFontReader();
            using var fs = ResourceIO.GetLoadingStream(filePath);

            Typeface typeface = reader.Read(fs);
            var gpos = typeface.GPOSTable;
            if (gpos is not null && enableKerning)
            {
                string resourceName = filePath.Contains("Italic.ttf") ? "OTK.LiteUI.Assets.Kerning.DefaultKerningItalic.txt" : "OTK.LiteUI.Assets.Kerning.DefaultKerning.txt";
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream(resourceName) ?? throw new Exception($"Resource not found: {resourceName}");
                using var resourceReader = new StreamReader(stream);

                foreach (var line in resourceReader.ReadToEnd().Split('\n'))
                {
                    var parts = line.Split(' ');
                    if (parts.Length != 3) continue;
                    if (parts[0].Length != 1 || parts[1].Length != 1) continue;
                    char leftChar = parts[0][0];
                    char rightChar = parts[1][0];
                    if (!float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float kernValue)) continue;
                    kerning.Add((leftChar, rightChar), kernValue);
                }
                return kerning;
            }
            for (char a = firstChar; a <= lastChar; a++)
            {
                for (char b = firstChar; b <= lastChar; b++)
                {
                    try
                    {
                        if (!enableKerning)
                        {
                            kerning.Add((a, b), 0);
                            continue;
                        }
                        float kernValue = typeface.GetKernDistance(typeface.GetGlyphIndex(a), typeface.GetGlyphIndex(b));
                        var hIndex = typeface.GetGlyphIndex('H');
                        float divisor = typeface.GetAdvanceWidthFromGlyphIndex(hIndex);
                        kerning.Add((a, b), kernValue / divisor);
                    }
                    catch (NullReferenceException e)
                    {
                        kerning.Add((a, b), 0);
                        Console.WriteLine($"Error accessing fallback legacy kerning table: {e.StackTrace}");
                        Console.WriteLine("Setting Glyph pair kerning to zero");
                    }
                }
            }
            return kerning;
        }

        /// <summary>
        /// Creates and saves a Kerning file. Useful for creating a backup to handle fonts without kerning data.
        /// </summary>
        /// <param name="fontPath">The path to the .ttf font file you want to extract the kerning from.</param>
        /// <param name="writePath">The path to the file you want to create.</param>
        /// <param name="firstChar">The first Unicode character to get the kerning data from</param>
        /// <param name="lastChar">The last Unicode character to get the kerning data from</param>
        public static void PopulateNewKerningFile(string fontPath, string writePath, char firstChar = ' ', char lastChar = '~')
        {
            var reader = new OpenFontReader();
            using var fs = File.OpenRead(fontPath);
            Typeface typeface = reader.Read(fs);
            var sb = new StringBuilder();
            for (char a = firstChar; a <= lastChar; a++)
            {
                for (char b = firstChar; b <= lastChar; b++)
                {
                    float kernValue = typeface.GetKernDistance(typeface.GetGlyphIndex(a), typeface.GetGlyphIndex(b));
                    var hIndex = typeface.GetGlyphIndex('H');
                    float divisor = typeface.GetAdvanceWidthFromGlyphIndex(hIndex);
                    sb.AppendLine($"{a} {b} {kernValue / divisor}");
                }
            }
            File.WriteAllText(writePath, sb.ToString());
        }
    }
}