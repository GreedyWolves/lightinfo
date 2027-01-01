// ModUi 0.2.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace GreedyWolves.ModUi
{
    // A scrolled list that draws only the visible rows. Rows are drawn into a fixed set of textures
    // of one size: the game keeps a texture whose size didn't change (LoadOrUpdateCairoTexture),
    // while deleting textures took up to 200 ms in game. So scrolling a long list costs the same
    // as a short one and never deletes anything.
    // The game's own input elements are not used inside: GuiElementTextInput turns the clipping
    // off after drawing, so the rows below it would show outside the list.
    public class RowList : GuiElement, IRowHost
    {
        class Slot
        {
            public LoadedTexture Texture;
            public UiRow Row;
            public string Look;
        }

        readonly Action onChanged;
        readonly Action<UiRect, string[], int, Action<int>> onOpenOptions;
        // The mouse belongs to something above the list (an opened list of options).
        readonly Func<bool> isCovered;

        UiRow[] rows = new UiRow[0];
        double[] tops = { 0 };          // top of every row, then the height of all; pixels
        Slot[] slots = new Slot[0];
        ImageSurface surface;
        Context context;
        LoadedTexture hover, accent, track, thumb;

        double scroll;
        int selected = -1;              // keyboard selection
        bool focusFromClick;
        bool draggingThumb;
        double dragOffset;

        public RowList(ICoreClientAPI capi, ElementBounds bounds, Action onChanged,
            Action<UiRect, string[], int, Action<int>> onOpenOptions, Func<bool> isCovered) : base(capi, bounds)
        {
            this.onChanged = onChanged;
            this.onOpenOptions = onOpenOptions;
            this.isCovered = isCovered;
        }

        public override bool Focusable => true;

        double Left => Math.Round(Bounds.renderX);
        double Top => Math.Round(Bounds.renderY);
        double ViewHeight => Math.Floor(Bounds.InnerHeight);
        // The scrollbar has its own strip on the right.
        double RowWidth => Math.Max(1, Math.Floor(Bounds.InnerWidth - scaled(Theme.ScrollWidth + 8)));
        double Total => tops[tops.Length - 1];
        double MaxScroll => Math.Max(0, Total - ViewHeight);

        // Kept by the window when it is composed again.
        public double ScrollUnits
        {
            get => scroll / scaled(1);
            set => scroll = Math.Clamp(scaled(value), 0, MaxScroll);
        }

        // keepPlace: the row at the top of the view stays there, also when rows were added above it.
        public void SetRows(UiRow[] newRows, bool keepPlace)
        {
            string anchor = null;
            double shift = 0;
            if (keepPlace && rows.Length > 0)
            {
                int first = RowAt(scroll);
                anchor = rows[first].Key;
                shift = scroll - tops[first];
            }
            string selectedKey = selected >= 0 && selected < rows.Length ? rows[selected].Key : null;

            rows = newRows;
            Measure();

            if (!keepPlace) scroll = 0;
            int place = scroll > 0 ? IndexOf(anchor) : -1;
            if (place >= 0) scroll = tops[place] + shift;
            scroll = Math.Clamp(scroll, 0, MaxScroll);
            selected = keepPlace ? IndexOf(selectedKey) : -1;
        }

        int IndexOf(string key)
        {
            if (key == null) return -1;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Key == key) return i;
            }
            return -1;
        }

        void Measure()
        {
            tops = new double[rows.Length + 1];
            double width = RowWidth, max = Math.Floor(scaled(Theme.MaxRowHeight));
            for (int i = 0; i < rows.Length; i++) tops[i + 1] = tops[i] + Math.Clamp(rows[i].Measure(width), 1, max);
        }

        // The row at a height inside the list (binary search).
        int RowAt(double y)
        {
            int low = 0, high = rows.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (tops[middle] <= y) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        public override void ComposeElements(Context ctxStatic, ImageSurface staticSurface)
        {
            Bounds.CalcWorldBounds();
            hover ??= Paint.Pixel(api, Theme.Hover);
            accent ??= Paint.Pixel(api, Theme.Accent);
            track ??= Paint.Pixel(api, Theme.ScrollTrack);
            thumb ??= Paint.Pixel(api, Theme.ScrollThumb);

            // Also called by the game when its window was resized: the old surface has to go.
            context?.Dispose();
            surface?.Dispose();
            surface = new ImageSurface(Format.Argb32, (int)RowWidth, Math.Max(1, (int)scaled(Theme.MaxRowHeight)));
            context = new Context(surface) { Antialias = Antialias.Best };
            foreach (Slot slot in slots)
            {
                slot.Row = null;
                slot.Look = null;
            }
            Measure();
            scroll = Math.Clamp(scroll, 0, MaxScroll);
        }

        // Textures for the rows that fit in the view, added when shorter rows need more of them.
        Slot SlotFor(int row, int count)
        {
            if (slots.Length < count)
            {
                // Row i always uses slot i % length, so a new length moves the rows to other slots:
                // the textures stay, their contents are compared and drawn again.
                int old = slots.Length;
                Array.Resize(ref slots, count + 2);
                for (int i = old; i < slots.Length; i++) slots[i] = new Slot { Texture = new LoadedTexture(api) };
            }
            return slots[row % slots.Length];
        }

        void DrawRow(Slot slot, int index)
        {
            UiRow row = rows[index];
            if (slot.Row == row) return;
            double height = tops[index + 1] - tops[index];
            string look = row.Key + "\n" + height + "\n" + row.Content;
            slot.Row = row;
            if (slot.Look == look) return;
            slot.Look = look;

            context.Save();
            context.Operator = Operator.Source;
            context.SetSourceRGBA(0, 0, 0, 0);
            context.Paint();
            context.Restore();
            context.Save();
            context.NewPath();
            context.Rectangle(0, 0, RowWidth, height);
            context.Clip();
            row.Draw(context, surface, RowWidth, height);
            context.Restore();
            surface.Flush();
            api.Gui.LoadOrUpdateCairoTexture(surface, false, ref slot.Texture);
            UiPerf.RowDrawn();
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (surface == null) return;
            long start = UiPerf.Start();
            double left = Left, top = Top, view = ViewHeight, width = RowWidth;
            int hovered = HoveredRow(out double mouseX, out double mouseY);
            MouseOverCursor = hovered >= 0 && rows[hovered].Hit(mouseX, mouseY, width, RowHeight(hovered)) ? "linkselect" : null;

            if (rows.Length > 0)
            {
                int first = RowAt(scroll);
                int last = first;
                while (last + 1 < rows.Length && tops[last + 1] < scroll + view) last++;

                api.Render.PushScissor(Bounds, true);
                for (int i = first; i <= last; i++)
                {
                    Slot slot = SlotFor(i, last - first + 1);
                    DrawRow(slot, i);
                    double y = top + Math.Round(tops[i] - scroll);
                    if (i == selected || i == hovered && rows[i].Interactive)
                    {
                        Paint.Show(api, hover, new UiRect(left, y, width, RowHeight(i)));
                    }
                    if (i == selected) Paint.Show(api, accent, new UiRect(left, y, Math.Round(scaled(2)), RowHeight(i)));
                    Paint.Show(api, slot.Texture, new UiRect(left, y, slot.Texture.Width, slot.Texture.Height));
                }
                api.Render.PopScissor();
            }

            if (MaxScroll > 0)
            {
                UiRect bar = ScrollBar();
                Paint.Show(api, track, bar);
                Paint.Show(api, thumb, Thumb(bar));
            }
            UiPerf.ListFrame(start);
        }

        double RowHeight(int i) => tops[i + 1] - tops[i];

        // The row under the mouse, and the mouse position inside it.
        int HoveredRow(out double x, out double y)
        {
            int mouseX = api.Input.MouseX, mouseY = api.Input.MouseY;
            x = mouseX - Left;
            y = 0;
            if (draggingThumb || isCovered() || rows.Length == 0) return -1;
            if (x < 0 || x >= RowWidth || mouseY < Top || mouseY >= Top + ViewHeight) return -1;
            double inList = mouseY - Top + scroll;
            if (inList >= Total) return -1;
            int row = RowAt(inList);
            y = inList - tops[row];
            return row;
        }

        UiRect ScrollBar()
        {
            double w = Math.Round(scaled(Theme.ScrollWidth));
            return new UiRect(Math.Round(Left + Bounds.InnerWidth - w), Top, w, ViewHeight);
        }

        UiRect Thumb(UiRect bar)
        {
            double h = Math.Round(Math.Max(scaled(24), bar.H * ViewHeight / Total));
            h = Math.Min(h, bar.H);
            return new UiRect(bar.X, bar.Y + Math.Round((bar.H - h) * (scroll / MaxScroll)), bar.W, h);
        }

        void ScrollTo(double value) => scroll = Math.Clamp(value, 0, MaxScroll);

        public void Wheel(float delta) => ScrollTo(scroll - delta * scaled(60));

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            if (args.Handled || !IsPositionInside(args.X, args.Y)) return;
            args.Handled = true;
            focusFromClick = true;
            // Back to the mouse: the keyboard keys go to the game again.
            selected = -1;
            if (args.Button != EnumMouseButton.Left) return;

            if (MaxScroll > 0 && args.X >= Left + RowWidth)
            {
                UiRect bar = ScrollBar();
                UiRect t = Thumb(bar);
                dragOffset = args.Y >= t.Y && args.Y < t.Y + t.H ? args.Y - t.Y : t.H / 2;
                draggingThumb = true;
                DragThumb(args.Y);
                return;
            }

            int row = HoveredRow(out double x, out double y);
            if (row >= 0) rows[row].Click(this, x, y, RowWidth, RowHeight(row));
        }

        void DragThumb(double mouseY)
        {
            UiRect bar = ScrollBar();
            double room = bar.H - Thumb(bar).H;
            if (room > 0) ScrollTo((mouseY - dragOffset - bar.Y) / room * MaxScroll);
        }

        public override void OnMouseMove(ICoreClientAPI capi, MouseEvent args)
        {
            if (!draggingThumb) return;
            DragThumb(args.Y);
            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI capi, MouseEvent args)
        {
            if (!draggingThumb) return;
            draggingThumb = false;
            args.Handled = true;
        }

        // Keyboard. Works only after Tab moved the focus here: after a click the keys (space, arrows)
        // stay with the game, so the player can still move with the window open.

        public override void OnFocusGained()
        {
            base.OnFocusGained();
            if (!focusFromClick) Select(0, 1);
            focusFromClick = false;
        }

        public override void OnFocusLost()
        {
            base.OnFocusLost();
            selected = -1;
            focusFromClick = false;
        }

        // The nearest row that can be changed, from a row on in a direction.
        void Select(int from, int direction)
        {
            for (int i = from; i >= 0 && i < rows.Length; i += direction)
            {
                if (!rows[i].Interactive) continue;
                selected = i;
                if (tops[i] < scroll) ScrollTo(tops[i]);
                else if (tops[i + 1] > scroll + ViewHeight) ScrollTo(tops[i + 1] - ViewHeight);
                return;
            }
        }

        public override void OnKeyDown(ICoreClientAPI capi, KeyEvent args)
        {
            if (!HasFocus || selected < 0 || selected >= rows.Length) return;
            switch (args.KeyCode)
            {
                case (int)GlKeys.Up: Select(selected - 1, -1); break;
                case (int)GlKeys.Down: Select(selected + 1, 1); break;
                case (int)GlKeys.PageUp: MovePage(-1); break;
                case (int)GlKeys.PageDown: MovePage(1); break;
                case (int)GlKeys.Left: rows[selected].Step(this, -1); break;
                case (int)GlKeys.Right: rows[selected].Step(this, 1); break;
                case (int)GlKeys.Enter:
                case (int)GlKeys.KeypadEnter:
                case (int)GlKeys.Space:
                    rows[selected].Activate(this, RowWidth, RowHeight(selected));
                    break;
                default: return;
            }
            args.Handled = true;
        }

        void MovePage(int direction)
        {
            double y = Math.Clamp(tops[selected] + direction * ViewHeight, 0, Math.Max(0, Total - 1));
            int target = RowAt(y);
            int before = selected;
            Select(target, direction);
            // No row to change further on: the last one before the end.
            if (selected == before) Select(target, -direction);
        }

        // IRowHost

        public void PlaySound(string name) => api.Gui.PlaySound(name);

        public void Changed() => onChanged();

        public void OpenOptions(UiRow row, UiRect box, string[] options, int selectedOption, Action<int> onSelect)
        {
            int i = Array.IndexOf(rows, row);
            if (i < 0) return;
            box.X += Left;
            box.Y += Top + Math.Round(tops[i] - scroll);
            onOpenOptions(box, options, selectedOption, onSelect);
        }

        public override void Dispose()
        {
            base.Dispose();
            foreach (Slot slot in slots) slot.Texture.Dispose();
            slots = new Slot[0];
            context?.Dispose();
            surface?.Dispose();
            context = null;
            surface = null;
            hover?.Dispose();
            accent?.Dispose();
            track?.Dispose();
            thumb?.Dispose();
        }
    }
}
