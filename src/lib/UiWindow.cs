// ModUi 0.2.0 - shared settings window library (https://github.com/GreedyWolves/modui).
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
    // of settings, footer with a resize grip. What it shows comes from the sections, one per mod;
    // mods use it through UiSettingsWindow.
    public class UiWindow : GuiDialog
    {
        const string SearchKey = "search";

        readonly UiWindowSpec spec;
        readonly Func<UiSection[]> readSections;
        readonly UiIcons icons;

        UiTexts texts;
        UiPage[] pages = new UiPage[0];
        string pageKey;
        UiSection section;          // of the current page: title, icon, footer and hotkey
        readonly Dictionary<string, string> lastPages = new Dictionary<string, string>();   // by section
        // Headings of the groups folded in the menu; until the game is closed.
        readonly List<string> folded = new List<string>();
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

        // Lets the focused dialog close itself on the same hotkey (GuiDialog.OnKeyDown): the one of
        // the mod whose page is shown. The hotkey of another mod reaches that mod, which calls Toggle.
        public override string ToggleKeyCombinationCode => section?.HotkeyCode ?? spec.HotkeyCode;

        public UiWindow(ICoreClientAPI capi, UiWindowSpec spec, Func<UiSection[]> readSections) : base(capi)
        {
            this.spec = spec;
            this.readSections = readSections;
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
            UiPerf.ReportList(pageKey);
        }

        // The hotkey of a mod: opens the window on its last page, goes there from a page of another
        // mod, or closes the window. False: there are no pages of that mod.
        public bool Toggle(string sectionId)
        {
            ReadPages();
            UiPage target = null;
            lastPages.TryGetValue(sectionId, out string last);
            foreach (UiPage page in pages)
            {
                if (page.Section.Id == sectionId && (target == null || page.Key == last)) target = page;
            }
            if (target == null) return false;

            if (!IsOpened())
            {
                folded.Remove(target.Heading);
                SetPage(target);
                TryOpen();
            }
            else if (section?.Id == sectionId)
            {
                TryClose();
            }
            else
            {
                popup.Close();
                folded.Remove(target.Heading);
                OpenPage(target);
                capi.Gui.RequestFocus(this);
            }
            return true;
        }

        void SetPage(UiPage page)
        {
            pageKey = page?.Key;
            section = page?.Section;
            if (page != null) lastPages[section.Id] = pageKey;
        }

        void OpenPage(UiPage page)
        {
            UiPerf.ReportList(pageKey);
            SetPage(page);
            if (query.Length > 0) SetQuery("");
            Refresh(false);
        }

        void ReadPages()
        {
            UiSection[] sections = readSections();
            var all = new List<UiPage>();
            foreach (UiSection part in sections)
            {
                foreach (UiPage page in part.Pages)
                {
                    page.Section = part;
                    page.Heading = sections.Length > 1 ? part.Group ?? part.Texts.Title : page.Group;
                    all.Add(page);
                }
            }
            pages = all.ToArray();
            texts = spec.Texts();
        }

        // Shows the current settings again, e.g. after a value was changed outside the window.
        public void Refresh() => Refresh(true);

        void Refresh(bool keepPlace)
        {
            if (!IsOpened() || list == null) return;
            ReadPages();
            UiPage page = CurrentPage();
            SetPage(page);

            bool searching = query.Trim().Length > 0;
            menu.SetPages(pages, searching ? null : pageKey, !keepPlace);
            frame.SetTitle(section == null ? spec.Icon : section.Icon, section?.Texts ?? texts);
            frame.SetHeading(searching ? texts.Results : page?.Name ?? "", query.Length > 0);
            list.SetRows(searching ? FoundRows() : PageRows(page), keepPlace);
        }

        UiPage CurrentPage()
        {
            foreach (UiPage page in pages)
            {
                if (page.Key == pageKey) return page;
            }
            return pages.Length == 0 ? null : pages[0];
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

        static UiRow SettingRowOf(UiPage page, UiSetting setting) => new SettingRow(page.Key + "/" + setting.Id, setting);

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
                        rows.Add(new HeadingRow("page/" + page.Key, grouped && page.Heading != null ? page.Heading + " › " + page.Name : page.Name));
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
            frame = new WindowFrame(capi, ElementBounds.Fixed(0, 0, width, height), this, icons);
            menu = new SideMenu(capi, ElementBounds.Fixed(8, menuY, Theme.SideWidth - 16, middle - (menuY - Theme.TitleHeight) - 4), icons, folded, OnPageChosen);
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

        void OnPageChosen(UiPage page)
        {
            capi.Gui.PlaySound("menubutton_press");
            OpenPage(page);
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

        // Scrolls the opened options, the menu under the mouse, or the list from anywhere else over
        // the window; never reaches the hotbar behind it.
        public override void OnMouseWheel(MouseWheelEventArgs args)
        {
            if (args.IsHandled || !IsOpened() || SingleComposer == null) return;
            int x = capi.Input.MouseX, y = capi.Input.MouseY;
            if (!SingleComposer.Bounds.PointInside(x, y)) return;
#pragma warning disable 0618 // 1.23 has DeltaY instead; 1.22 only this one
            float delta = args.deltaPrecise;
#pragma warning restore 0618
            if (popup.Opened) popup.Wheel(delta);
            else if (menu.CanScroll && menu.IsPositionInside(x, y)) menu.Wheel(delta);
            else list.Wheel(delta);
            args.SetHandled(true);
        }
    }

    // The background with everything that doesn't change, the title and the footer (of the mod whose
    // page is shown), the heading of the page, and the parts the mouse can grab: title bar, closing
    // cross, clearing cross of the search, resize grip.
    class WindowFrame : GuiElement
    {
        enum Part { None, Title, Close, Clear, Grip }

        readonly UiWindow window;
        readonly UiIcons icons;

        // Title and footer have fixed sizes, so changing them never deletes a texture.
        LoadedTexture titleTexture, footerTexture, headingTexture, crossTexture, hover, outline;
        string icon, titleLook;
        UiTexts texts;
        string heading;
        bool canClear;

        Part dragged = Part.None;
        double startX, startY;          // window position or size when the drag started, GUI units
        int mouseStartX, mouseStartY;
        double newWidth, newHeight;

        public WindowFrame(ICoreClientAPI capi, ElementBounds bounds, UiWindow window, UiIcons icons)
            : base(capi, bounds)
        {
            this.window = window;
            this.icons = icons;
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
        UiRect TitleBox => new UiRect(Math.Round(S(Theme.Pad)), 0, Math.Floor(CloseBox.X - S(Theme.Pad + 8)), Math.Round(S(Theme.TitleHeight)));
        UiRect FooterBox
        {
            get
            {
                double top = Math.Round(H - S(Theme.FooterHeight));
                return new UiRect(Math.Round(S(Theme.Pad)), top, Math.Floor(W - S(Theme.Pad + Theme.GripSize + 8)), Math.Floor(H - top));
            }
        }
        UiRect HeadingBox => new UiRect(Math.Round(S(Theme.SideWidth + Theme.Pad)), Math.Round(S(Theme.TitleHeight + 6)),
            Math.Floor(W - S(Theme.SideWidth + 2 * Theme.Pad)), Math.Round(S(Theme.PageTitleHeight - 8)));

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            hover ??= Paint.Pixel(api, new double[] { 1, 1, 1, 0.1 });
            outline ??= Paint.Pixel(api, Theme.Accent);
            titleTexture ??= new LoadedTexture(api);
            footerTexture ??= new LoadedTexture(api);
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

            UiRect close = CloseBox;
            Paint.Cross(ctx, close.X + close.W / 2, close.Y + close.H / 2, S(6), Theme.Text);

            UiRect search = SearchBox;
            Paint.Box(ctx, search, Theme.Sunk, Theme.Line);
            Paint.Magnifier(ctx, search.X + S(14), search.Y + search.H / 2, S(4.5), Theme.TextDim);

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
            titleLook = null;
            if (texts != null) SetTitle(icon, texts);
        }

        // The icon, the title and the texts of the footer.
        public void SetTitle(string newIcon, UiTexts newTexts)
        {
            icon = newIcon;
            texts = newTexts;
            string look = icon + "\n" + texts.Title + "\n" + texts.FooterLeft + "\n" + texts.FooterRight;
            if (look == titleLook) return;
            titleLook = look;

            UiRect box = TitleBox;
            using (var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)box.W), Math.Max(1, (int)box.H)))
            using (var ctx = genContext(surface))
            {
                double size = S(20), x = 0;
                if (icon != null)
                {
                    icons.Draw(surface, icon, new UiRect(0, (box.H - size) / 2, size, size), Theme.Text);
                    x = size + S(10);
                }
                Paint.TextIn(ctx, Theme.Title(), texts.Title ?? "", new UiRect(x, 0, box.W - x, box.H));
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref titleTexture);
            }

            box = FooterBox;
            using (var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)box.W), Math.Max(1, (int)box.H)))
            using (var ctx = genContext(surface))
            {
                // Both texts when they fit next to each other, otherwise only the right one.
                CairoFont small = Theme.Small();
                string leftText = texts.FooterLeft ?? "", rightText = texts.FooterRight ?? "";
                double left = TextUtil.Width(small, leftText), right = TextUtil.Width(small, rightText);
                Paint.TextIn(ctx, small, rightText, new UiRect(0, 0, box.W, box.H), EnumTextOrientation.Right);
                if (left + right + S(20) <= box.W) Paint.TextIn(ctx, small, leftText, new UiRect(0, 0, left + 2, box.H));
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref footerTexture);
            }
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
            if (texts != null)
            {
                Paint.Show(api, titleTexture, OnScreen(new UiRect(TitleBox.X, TitleBox.Y, titleTexture.Width, titleTexture.Height)));
                Paint.Show(api, footerTexture, OnScreen(new UiRect(FooterBox.X, FooterBox.Y, footerTexture.Width, footerTexture.Height)));
            }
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
            titleTexture?.Dispose();
            footerTexture?.Dispose();
            headingTexture?.Dispose();
            crossTexture?.Dispose();
            hover?.Dispose();
            outline?.Dispose();
        }
    }

    // The pages on the left, drawn into one texture that changes only with the pages or the chosen
    // one. Scrolled with the wheel when there are more of them than fit. Pages of several groups:
    // each group in its own box, folded and unfolded by a click on its heading.
    class SideMenu : GuiElement
    {
        // Pixels inside the element, before scrolling.
        class Group
        {
            public string Heading;
            public string[] Lines;
            public double Top, HeadingHeight, Height;
            public bool Folded, HasCurrent;
        }

        // Top of a page in a folded group: never on the screen or under the mouse.
        const double Hidden = -1e6;

        readonly UiIcons icons;
        readonly Action<UiPage> onChosen;
        UiPage[] pages = new UiPage[0];
        double[] tops = new double[0];      // top of every page's entry, pixels inside the element
        string current, look;
        Group[] groups = new Group[0];      // none: one group only, without a heading
        readonly List<string> folded;
        double textureHeight;
        double total, scroll;
        LoadedTexture texture, hover, track, thumb;

        public SideMenu(ICoreClientAPI capi, ElementBounds bounds, UiIcons icons, List<string> folded, Action<UiPage> onChosen) : base(capi, bounds)
        {
            this.icons = icons;
            this.folded = folded;
            this.onChosen = onChosen;
        }

        // One group needs no headings.
        public static bool HasGroups(UiPage[] pages)
        {
            foreach (UiPage page in pages)
            {
                if (page.Heading != pages[0].Heading) return true;
            }
            return false;
        }

        double EntryHeight => Math.Round(scaled(Theme.TabHeight));
        double ViewHeight => Math.Floor(Bounds.InnerHeight);
        double MaxScroll => Math.Max(0, total - ViewHeight);

        public bool CanScroll => MaxScroll > 0;

        public void Wheel(float delta) => scroll = Math.Clamp(scroll - delta * scaled(40), 0, MaxScroll);

        // Scrolls to the chosen page, or to its group when that is folded.
        void ShowChosen()
        {
            int i = Array.FindIndex(pages, page => page.Key == current);
            if (i >= 0)
            {
                Group group = Array.Find(groups, g => g.HasCurrent);
                bool first = group != null && (group.Folded || i == 0 || pages[i - 1].Heading != pages[i].Heading);
                double top = first ? group.Top : tops[i];
                double bottom = group != null && group.Folded ? group.Top + group.Height : tops[i] + EntryHeight;
                if (bottom > scroll + ViewHeight) scroll = bottom - ViewHeight;
                if (top < scroll) scroll = top;
            }
            scroll = Math.Clamp(scroll, 0, MaxScroll);
        }

        public override void ComposeElements(Context ctxStatic, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            texture ??= new LoadedTexture(api);
            hover ??= Paint.Pixel(api, Theme.Hover);
            track ??= Paint.Pixel(api, Theme.ScrollTrack);
            thumb ??= Paint.Pixel(api, Theme.ScrollThumb);
            look = null;
            if (pages.Length > 0) SetPages(pages, current, true);
        }

        // chosen = null: none (search results are shown). show: scroll to the chosen page.
        public void SetPages(UiPage[] newPages, string chosen, bool show)
        {
            pages = newPages;
            current = chosen;
            string newLook = (chosen ?? "") + "\n" + string.Join("\t", folded);
            foreach (UiPage page in pages) newLook += "\n" + page.Key + "\t" + page.Name + "\t" + page.Icon + "\t" + page.Heading;
            if (newLook != look)
            {
                look = newLook;
                Measure();
                Draw();
            }
            if (show) ShowChosen();
            else scroll = Math.Clamp(scroll, 0, MaxScroll);
        }

        // The box of a group is wider than its entries by this much on each side.
        double Inset => groups.Length > 0 ? Math.Round(scaled(Theme.GroupPad)) : 0;

        void Measure()
        {
            double y = 0, space = Math.Round(scaled(2)), pad = Math.Round(scaled(Theme.GroupPad));
            CairoFont font = Theme.SmallBold();
            var found = new List<Group>();
            bool grouped = HasGroups(pages);
            Group group = null;
            tops = new double[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                if (grouped && (group == null || pages[i].Heading != group.Heading))
                {
                    if (group != null) y = group.Top + group.Height + Math.Round(scaled(Theme.GroupGap));
                    group = new Group { Heading = pages[i].Heading, Top = y, Folded = folded.Contains(pages[i].Heading) };
                    group.Lines = TextUtil.Wrap(font, group.Heading ?? "", Math.Floor(Bounds.InnerWidth) - scaled(36), 2);
                    group.HeadingHeight = Math.Round(scaled(Theme.GroupHeading)) + Math.Max(0, group.Lines.Length - 1) * Paint.LineHeight(font);
                    group.Height = group.HeadingHeight + 2 * pad;
                    y += pad + group.HeadingHeight;
                    found.Add(group);
                }
                if (group != null && pages[i].Key == current) group.HasCurrent = true;
                if (group != null && group.Folded)
                {
                    tops[i] = Hidden;
                    continue;
                }
                tops[i] = y;
                y += EntryHeight;
                if (group != null) group.Height = y + pad - group.Top;
                y += space;
            }
            groups = found.ToArray();
            total = group != null ? group.Top + group.Height : Math.Max(0, y - space);
        }

        void Draw()
        {
            double width = Math.Floor(Bounds.InnerWidth), entry = EntryHeight, inset = Inset;
            CairoFont font = Theme.SmallBold();
            double line = Paint.LineHeight(font);
            // Never smaller than before: folding would replace the texture, which is slow in game.
            textureHeight = Math.Max(textureHeight, Math.Max(total, ViewHeight));
            using (var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)width), Math.Max(1, (int)textureHeight)))
            using (var ctx = genContext(surface))
            {
                foreach (Group group in groups)
                {
                    Paint.RoundRect(ctx, 0, group.Top, width, group.Height, scaled(5));
                    Paint.Source(ctx, Theme.GroupBack);
                    ctx.Fill();
                    // Folded with the shown page inside: marked like the page would be.
                    bool marked = group.Folded && group.HasCurrent;
                    double top = group.Top + inset;
                    if (marked) Paint.Fill(ctx, Theme.Accent, inset, top, Math.Round(scaled(3)), group.HeadingHeight);
                    CairoFont headingFont = marked ? font.Clone().WithColor(Theme.Text) : font;
                    double textTop = top + (group.HeadingHeight - group.Lines.Length * line) / 2;
                    for (int k = 0; k < group.Lines.Length; k++) Paint.Text(ctx, headingFont, group.Lines[k], scaled(11), textTop + k * line);
                    Paint.Arrow(ctx, width - scaled(14), top + group.HeadingHeight / 2, scaled(4), group.Folded ? 1 : 2, Theme.TextDim);
                }
                for (int i = 0; i < pages.Length; i++)
                {
                    if (tops[i] == Hidden) continue;
                    UiPage page = pages[i];
                    double y = tops[i];
                    bool on = page.Key == current;
                    if (on)
                    {
                        Paint.Fill(ctx, Theme.AccentBack, inset, y, width - 2 * inset, entry);
                        Paint.Fill(ctx, Theme.Accent, inset, y, Math.Round(scaled(3)), entry);
                    }
                    double size = scaled(Theme.TabIcon), x = inset + scaled(11);
                    if (page.Icon != null) icons.Draw(surface, page.Icon, new UiRect(x, y + (entry - size) / 2, size, size), Theme.Text);
                    x += size + scaled(9);
                    Paint.TextIn(ctx, on ? Theme.NameBold() : Theme.Name(), page.Name, new UiRect(x, y, width - inset - x - scaled(4), entry));
                }
                api.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
            }
        }

        Group HeadingAt(int mouseX, int mouseY)
        {
            if (!IsPositionInside(mouseX, mouseY)) return null;
            double y = mouseY - Math.Round(Bounds.renderY) + Math.Round(scroll) - Inset;
            return Array.Find(groups, g => y >= g.Top && y < g.Top + g.HeadingHeight);
        }

        int PageAt(int mouseX, int mouseY)
        {
            if (!IsPositionInside(mouseX, mouseY)) return -1;
            double y = mouseY - Math.Round(Bounds.renderY) + Math.Round(scroll);
            for (int i = 0; i < tops.Length; i++)
            {
                if (y >= tops[i] && y < tops[i] + EntryHeight) return i;
            }
            return -1;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            double left = Math.Round(Bounds.renderX), top = Math.Round(Bounds.renderY) - Math.Round(scroll);
            int under = PageAt(api.Input.MouseX, api.Input.MouseY);
            Group heading = HeadingAt(api.Input.MouseX, api.Input.MouseY);
            MouseOverCursor = under >= 0 || heading != null ? "linkselect" : null;
            double inset = Inset, width = texture.Width - 2 * inset;
            api.Render.PushScissor(Bounds, true);
            Paint.Show(api, texture, new UiRect(left, top, texture.Width, texture.Height));
            if (under >= 0 && pages[under].Key != current) Paint.Show(api, hover, new UiRect(left + inset, top + tops[under], width, EntryHeight));
            if (heading != null) Paint.Show(api, hover, new UiRect(left + inset, top + heading.Top + inset, width, heading.HeadingHeight));
            api.Render.PopScissor();

            if (!CanScroll) return;
            double w = Math.Round(scaled(4)), view = ViewHeight, h = Math.Round(view * view / total);
            double x = Math.Round(Bounds.renderX + Bounds.InnerWidth) - w + Math.Round(scaled(5));
            Paint.Show(api, track, new UiRect(x, Math.Round(Bounds.renderY), w, view));
            Paint.Show(api, thumb, new UiRect(x, Math.Round(Bounds.renderY) + Math.Round((view - h) * scroll / MaxScroll), w, h));
        }

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            if (args.Handled) return;
            Group heading = HeadingAt(args.X, args.Y);
            if (heading != null)
            {
                args.Handled = true;
                if (args.Button != EnumMouseButton.Left) return;
                capi.Gui.PlaySound("menubutton_press");
                if (!folded.Remove(heading.Heading)) folded.Add(heading.Heading);
                SetPages(pages, current, false);
                return;
            }
            int page = PageAt(args.X, args.Y);
            if (page < 0) return;
            args.Handled = true;
            if (args.Button == EnumMouseButton.Left && pages[page].Key != current) onChosen(pages[page]);
        }

        public override void Dispose()
        {
            base.Dispose();
            texture?.Dispose();
            hover?.Dispose();
            track?.Dispose();
            thumb?.Dispose();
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
