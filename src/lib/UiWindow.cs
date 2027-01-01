// ModUi 0.1.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace GreedyWolves.ModUi
{
    // The settings window: title bar (drag to move), side menu with a search field, a scrolled list
    // of settings, footer with a resize grip. What it shows comes from UiWindowSpec.
    public class UiWindow : GuiDialog
    {
        const string SearchKey = "search";

        readonly UiWindowSpec spec;
        readonly UiIcons icons;

        UiTexts texts;
        UiPage[] pages = new UiPage[0];
        string pageId;
        string query = "";
        bool settingUp;             // the search text set from code, not typed

        Popup popup;
        WindowFrame frame;
        SideMenu menu;
        RowList list;

        // Size used now (GUI units): the stored one, limited to the screen.
        double width, height;
        float composedScale;
        int composedFrameWidth, composedFrameHeight;

        // Lets the focused dialog close itself on the same hotkey (GuiDialog.OnKeyDown).
        public override string ToggleKeyCombinationCode => spec.HotkeyCode;

        public UiWindow(ICoreClientAPI capi, UiWindowSpec spec) : base(capi)
        {
            this.spec = spec;
            icons = new UiIcons(capi);
            spec.Placement.Validate();
        }

        static double Scale => RuntimeEnv.GUIScale > 0 ? RuntimeEnv.GUIScale : 1;
        double ScreenWidth => capi.Render.FrameWidth / Scale;
        double ScreenHeight => capi.Render.FrameHeight / Scale;

        public override void OnGuiOpened()
        {
            // Composed on every opening, so it always shows the current settings and language.
            query = "";
            long start = UiPerf.Start();
            Compose(0);
            UiPerf.Report("window opened", start);
            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            popup?.Close();
            frame?.StopDragging();
            UiPerf.ReportList(pageId);
        }

        // Shows the current settings again, e.g. after a value was changed outside the window.
        public void Refresh() => Refresh(true);

        void Refresh(bool keepPlace)
        {
            if (!IsOpened() || list == null) return;
            texts = spec.Texts();
            pages = spec.Pages();
            UiPage page = CurrentPage();

            bool searching = query.Trim().Length > 0;
            menu.SetPages(pages, searching ? null : page?.Id);
            frame.SetHeading(searching ? texts.Results : page?.Name ?? "", query.Length > 0);
            list.SetRows(searching ? FoundRows() : PageRows(page), keepPlace);
        }

        UiPage CurrentPage()
        {
            foreach (UiPage page in pages)
            {
                if (page.Id == pageId) return page;
            }
            if (pages.Length == 0) return null;
            pageId = pages[0].Id;
            return pages[0];
        }

        static UiRow[] PageRows(UiPage page)
        {
            if (page == null) return new UiRow[0];
            int count = page.Settings.Length, more = page.Rows?.Length ?? 0;
            var rows = new UiRow[count + more];
            for (int i = 0; i < count; i++) rows[i] = SettingRowOf(page, page.Settings[i]);
            if (more > 0) Array.Copy(page.Rows, 0, rows, count, more);
            return rows;
        }

        static UiRow SettingRowOf(UiPage page, UiSetting setting) => new SettingRow(page.Id + "/" + setting.Id, setting);

        // Matching settings of all pages, each page under its own heading.
        UiRow[] FoundRows()
        {
            var rows = new List<UiRow>();
            bool grouped = SideMenu.HasGroups(pages);
            foreach (UiPage page in pages)
            {
                bool heading = false;
                foreach (UiSetting setting in page.Settings)
                {
                    if (!TextUtil.Matches(setting.Name + " " + setting.Description, query)) continue;
                    if (!heading)
                    {
                        rows.Add(new HeadingRow("page/" + page.Id, grouped && page.Group != null ? page.Group + " › " + page.Name : page.Name));
                        heading = true;
                    }
                    rows.Add(SettingRowOf(page, setting));
                }
            }
            // Replace, not string.Format: the searched text may contain braces.
            if (rows.Count == 0) rows.Add(new MessageRow("none", texts.NoResults.Replace("{0}", query.Trim())));
            return rows.ToArray();
        }

        void Compose(double scrollUnits)
        {
            bool searchFocused = SingleComposer?.GetTextInput(SearchKey)?.HasFocus == true;
            texts = spec.Texts();

            composedScale = RuntimeEnv.GUIScale;
            composedFrameWidth = capi.Render.FrameWidth;
            composedFrameHeight = capi.Render.FrameHeight;
            LimitSize(spec.Placement.Width, spec.Placement.Height, out width, out height);

            double middle = height - Theme.TitleHeight - Theme.FooterHeight;
            double mainX = Theme.SideWidth, mainWidth = width - mainX;
            double searchY = Theme.TitleHeight + 10;
            double menuY = searchY + Theme.SearchHeight + 8;
            double listY = Theme.TitleHeight + Theme.PageTitleHeight;

            ElementBounds window = ElementBounds.Fixed(0, 0, width, height);
            popup = new Popup(capi, ElementBounds.Fixed(0, 0, width, height));
            frame = new WindowFrame(capi, ElementBounds.Fixed(0, 0, width, height), this, icons, spec.Icon, texts);
            menu = new SideMenu(capi, ElementBounds.Fixed(8, menuY, Theme.SideWidth - 16, middle - (menuY - Theme.TitleHeight) - 4), icons, OnPageChosen);
            list = new RowList(capi, ElementBounds.Fixed(mainX + Theme.Pad, listY, mainWidth - Theme.Pad - 8, middle - Theme.PageTitleHeight - 6),
                Refresh, popup.Open, () => popup.Opened || frame.Dragging);
            // Between the magnifier and the clearing cross, which belong to the frame.
            var search = new SearchInput(capi, ElementBounds.Fixed(8 + 26, searchY + 1, Theme.SideWidth - 16 - 26 - 26, Theme.SearchHeight - 2), OnSearch);

            SingleComposer?.Dispose();
            GuiComposer composer = capi.Gui.CreateCompo(spec.ComposerName, window);
            // This order is the order of the mouse and key events.
            composer.AddInteractiveElement(popup, "popup");
            composer.AddInteractiveElement(frame, "frame");
            composer.AddInteractiveElement(search, SearchKey);
            composer.AddInteractiveElement(list, "list");
            composer.AddInteractiveElement(menu, "menu");
            // No element focused: the keys stay with the game until the player clicks the search field.
            SingleComposer = composer.Compose(false);
            Place(ScreenWidth / 2 + spec.Placement.X - width / 2, ScreenHeight / 2 + spec.Placement.Y - height / 2);

            settingUp = true;
            search.SetPlaceHolderText(TextUtil.Shorten(search.Font, texts.Search, search.Bounds.InnerWidth - GuiElement.scaled(6)));
            if (query.Length > 0) search.SetValue(query);
            settingUp = false;
            if (searchFocused) composer.FocusElement(search.TabIndex);

            Refresh(false);
            list.ScrollUnits = scrollUnits;
        }

        void OnPageChosen(string id)
        {
            capi.Gui.PlaySound("menubutton_press");
            UiPerf.ReportList(pageId);
            pageId = id;
            if (query.Length > 0) SetQuery("");
            Refresh(false);
        }

        void OnSearch(string text)
        {
            if (settingUp || text == query) return;
            query = text;
            Refresh(false);
        }

        void SetQuery(string text)
        {
            query = text;
            settingUp = true;
            SingleComposer.GetTextInput(SearchKey).SetValue(text);
            settingUp = false;
        }

        internal void ClearSearch()
        {
            SetQuery("");
            Refresh(false);
        }

        // Size and position.

        void LimitSize(double w, double h, out double limitedWidth, out double limitedHeight)
        {
            limitedWidth = Math.Round(Math.Min(Math.Max(w, Theme.MinWidth), Math.Max(100, ScreenWidth)));
            limitedHeight = Math.Round(Math.Min(Math.Max(h, Theme.MinHeight), Math.Max(100, ScreenHeight)));
        }

        // Puts the top left corner at a point (GUI units), with the whole window on the screen.
        void Place(double x, double y)
        {
            ElementBounds b = SingleComposer.Bounds;
            x = Math.Clamp(x, 0, Math.Max(0, ScreenWidth - width));
            y = Math.Clamp(y, 0, Math.Max(0, ScreenHeight - height));
            // On whole pixels, so the textures stay sharp and in line with the background. The small
            // addition keeps the game's rounding down from losing a pixel.
            b.Alignment = EnumDialogArea.None;
            b.fixedX = (Math.Round(x * Scale) + 0.01) / Scale;
            b.fixedY = (Math.Round(y * Scale) + 0.01) / Scale;
            b.fixedOffsetX = b.fixedOffsetY = 0;
            b.absMarginX = b.absMarginY = 0;
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();
        }

        internal double X => SingleComposer.Bounds.absX / Scale;
        internal double Y => SingleComposer.Bounds.absY / Scale;
        internal double CurrentWidth => width;
        internal double CurrentHeight => height;

        internal void MoveTo(double x, double y) => Place(x, y);

        internal void MoveFinished()
        {
            StorePosition(X, Y);
            spec.PlacementChanged?.Invoke();
        }

        void StorePosition(double x, double y)
        {
            spec.Placement.X = Math.Round(x + width / 2 - ScreenWidth / 2);
            spec.Placement.Y = Math.Round(y + height / 2 - ScreenHeight / 2);
        }

        // The size while the grip is dragged: at least the minimum, at most up to the screen edge.
        internal void LimitResize(ref double w, ref double h)
        {
            LimitSize(w, h, out w, out h);
            w = Math.Max(Math.Min(w, Math.Floor(ScreenWidth - X)), Math.Min(Theme.MinWidth, width));
            h = Math.Max(Math.Min(h, Math.Floor(ScreenHeight - Y)), Math.Min(Theme.MinHeight, height));
        }

        // Composed again once, after the grip is released. Run by the window itself on the next
        // frame: composing replaces the elements, which are still handling the mouse event now.
        internal void ResizeTo(double w, double h)
        {
            if (w == width && h == height) return;
            double x = X, y = Y;
            width = w;
            height = h;
            spec.Placement.Width = w;
            spec.Placement.Height = h;
            StorePosition(x, y);
            resized = true;
            spec.PlacementChanged?.Invoke();
        }

        bool resized;

        public override void OnFinalizeFrame(float dt)
        {
            base.OnFinalizeFrame(dt);
            if (!IsOpened() || capi.Render.FrameWidth == 0 || capi.Render.FrameHeight == 0) return;
            // The API has no event for a new GUI scale or window size.
            if (resized || RuntimeEnv.GUIScale != composedScale
                || capi.Render.FrameWidth != composedFrameWidth || capi.Render.FrameHeight != composedFrameHeight)
            {
                resized = false;
                long start = UiPerf.Start();
                Compose(list.ScrollUnits);
                UiPerf.Report("window composed again (new size)", start);
            }
        }

        // Input.

        // The game asks the opened dialogs one by one and, after a "true", the same place in the
        // list again, as if the dialog were gone (GuiManager.OnEscapePressed). So closing only the
        // options has to answer "false", or the same key press closes the window too.
        public override bool OnEscapePressed()
        {
            if (popup != null && popup.Opened)
            {
                popup.Close();
                return false;
            }
            return base.OnEscapePressed();
        }

        // Scrolls the opened options or the list from anywhere over the window; never reaches the
        // hotbar behind it.
        public override void OnMouseWheel(MouseWheelEventArgs args)
        {
            if (args.IsHandled || !IsOpened() || SingleComposer == null) return;
            int x = capi.Input.MouseX, y = capi.Input.MouseY;
            if (!SingleComposer.Bounds.PointInside(x, y)) return;
#pragma warning disable 0618 // 1.23 has DeltaY instead; 1.22 only this one
            float delta = args.deltaPrecise;
#pragma warning restore 0618
            if (popup.Opened) popup.Wheel(delta);
            else list.Wheel(delta);
            args.SetHandled(true);
        }
    }

    // The background with everything that doesn't change, the heading of the page, and the parts
    // the mouse can grab: title bar, closing cross, clearing cross of the search, resize grip.
    class WindowFrame : GuiElement
    {
        enum Part { None, Title, Close, Clear, Grip }

        readonly UiWindow window;
        readonly UiIcons icons;
        readonly string icon;
        readonly UiTexts texts;

        LoadedTexture headingTexture, crossTexture, hover, outline;
        string heading;
        bool canClear;

        Part dragged = Part.None;
        double startX, startY;          // window position or size when the drag started, GUI units
        int mouseStartX, mouseStartY;
        double newWidth, newHeight;

        public WindowFrame(ICoreClientAPI capi, ElementBounds bounds, UiWindow window, UiIcons icons, string icon, UiTexts texts)
            : base(capi, bounds)
        {
            this.window = window;
            this.icons = icons;
            this.icon = icon;
            this.texts = texts;
        }

        public bool Dragging => dragged != Part.None;

        public void StopDragging() => dragged = Part.None;

        static double S(double units) => scaled(units);

        // Rectangles inside the window, pixels.
        double W => Bounds.InnerWidth;
        double H => Bounds.InnerHeight;
        UiRect CloseBox => new UiRect(Math.Round(W - S(36)), Math.Round(S(8)), Math.Round(S(28)), Math.Round(S(28)));
        UiRect SearchBox => new UiRect(Math.Round(S(8)), Math.Round(S(Theme.TitleHeight + 10)),
            Math.Round(S(Theme.SideWidth - 16)), Math.Round(S(Theme.SearchHeight)));
        UiRect ClearBox => new UiRect(SearchBox.X + SearchBox.W - S(26), SearchBox.Y, S(26), SearchBox.H);
        UiRect HeadingBox => new UiRect(Math.Round(S(Theme.SideWidth + Theme.Pad)), Math.Round(S(Theme.TitleHeight + 6)),
            Math.Floor(W - S(Theme.SideWidth + 2 * Theme.Pad)), Math.Round(S(Theme.PageTitleHeight - 8)));

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            hover ??= Paint.Pixel(api, new double[] { 1, 1, 1, 0.1 });
            outline ??= Paint.Pixel(api, Theme.Accent);
            headingTexture ??= new LoadedTexture(api);
            crossTexture ??= new LoadedTexture(api);

            // The game's soil texture under a brown tint.
            ctx.NewPath();
            ctx.Rectangle(0, 0, W, H);
            fillWithPattern(api, ctx, dirtTextureName, true, false, 255, 0.5f);
            Paint.Fill(ctx, Theme.WindowTint, 0, 0, W, H);

            double titleH = Math.Round(S(Theme.TitleHeight)), footerY = Math.Round(H - S(Theme.FooterHeight));
            double sideW = Math.Round(S(Theme.SideWidth));
            Paint.Fill(ctx, Theme.SideBack, 0, titleH, sideW, footerY - titleH);
            Paint.Fill(ctx, Theme.Line, 0, titleH, W, 1);
            Paint.Fill(ctx, Theme.Line, 0, footerY, W, 1);
            Paint.Fill(ctx, Theme.Line, sideW, titleH, 1, footerY - titleH);

            double pad = S(Theme.Pad), iconSize = S(20);
            double titleX = pad;
            if (icon != null)
            {
                icons.Draw(surface, icon, new UiRect(pad, (titleH - iconSize) / 2, iconSize, iconSize), Theme.Text);
                titleX += iconSize + S(10);
            }
            Paint.TextIn(ctx, Theme.Title(), texts.Title, new UiRect(titleX, 0, CloseBox.X - titleX - S(8), titleH));
            UiRect close = CloseBox;
            Paint.Cross(ctx, close.X + close.W / 2, close.Y + close.H / 2, S(6), Theme.Text);

            UiRect search = SearchBox;
            Paint.Box(ctx, search, Theme.Sunk, Theme.Line);
            Paint.Magnifier(ctx, search.X + S(14), search.Y + search.H / 2, S(4.5), Theme.TextDim);

            // Footer: both texts when they fit next to each other, otherwise only the right one.
            CairoFont small = Theme.Small();
            double room = W - pad - S(Theme.GripSize + 8);
            double footerH = H - footerY;
            double right = TextUtil.Width(small, texts.FooterRight);
            double left = TextUtil.Width(small, texts.FooterLeft);
            Paint.TextIn(ctx, small, texts.FooterRight, new UiRect(pad, footerY, room, footerH), EnumTextOrientation.Right);
            if (left + right + S(20) <= room) Paint.TextIn(ctx, small, texts.FooterLeft, new UiRect(pad, footerY, left + 2, footerH));

            // Resize grip: three slanted lines in the corner.
            ctx.NewPath();
            for (int i = 1; i <= 3; i++)
            {
                double d = S(4) * i;
                ctx.MoveTo(W - S(3) - d, H - S(3));
                ctx.LineTo(W - S(3), H - S(3) - d);
            }
            Paint.Line(ctx, Theme.TextDim, Math.Max(1, S(1)));

            // Window border: dark outside, a thin light line inside.
            ctx.NewPath();
            ctx.Rectangle(1, 1, W - 2, H - 2);
            Paint.Line(ctx, Theme.WindowBorder, 2);
            ctx.NewPath();
            ctx.Rectangle(2.5, 2.5, W - 5, H - 5);
            Paint.Line(ctx, Theme.Line, 1);

            DrawCross();
            string current = heading;
            heading = null;
            if (current != null) SetHeading(current, canClear);
        }

        void DrawCross()
        {
            int size = Math.Max(1, (int)Math.Round(S(26)));
            using (var surface = new ImageSurface(Format.Argb32, size, size))
            using (var ctx = genContext(surface))
            {
                Paint.Cross(ctx, size / 2.0, size / 2.0, S(4), Theme.TextDim);
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref crossTexture);
            }
        }

        // The name of the page, or "search results"; clear: something is typed in the search field.
        public void SetHeading(string text, bool clear)
        {
            canClear = clear;
            if (text == heading) return;
            heading = text;
            UiRect box = HeadingBox;
            using (var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)box.W), Math.Max(1, (int)box.H)))
            using (var ctx = genContext(surface))
            {
                Paint.TextIn(ctx, Theme.Title(), text, new UiRect(0, 0, box.W, box.H));
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref headingTexture);
            }
        }

        UiRect OnScreen(UiRect r) => new UiRect(r.X + Math.Floor(Bounds.renderX), r.Y + Math.Floor(Bounds.renderY), r.W, r.H);

        Part PartAt(int mouseX, int mouseY)
        {
            double x = mouseX - Bounds.absX, y = mouseY - Bounds.absY;
            if (x < 0 || y < 0 || x > W || y > H) return Part.None;
            if (CloseBox.Contains(x, y)) return Part.Close;
            if (y < S(Theme.TitleHeight)) return Part.Title;
            if (canClear && ClearBox.Contains(x, y)) return Part.Clear;
            double grip = S(Theme.GripSize);
            return x >= W - grip && y >= H - grip ? Part.Grip : Part.None;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            UiRect box = HeadingBox;
            if (heading != null) Paint.Show(api, headingTexture, OnScreen(new UiRect(box.X, box.Y, headingTexture.Width, headingTexture.Height)));

            Part under = Dragging ? dragged : PartAt(api.Input.MouseX, api.Input.MouseY);
            MouseOverCursor = under == Part.Close || under == Part.Clear || under == Part.Grip ? "linkselect" : null;
            if (under == Part.Close) Paint.Show(api, hover, OnScreen(CloseBox));
            if (canClear)
            {
                UiRect clear = ClearBox;
                Paint.Show(api, crossTexture, OnScreen(new UiRect(Math.Round(clear.X), Math.Round(clear.Y + (clear.H - crossTexture.Height) / 2),
                    crossTexture.Width, crossTexture.Height)));
            }
            if (dragged == Part.Grip)
            {
                // Only the outline follows the mouse; the window is composed once, at the end.
                var size = new UiRect(Math.Floor(Bounds.renderX), Math.Floor(Bounds.renderY), Math.Round(S(newWidth)), Math.Round(S(newHeight)));
                Paint.ShowOutline(api, outline, size, Math.Max(2, Math.Round(S(2))), 130);
            }
        }

        // The rest of the window belongs to the other elements.
        public override bool IsPositionInside(int posX, int posY) => PartAt(posX, posY) != Part.None;

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            if (args.Handled) return;
            Part part = PartAt(args.X, args.Y);
            if (part == Part.None) return;
            args.Handled = true;
            if (args.Button != EnumMouseButton.Left) return;
            switch (part)
            {
                case Part.Close:
                    capi.Gui.PlaySound("menubutton_press");
                    window.TryClose();
                    return;
                case Part.Clear:
                    window.ClearSearch();
                    return;
            }
            dragged = part;
            mouseStartX = args.X;
            mouseStartY = args.Y;
            startX = part == Part.Title ? window.X : window.CurrentWidth;
            startY = part == Part.Title ? window.Y : window.CurrentHeight;
            newWidth = window.CurrentWidth;
            newHeight = window.CurrentHeight;
        }

        public override void OnMouseMove(ICoreClientAPI capi, MouseEvent args)
        {
            if (!Dragging) return;
            double x = startX + (args.X - mouseStartX) / scaled(1);
            double y = startY + (args.Y - mouseStartY) / scaled(1);
            if (dragged == Part.Title)
            {
                window.MoveTo(x, y);
            }
            else
            {
                window.LimitResize(ref x, ref y);
                newWidth = x;
                newHeight = y;
            }
            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI capi, MouseEvent args)
        {
            if (!Dragging) return;
            Part finished = dragged;
            bool moved = args.X != mouseStartX || args.Y != mouseStartY;
            dragged = Part.None;
            args.Handled = true;
            if (!moved) return;
            if (finished == Part.Title) window.MoveFinished();
            else window.ResizeTo(newWidth, newHeight);
        }

        public override void Dispose()
        {
            base.Dispose();
            headingTexture?.Dispose();
            crossTexture?.Dispose();
            hover?.Dispose();
            outline?.Dispose();
        }
    }

    // The pages on the left, drawn into one texture that changes only with the pages or the chosen one.
    class SideMenu : GuiElement
    {
        readonly UiIcons icons;
        readonly Action<string> onChosen;
        UiPage[] pages = new UiPage[0];
        double[] tops = new double[0];      // top of every page's entry, pixels inside the element
        string current, look;
        LoadedTexture texture, hover;

        public SideMenu(ICoreClientAPI capi, ElementBounds bounds, UiIcons icons, Action<string> onChosen) : base(capi, bounds)
        {
            this.icons = icons;
            this.onChosen = onChosen;
        }

        // One group needs no headings.
        public static bool HasGroups(UiPage[] pages)
        {
            foreach (UiPage page in pages)
            {
                if (page.Group != pages[0].Group) return true;
            }
            return false;
        }

        double EntryHeight => Math.Round(scaled(Theme.TabHeight));

        public override void ComposeElements(Context ctxStatic, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            texture ??= new LoadedTexture(api);
            hover ??= Paint.Pixel(api, Theme.Hover);
            look = null;
            if (pages.Length > 0) SetPages(pages, current);
        }

        // chosen = null: none (search results are shown).
        public void SetPages(UiPage[] newPages, string chosen)
        {
            pages = newPages;
            current = chosen;
            string newLook = chosen ?? "";
            foreach (UiPage page in pages) newLook += "\n" + page.Id + "\t" + page.Name + "\t" + page.Icon + "\t" + page.Group;
            if (newLook == look) return;
            look = newLook;

            double width = Math.Floor(Bounds.InnerWidth), entry = EntryHeight, y = 0;
            bool groups = HasGroups(pages);
            tops = new double[pages.Length];
            using (var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)width), Math.Max(1, (int)Bounds.InnerHeight)))
            using (var ctx = genContext(surface))
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    UiPage page = pages[i];
                    if (groups && (i == 0 || page.Group != pages[i - 1].Group))
                    {
                        double h = Math.Round(scaled(Theme.GroupHeight));
                        Paint.TextIn(ctx, Theme.SmallBold(), page.Group ?? "", new UiRect(scaled(6), y + scaled(6), width - scaled(8), h - scaled(6)));
                        y += h;
                    }
                    tops[i] = y;
                    bool on = page.Id == chosen;
                    if (on)
                    {
                        Paint.Fill(ctx, Theme.AccentBack, 0, y, width, entry);
                        Paint.Fill(ctx, Theme.Accent, 0, y, Math.Round(scaled(3)), entry);
                    }
                    double size = scaled(Theme.TabIcon), x = scaled(11);
                    if (page.Icon != null) icons.Draw(surface, page.Icon, new UiRect(x, y + (entry - size) / 2, size, size), Theme.Text);
                    x += size + scaled(9);
                    Paint.TextIn(ctx, on ? Theme.NameBold() : Theme.Name(), page.Name, new UiRect(x, y, width - x - scaled(4), entry));
                    y += entry + Math.Round(scaled(2));
                }
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
            }
        }

        int PageAt(int mouseX, int mouseY)
        {
            if (!IsPositionInside(mouseX, mouseY)) return -1;
            double y = mouseY - Math.Round(Bounds.renderY);
            for (int i = 0; i < tops.Length; i++)
            {
                if (y >= tops[i] && y < tops[i] + EntryHeight) return i;
            }
            return -1;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            double left = Math.Round(Bounds.renderX), top = Math.Round(Bounds.renderY);
            int under = PageAt(api.Input.MouseX, api.Input.MouseY);
            MouseOverCursor = under >= 0 ? "linkselect" : null;
            if (under >= 0 && pages[under].Id != current)
            {
                Paint.Show(api, hover, new UiRect(left, top + tops[under], texture.Width, EntryHeight));
            }
            Paint.Show(api, texture, new UiRect(left, top, texture.Width, texture.Height));
        }

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            if (args.Handled) return;
            int page = PageAt(args.X, args.Y);
            if (page < 0) return;
            args.Handled = true;
            if (args.Button == EnumMouseButton.Left && pages[page].Id != current) onChosen(pages[page].Id);
        }

        public override void Dispose()
        {
            base.Dispose();
            texture?.Dispose();
            hover?.Dispose();
        }
    }

    // The game's text field without its own box: the window draws one around the field and its icons.
    class SearchInput : GuiElementTextInput
    {
        public SearchInput(ICoreClientAPI capi, ElementBounds bounds, Action<string> onChanged)
            : base(capi, bounds, onChanged, Theme.Name()) { }

        public override void ComposeTextElements(Context ctx, ImageSurface surface)
        {
            // The base method also creates textures the field needs, so it runs on a throwaway surface.
            using (var unused = new ImageSurface(Format.Argb32, 1, 1))
            using (var unusedContext = new Context(unused))
            {
                base.ComposeTextElements(unusedContext, unused);
            }
            // Without the lighter background of a focused field, which would end before the icons.
            highlightTexture.Dispose();
            highlightTexture = Paint.Pixel(api, new double[] { 0, 0, 0, 0 });
        }
    }
}
