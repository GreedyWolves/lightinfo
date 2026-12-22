using System;
using System.Collections.Generic;
using System.Globalization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace LightInfo
{
    // What a tile shows: an icon above one line of text. Redrawn only when the Key changes.
    public class TileContent
    {
        public double[] Color;          // background, RGBA
        public string Icon;             // lightinfo:textures/icons/<Icon>.svg
        public string Text;

        public string Key => string.Join("|", Icon, Text, string.Join(";", Color));
    }

    // The tile icons (SVG assets) and their width / height from the viewBox, loaded once.
    public class TileIcons
    {
        readonly ICoreClientAPI capi;
        readonly Dictionary<string, (IAsset asset, double aspect)> cache = new Dictionary<string, (IAsset, double)>();

        public TileIcons(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        public (IAsset asset, double aspect) Get(string name)
        {
            if (cache.TryGetValue(name, out var cached)) return cached;
            IAsset asset = capi.Assets.TryGet(new AssetLocation("lightinfo", "textures/icons/" + name + ".svg"));
            double aspect = 1;
            if (asset != null)
            {
                // No Regex: the game compiles source mods without System.Text.RegularExpressions.
                string text = asset.ToText();
                const string Key = "viewBox=\"";
                int start = text.IndexOf(Key, StringComparison.Ordinal);
                int end = start < 0 ? -1 : text.IndexOf('"', start + Key.Length);
                string[] parts = end < 0 ? new string[0]
                    : text.Substring(start + Key.Length, end - start - Key.Length).Split(' ');
                if (parts.Length == 4
                    && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double vw)
                    && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double vh)
                    && vw > 0 && vh > 0)
                {
                    aspect = vw / vh;
                }
            }
            else
            {
                capi.Logger.Warning("[lightinfo] icon {0} not found", name);
            }
            cache[name] = (asset, aspect);
            return (asset, aspect);
        }
    }

    // One square tile, placed and dragged on its own (DraggableHud). The same look as the compact
    // tiles of the author's mod tempstormhud 1.9.0.
    //
    // Drawn as a static custom draw. New content: ReCompose (the same texture); a new placement or
    // window size only moves it (DraggableHud.Reposition); a new composer only when the GUI scale
    // changes. Not the dynamic custom draw: it renders without premultiplied alpha (a darker
    // background), and in 1.22.7 its texture is never freed.
    public class InfoTile : DraggableHud
    {
        public const double Size = 52;
        public const double Gap = 4;
        const float FontSize = 14;
        const double IconShare = 0.62;

        readonly string composerName;
        readonly TileIcons icons;

        TileContent content;
        string contentKey;
        bool coordinatesBelow;

        public InfoTile(ICoreClientAPI capi, string name, TileIcons icons,
            EnumDialogArea area, double offX, double offY) : base(capi, area, offX, offY)
        {
            composerName = "lightinfo-tile-" + name;
            this.icons = icons;
            Recompose();
        }

        public void SetContent(TileContent newContent)
        {
            string key = newContent.Key;
            if (key == contentKey) return;
            content = newContent;
            contentKey = key;

            // Same size and place, only new content: draw it again into the composer's own texture.
            // Disposing the composer deletes its texture, which took up to 200 ms in game
            // (measured in tempstormhud).
            if (SingleComposer == null) Recompose();
            else SingleComposer.ReCompose();
        }

        // The anchor of what this tile is snapped to while dragged (null: none).
        public Func<EnumDialogArea?> SnappedAnchor;

        // Snapped to another tile: that tile's anchor, so both keep together when the window size
        // changes. Otherwise the column from the 3x3 grid, but only a top or a bottom anchor: a tile
        // below the minimap then keeps its distance from the top, as the minimap does.
        protected override EnumDialogArea DropAnchor(double centerX, double centerY, double width, double height)
        {
            EnumDialogArea? snapped = SnappedAnchor?.Invoke();
            if (snapped.HasValue) return snapped.Value;
            return Anchors[(centerY < height / 2 ? 0 : 2) * 3 + GridIndex(centerX, width)];
        }

        // See DraggableHud.DialogBounds; moves the tile only when it changes.
        public void SetCoordinatesBelow(bool below)
        {
            if (below == coordinatesBelow) return;
            coordinatesBelow = below;
            ApplyPlacement();
        }

        // A tile looks the same wherever it is: a new placement only moves it.
        protected override void ApplyPlacement() => Reposition(DialogBounds(coordinatesBelow));

        // A new window size only moves the tile (KeepOnScreen); a new GUI scale needs a new texture.
        protected override void OnLayoutChanged()
        {
            if (ScaleChanged) Recompose();
            else ApplyPlacement();
        }

        protected override void Recompose()
        {
            ElementBounds container = ElementBounds.Fixed(0, 0, Size, Size);
            SingleComposer?.Dispose();
            SingleComposer = capi.Gui.CreateCompo(composerName, DialogBounds(coordinatesBelow))
                .BeginChildElements(container)
                    .AddStaticCustomDraw(ElementBounds.Fixed(0, 0, Size, Size), Draw)
                .EndChildElements()
                .Compose();
            AfterCompose();
        }

        static double S(double v) => GuiElement.scaled(v);

        // The tile font, shrunk by the game's AutoFontSize when the line doesn't fit the width
        // (scaled pixels; AutoFontSize reads bounds.InnerWidth = absInnerWidth), never enlarged.
        static CairoFont LineFont(string text, double width)
        {
            CairoFont font = Font();
            ElementBounds fit = ElementBounds.Fixed(0, 0, 0, 0);
            fit.absInnerWidth = width;
            font.AutoFontSize(text, fit);
            return font;
        }

        static CairoFont Font() => CairoFont.WhiteSmallText().WithFontSize(FontSize).WithWeight(FontWeight.Bold);

        void Draw(Context ctx, ImageSurface surface, ElementBounds b)
        {
            TileContent t = content;
            if (t == null) return;
            long started = Perf.Start();
            double x = b.drawX, y = b.drawY, size = S(Size);

            // Background as GuiElementGameOverlay (AddGameOverlay): fill, then the border shade.
            ctx.NewPath();
            ctx.Rectangle(x, y, size, size);
            ctx.SetSourceRGBA(t.Color);
            ctx.FillPreserve();
            ctx.Operator = Operator.Atop;
            ctx.SetSourceRGBA(GuiStyle.DialogBorderColor);
            ctx.LineWidth = 2;
            ctx.Stroke();
            ctx.Operator = Operator.Over;

            FontExtents fe = Font().GetFontExtents();
            double lineH = fe.Ascent + fe.Descent;
            double pad = size * 0.08, gap = S(2);

            var (asset, aspect) = icons.Get(t.Icon);
            double iconH = Math.Min(size - 2 * pad - lineH - gap, size * IconShare);
            double iconW = iconH * aspect;
            if (iconW > size - 2 * pad)
            {
                iconW = size - 2 * pad;
                iconH = iconW / aspect;
            }
            double top = y + (size - (iconH + gap + lineH)) / 2;

            CairoFont font = LineFont(t.Text, size - 2 * pad);
            if (asset != null)
            {
                capi.Gui.DrawSvg(asset, surface, (int)Math.Round(x + (size - iconW) / 2), (int)Math.Round(top),
                    Math.Max(1, (int)Math.Round(iconW)), Math.Max(1, (int)Math.Round(iconH)),
                    ColorUtil.ColorFromRgba(font.Color));
            }

            double textW = font.GetTextExtents(t.Text).XAdvance;
            font.SetupContext(ctx);
            capi.Gui.Text.DrawTextLine(ctx, font, t.Text, x + (size - textW) / 2, top + iconH + gap);
            Perf.Stop("draw", started);
        }
    }
}
