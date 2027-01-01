// ModUi 0.1.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace GreedyWolves.ModUi
{
    // The opened list of options above the rest of the window. Added to the composer first (elements
    // get the mouse and the keys in that order) and drawn last (DrawOrder).
    // Its bounds are the whole window: the list has to stay inside it.
    public class Popup : GuiElement
    {
        const float Z = 120;

        LoadedTexture texture, hover, thumb;
        string[] options;
        Action<int> onSelect;
        UiRect box;
        double optionHeight, pad, scroll;
        int current;                // under the mouse or chosen with the keys
        int lastMouseX, lastMouseY;

        public Popup(ICoreClientAPI capi, ElementBounds bounds) : base(capi, bounds) { }

        public bool Opened => options != null;

        public override double DrawOrder => 1;

        public override void ComposeElements(Context ctxStatic, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            hover ??= Paint.Pixel(api, new double[] { 1, 1, 1, 0.1 });
            thumb ??= Paint.Pixel(api, Theme.ScrollThumb);
            texture ??= new LoadedTexture(api);
            Close();
        }

        double ContentHeight => options.Length * optionHeight + 2 * pad;
        double MaxScroll => Math.Max(0, ContentHeight - box.H);

        // anchor = the control on the screen, in pixels.
        public void Open(UiRect anchor, string[] newOptions, int selected, Action<int> select)
        {
            if (newOptions.Length == 0) return;
            options = newOptions;
            onSelect = select;
            current = selected;
            lastMouseX = api.Input.MouseX;
            lastMouseY = api.Input.MouseY;
            optionHeight = Math.Round(scaled(Theme.OptionHeight));
            pad = Math.Round(scaled(4));

            // Below the control, or above it when there is more room there.
            double gap = Math.Round(scaled(3)), margin = Math.Round(scaled(6));
            double windowTop = Math.Round(Bounds.renderY) + margin;
            double windowBottom = Math.Round(Bounds.renderY + Bounds.InnerHeight) - margin;
            double below = windowBottom - (anchor.Y + anchor.H + gap);
            double above = anchor.Y - gap - windowTop;
            bool up = ContentHeight > below && above > below;
            double height = Math.Min(ContentHeight, Math.Max(optionHeight + 2 * pad, up ? above : below));
            box = new UiRect(anchor.X, up ? anchor.Y - gap - height : anchor.Y + anchor.H + gap, anchor.W, height);

            Draw(selected);
            scroll = 0;
            ShowCurrent();
        }

        void Draw(int selected)
        {
            using (var surface = new ImageSurface(Format.Argb32, (int)box.W, (int)ContentHeight))
            using (var ctx = genContext(surface))
            {
                CairoFont font = Theme.Name();
                for (int i = 0; i < options.Length; i++)
                {
                    var row = new UiRect(pad, pad + i * optionHeight, box.W - 2 * pad, optionHeight);
                    if (i == selected)
                    {
                        Paint.RoundRect(ctx, row.X, row.Y, row.W, row.H, scaled(3));
                        Paint.Source(ctx, Theme.AccentBack);
                        ctx.Fill();
                    }
                    Paint.TextIn(ctx, font, options[i], new UiRect(row.X + scaled(8), row.Y, row.W - scaled(16), row.H));
                }
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
            }
            back?.Dispose();
            back = Background();
        }

        // The background doesn't scroll, so it is a texture of its own.
        LoadedTexture back;

        LoadedTexture Background()
        {
            var result = new LoadedTexture(api);
            using (var surface = new ImageSurface(Format.Argb32, (int)box.W, (int)box.H))
            using (var ctx = genContext(surface))
            {
                Paint.Box(ctx, new UiRect(0, 0, box.W, box.H), Theme.MenuBack, new double[] { 0, 0, 0, 0.6 });
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref result);
            }
            return result;
        }

        public void Close()
        {
            options = null;
            onSelect = null;
        }

        void Choose(int index)
        {
            Action<int> select = onSelect;
            Close();
            api.Gui.PlaySound("menubutton");
            select?.Invoke(index);
        }

        void ShowCurrent()
        {
            double top = pad + current * optionHeight;
            if (top - pad < scroll) scroll = top - pad;
            if (top + optionHeight + pad > scroll + box.H) scroll = top + optionHeight + pad - box.H;
            scroll = Math.Clamp(scroll, 0, MaxScroll);
        }

        int OptionAt(double x, double y)
        {
            if (!box.Contains(x, y)) return -1;
            int i = (int)Math.Floor((y - box.Y - pad + scroll) / optionHeight);
            return i >= 0 && i < options.Length ? i : -1;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            MouseOverCursor = null;
            if (!Opened) return;

            int mouseX = api.Input.MouseX, mouseY = api.Input.MouseY;
            int under = OptionAt(mouseX, mouseY);
            // The mouse takes over only when it moves, so it doesn't fight the arrow keys.
            if (under >= 0 && (mouseX != lastMouseX || mouseY != lastMouseY)) current = under;
            lastMouseX = mouseX;
            lastMouseY = mouseY;
            if (under >= 0) MouseOverCursor = "linkselect";

            Paint.Show(api, back, box, Z);
            ElementBounds clip = ElementBounds.Fixed(0, 0, 0, 0).WithEmptyParent();
            clip.absFixedX = box.X;
            clip.absFixedY = box.Y + 1;
            clip.absInnerWidth = box.W;
            clip.absInnerHeight = box.H - 2;
            api.Render.PushScissor(clip);
            Paint.Show(api, hover, new UiRect(box.X + pad, box.Y + pad + current * optionHeight - scroll, box.W - 2 * pad, optionHeight), Z + 1);
            Paint.Show(api, texture, new UiRect(box.X, box.Y - Math.Round(scroll), texture.Width, texture.Height), Z + 2);
            api.Render.PopScissor();

            if (MaxScroll > 0)
            {
                double h = Math.Round(box.H * box.H / ContentHeight), w = Math.Round(scaled(4));
                Paint.Show(api, thumb, new UiRect(box.X + box.W - w - 1, box.Y + Math.Round((box.H - h) * scroll / MaxScroll), w, h), Z + 3);
            }
        }

        // For the mouse cursor and the wheel; the clicks are handled below.
        public override bool IsPositionInside(int posX, int posY) => Opened && box.Contains(posX, posY);

        public void Wheel(float delta) => scroll = Math.Clamp(scroll - delta * optionHeight, 0, MaxScroll);

        // A click anywhere else only closes the list.
        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            if (!Opened || args.Handled) return;
            args.Handled = true;
            if (!box.Contains(args.X, args.Y))
            {
                Close();
                return;
            }
            int i = OptionAt(args.X, args.Y);
            if (i >= 0 && args.Button == EnumMouseButton.Left) Choose(i);
        }

        public override void OnKeyDown(ICoreClientAPI capi, KeyEvent args)
        {
            if (!Opened) return;
            switch (args.KeyCode)
            {
                case (int)GlKeys.Up: current = Math.Max(0, current - 1); ShowCurrent(); break;
                case (int)GlKeys.Down: current = Math.Min(options.Length - 1, current + 1); ShowCurrent(); break;
                case (int)GlKeys.Enter:
                case (int)GlKeys.KeypadEnter:
                case (int)GlKeys.Space: Choose(current); break;
                case (int)GlKeys.Tab: Close(); break;
                default: return;
            }
            args.Handled = true;
        }

        public override void Dispose()
        {
            base.Dispose();
            Close();
            texture?.Dispose();
            back?.Dispose();
            hover?.Dispose();
            thumb?.Dispose();
        }
    }
}
