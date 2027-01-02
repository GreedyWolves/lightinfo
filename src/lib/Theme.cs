// ModUi 0.2.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using System.Collections.Generic;
using System.Globalization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace GreedyWolves.ModUi
{
    public static class UiInfo
    {
        public const string Version = "0.2.0";
    }

    // The only place with colors, sizes and fonts. Sizes are in GUI units.
    public static class Theme
    {
        public static readonly double[] Text = Rgb(239, 230, 214);
        public static readonly double[] TextDim = Rgb(185, 171, 149);
        public static readonly double[] Accent = Rgb(163, 181, 99);
        public static readonly double[] AccentBack = Rgb(122, 138, 74, 0.42);
        public static readonly double[] SwitchOn = Rgb(139, 156, 79);
        public static readonly double[] SwitchOff = Rgb(0, 0, 0, 0.4);
        public static readonly double[] KnobOn = Rgb(255, 255, 255);
        public static readonly double[] KnobOff = Rgb(203, 189, 166);
        public static readonly double[] Line = Rgb(255, 255, 255, 0.12);
        public static readonly double[] RowLine = Rgb(255, 255, 255, 0.07);
        public static readonly double[] Sunk = Rgb(0, 0, 0, 0.28);
        public static readonly double[] Hover = Rgb(255, 255, 255, 0.06);
        public static readonly double[] SideBack = Rgb(0, 0, 0, 0.10);
        public static readonly double[] GroupBack = Rgb(0, 0, 0, 0.24);
        public static readonly double[] WindowTint = Rgb(54, 42, 31, 0.80);
        public static readonly double[] WindowBorder = Rgb(42, 32, 24);
        public static readonly double[] MenuBack = Rgb(59, 46, 34);
        public static readonly double[] ScrollTrack = Rgb(0, 0, 0, 0.2);
        public static readonly double[] ScrollThumb = Rgb(160, 138, 108);
        public const double LockedAlpha = 0.45;

        public const double DefaultWidth = 760, DefaultHeight = 500;
        public const double MinWidth = 560, MinHeight = 330;
        public const double TitleHeight = 44, FooterHeight = 34, SideWidth = 196;
        public const double Pad = 14, SearchHeight = 30, PageTitleHeight = 40;
        public const double TabHeight = 32, TabIcon = 18;
        // A group of pages in the side menu: height of a one-line heading, space inside the box and
        // between two boxes.
        public const double GroupHeading = 26, GroupPad = 4, GroupGap = 10;
        public const double ControlWidth = 216, ControlHeight = 30;
        public const double SwitchWidth = 42, SwitchHeight = 22;
        public const double ScrollWidth = 6, GripSize = 16;
        // Every row texture has this height, so textures are reused instead of being deleted.
        public const double MaxRowHeight = 96;
        public const double OptionHeight = 28;

        public static CairoFont Font(double size, double[] color, bool bold = false)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithFontSize((float)size).WithColor(color);
            return bold ? font.WithWeight(FontWeight.Bold) : font;
        }

        public static CairoFont Title() => Font(17, Text, true);
        public static CairoFont Name() => Font(15, Text);
        public static CairoFont NameBold() => Font(15, Text, true);
        public static CairoFont Small() => Font(13, TextDim);
        public static CairoFont SmallBold() => Font(13, TextDim, true);

        static double[] Rgb(int r, int g, int b, double a = 1) => new[] { r / 255.0, g / 255.0, b / 255.0, a };
    }

    // A rectangle in screen (or texture) pixels.
    public struct UiRect
    {
        public double X, Y, W, H;

        public UiRect(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }

        public bool Contains(double x, double y) => x >= X && x < X + W && y >= Y && y < Y + H;
    }

    // Drawing helpers. All coordinates are pixels; S converts from GUI units.
    public static class Paint
    {
        public static double S(double units) => GuiElement.scaled(units);

        // Own path instead of GuiElement.RoundRectangle: that one scales the radius differently in 1.23.
        public static void RoundRect(Context ctx, double x, double y, double w, double h, double radius)
        {
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            ctx.NewPath();
            ctx.Arc(x + w - r, y + r, r, -Math.PI / 2, 0);
            ctx.Arc(x + w - r, y + h - r, r, 0, Math.PI / 2);
            ctx.Arc(x + r, y + h - r, r, Math.PI / 2, Math.PI);
            ctx.Arc(x + r, y + r, r, Math.PI, Math.PI * 1.5);
            ctx.ClosePath();
        }

        public static void Fill(Context ctx, double[] color, double x, double y, double w, double h)
        {
            ctx.NewPath();
            ctx.Rectangle(x, y, w, h);
            Source(ctx, color);
            ctx.Fill();
        }

        // A rounded box with a thin border, e.g. behind the search field and the choice controls.
        public static void Box(Context ctx, UiRect r, double[] back, double[] border, double alpha = 1)
        {
            RoundRect(ctx, r.X + 0.5, r.Y + 0.5, r.W - 1, r.H - 1, S(5));
            Source(ctx, back, alpha);
            ctx.FillPreserve();
            Source(ctx, border, alpha);
            ctx.LineWidth = 1;
            ctx.Stroke();
        }

        public static void Source(Context ctx, double[] c, double alpha = 1) => ctx.SetSourceRGBA(c[0], c[1], c[2], c[3] * alpha);

        public static double LineHeight(CairoFont font)
        {
            FontExtents e = font.GetFontExtents();
            return Math.Ceiling(e.Ascent + e.Descent);
        }

        // One line of text, top = the top of the line.
        public static void Text(Context ctx, CairoFont font, string text, double x, double top)
        {
            font.SetupContext(ctx);
            ctx.MoveTo(Math.Round(x), Math.Round(top + ctx.FontExtents.Ascent));
            ctx.ShowText(text);
            ctx.NewPath();
        }

        // One line of text in the middle of the height of a box, shortened to fit its width.
        public static void TextIn(Context ctx, CairoFont font, string text, UiRect box, EnumTextOrientation align = EnumTextOrientation.Left)
        {
            text = TextUtil.Shorten(font, text, box.W);
            double x = box.X;
            if (align != EnumTextOrientation.Left)
            {
                double free = Math.Max(0, box.W - TextUtil.Width(font, text));
                x += align == EnumTextOrientation.Center ? free / 2 : free;
            }
            Text(ctx, font, text, x, box.Y + (box.H - LineHeight(font)) / 2);
        }

        // An arrow head around a center: direction 0 = left, 1 = right, 2 = down.
        public static void Arrow(Context ctx, double cx, double cy, double size, int direction, double[] color, double alpha = 1)
        {
            double a = size, b = size / 2;
            ctx.NewPath();
            if (direction == 2)
            {
                ctx.MoveTo(cx - a, cy - b);
                ctx.LineTo(cx, cy + b);
                ctx.LineTo(cx + a, cy - b);
            }
            else
            {
                double d = direction == 0 ? 1 : -1;
                ctx.MoveTo(cx + d * b, cy - a);
                ctx.LineTo(cx - d * b, cy);
                ctx.LineTo(cx + d * b, cy + a);
            }
            Line(ctx, color, S(1.6), alpha);
        }

        public static void Cross(Context ctx, double cx, double cy, double size, double[] color)
        {
            ctx.NewPath();
            ctx.MoveTo(cx - size, cy - size);
            ctx.LineTo(cx + size, cy + size);
            ctx.MoveTo(cx + size, cy - size);
            ctx.LineTo(cx - size, cy + size);
            Line(ctx, color, S(1.6));
        }

        public static void Magnifier(Context ctx, double cx, double cy, double radius, double[] color)
        {
            ctx.NewPath();
            ctx.Arc(cx - radius * 0.3, cy - radius * 0.3, radius, 0, Math.PI * 2);
            ctx.MoveTo(cx + radius * 0.45, cy + radius * 0.45);
            ctx.LineTo(cx + radius * 1.4, cy + radius * 1.4);
            Line(ctx, color, S(1.5));
        }

        public static void Line(Context ctx, double[] color, double width, double alpha = 1)
        {
            Source(ctx, color, alpha);
            ctx.LineWidth = width;
            ctx.Stroke();
        }

        // A 1x1 texture of one color, stretched when rendered (hover, scrollbar, outlines).
        public static LoadedTexture Pixel(ICoreClientAPI capi, double[] color)
        {
            var texture = new LoadedTexture(capi);
            using (var surface = new ImageSurface(Format.Argb32, 1, 1))
            using (var ctx = new Context(surface))
            {
                Source(ctx, color);
                ctx.Operator = Operator.Source;
                ctx.Paint();
                capi.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
            }
            return texture;
        }

        public static void Show(ICoreClientAPI capi, LoadedTexture texture, UiRect r, float z = 50)
        {
            capi.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, r.X, r.Y, r.W, r.H, z);
        }

        // A frame of lines around a rectangle, drawn inside it.
        public static void ShowOutline(ICoreClientAPI capi, LoadedTexture pixel, UiRect r, double line, float z)
        {
            Show(capi, pixel, new UiRect(r.X, r.Y, r.W, line), z);
            Show(capi, pixel, new UiRect(r.X, r.Y + r.H - line, r.W, line), z);
            Show(capi, pixel, new UiRect(r.X, r.Y + line, line, r.H - 2 * line), z);
            Show(capi, pixel, new UiRect(r.X + r.W - line, r.Y + line, line, r.H - 2 * line), z);
        }
    }

    // SVG icons of the mod ("domain:textures/icons/x.svg") with their width / height, loaded once.
    public class UiIcons
    {
        readonly ICoreClientAPI capi;
        readonly Dictionary<string, (IAsset asset, double aspect)> cache = new Dictionary<string, (IAsset, double)>();

        public UiIcons(ICoreClientAPI capi) { this.capi = capi; }

        // Fits the icon into the box, centered.
        public void Draw(ImageSurface surface, string path, UiRect box, double[] color)
        {
            if (path == null) return;
            var (asset, aspect) = Get(path);
            if (asset == null) return;
            double w = box.W, h = w / aspect;
            if (h > box.H)
            {
                h = box.H;
                w = h * aspect;
            }
            capi.Gui.DrawSvg(asset, surface, (int)Math.Round(box.X + (box.W - w) / 2), (int)Math.Round(box.Y + (box.H - h) / 2),
                Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)), ColorUtil.ColorFromRgba(color));
        }

        (IAsset asset, double aspect) Get(string path)
        {
            if (cache.TryGetValue(path, out var known)) return known;
            IAsset asset = capi.Assets.TryGet(new AssetLocation(path));
            double aspect = 1;
            if (asset != null)
            {
                // No Regex: the game compiles source mods without System.Text.RegularExpressions.
                string text = asset.ToText();
                const string Key = "viewBox=\"";
                int start = text.IndexOf(Key, StringComparison.Ordinal);
                int end = start < 0 ? -1 : text.IndexOf('"', start + Key.Length);
                string[] parts = end < 0 ? new string[0] : text.Substring(start + Key.Length, end - start - Key.Length).Split(' ');
                if (parts.Length == 4
                    && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
                    && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double h)
                    && w > 0 && h > 0)
                {
                    aspect = w / h;
                }
            }
            else
            {
                capi.Logger.Warning("[modui] icon {0} not found", path);
            }
            cache[path] = (asset, aspect);
            return (asset, aspect);
        }
    }
}
