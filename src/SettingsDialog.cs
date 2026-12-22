using System;
using Vintagestory.API.Client;
using static LightInfo.LightInfoSystem;

namespace LightInfo
{
    // Settings window, opened with the mod's hotkey. Every change is saved and applied right away.
    public class GuiDialogLightInfoSettings : GuiDialog
    {
        const double LabelWidth = 230;
        const double ControlX = 240;
        const double ControlWidth = 220;
        const double Width = ControlX + ControlWidth;
        const double RowHeight = 30;
        const double RowGap = 15;
        const int Rows = 6;
        // Left edge of the drag hint, which is right-aligned next to the close button.
        const double HintX = 100;

        readonly LightInfoSystem system;

        // Lets the focused dialog close itself on the same hotkey (GuiDialog.OnKeyDown).
        public override string ToggleKeyCombinationCode => LightInfoSystem.HotkeyCode;

        public GuiDialogLightInfoSettings(ICoreClientAPI capi, LightInfoSystem system) : base(capi)
        {
            this.system = system;
        }

        public override void OnGuiOpened()
        {
            // Composed on every opening, so it always shows the current settings and language.
            Compose();
            base.OnGuiOpened();
        }

        // Shows the current settings again (e.g. "Custom" after a tile was dragged).
        public void Refresh()
        {
            if (IsOpened()) Compose();
        }

        static double RowY(int row) => GuiStyle.TitleBarHeight + 10 + row * (RowHeight + RowGap);

        void Compose()
        {
            LightInfoConfig config = system.Config;

            double footerLineY = RowY(Rows) - 5;
            double footerTop = footerLineY + 1 + 10;
            ElementBounds footerLineBounds = ElementBounds.Fixed(0, footerLineY, Width, 1);
            // Left side, so an expanded position list doesn't cover it.
            ElementBounds closeBounds = ElementBounds.Fixed(0, footerTop, 0, 0).WithFixedPadding(10, 2);
            ElementBounds hintBounds = ElementBounds.Fixed(HintX, footerTop + 2, Width - HintX, 20);

            ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bgBounds.BothSizing = ElementSizing.FitToChildren;
            bgBounds.WithChildren(footerLineBounds, closeBounds, hintBounds);

            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterMiddle);

            SingleComposer?.Dispose();
            GuiComposer composer = capi.Gui.CreateCompo("lightinfo-settings", dialogBounds)
                .AddShadedDialogBG(bgBounds)
                .AddDialogTitleBar(L("settings-title"), () => TryClose())
                .BeginChildElements(bgBounds);

            AddSwitchRow(composer, bgBounds, 0, "settings-show", system.SetShowHud, "showhud");
            AddSwitchRow(composer, bgBounds, 1, "settings-show-room", system.SetShowRoom, "showroom");
            AddSwitchRow(composer, bgBounds, 2, "settings-show-light", system.SetShowLight, "showlight");
            AddSwitchRow(composer, bgBounds, 3, "settings-include-sunlight", system.SetIncludeSunlight, "sunlight");
            AddTargetRow(composer, bgBounds, 4);
            AddPositionRow(composer, bgBounds, 5);

            SingleComposer = composer
                    .AddStaticCustomDraw(footerLineBounds, DrawSeparator)
                    .AddSmallButton(L("settings-close"), () => TryClose(), closeBounds)
                    .AddStaticText(L("settings-drag-hint"), CairoFont.WhiteSmallText(), EnumTextOrientation.Right, hintBounds)
                .EndChildElements()
                .Compose();

            SingleComposer.GetSwitch("showhud").SetValue(config.ShowHud);
            SingleComposer.GetSwitch("showlight").SetValue(config.ShowLight);
            SingleComposer.GetSwitch("sunlight").SetValue(config.IncludeSunlight);
            SingleComposer.GetSwitch("showroom").SetValue(config.ShowRoom);
        }

        static void AddLabel(GuiComposer composer, ElementBounds bgBounds, int row, string labelKey)
        {
            ElementBounds bounds = ElementBounds.Fixed(0, RowY(row) + 5, LabelWidth, RowHeight);
            bgBounds.WithChildren(bounds);
            composer.AddStaticText(L(labelKey), CairoFont.WhiteSmallText(), bounds);
        }

        static void AddSwitchRow(GuiComposer composer, ElementBounds bgBounds, int row, string labelKey, Action<bool> onToggle, string key)
        {
            AddLabel(composer, bgBounds, row, labelKey);
            ElementBounds bounds = ElementBounds.Fixed(ControlX, RowY(row), RowHeight, RowHeight);
            bgBounds.WithChildren(bounds);
            composer.AddSwitch(onToggle, bounds, key);
        }

        void AddTargetRow(GuiComposer composer, ElementBounds bgBounds, int row)
        {
            string[] values = { nameof(LightTarget.Feet), nameof(LightTarget.Cursor) };
            string[] names = { L("target-feet"), L("target-cursor") };
            AddListRow(composer, bgBounds, row, "settings-target", "target", values, names, (int)system.Target, code =>
            {
                if (Enum.TryParse(code, out LightTarget target)) system.SetTarget(target);
            });
        }

        // The presets, plus "Custom" while a tile has a dragged position (choosing a preset lays both
        // tiles out there again).
        void AddPositionRow(GuiComposer composer, ElementBounds bgBounds, int row)
        {
            EnumDialogArea[] positions = LightInfoSystem.Positions;
            bool custom = system.CustomPosition;
            int count = positions.Length + (custom ? 1 : 0);
            string[] values = new string[count];
            string[] names = new string[count];
            for (int i = 0; i < positions.Length; i++)
            {
                values[i] = positions[i].ToString();
                names[i] = L("position-" + values[i].ToLowerInvariant());
            }
            int selected = Math.Max(0, Array.IndexOf(positions, system.Area));
            if (custom)
            {
                selected = count - 1;
                values[selected] = "Custom";
                names[selected] = L("position-custom");
            }

            AddListRow(composer, bgBounds, row, "settings-position", "position", values, names, selected, code =>
            {
                // "Custom" is not an EnumDialogArea name, so selecting it changes nothing.
                if (Enum.TryParse(code, out EnumDialogArea area)) system.SetPosition(area);
            });
        }

        static void AddListRow(GuiComposer composer, ElementBounds bgBounds, int row, string labelKey, string key,
            string[] values, string[] names, int selected, Action<string> onSelect)
        {
            AddLabel(composer, bgBounds, row, labelKey);
            ElementBounds bounds = ElementBounds.Fixed(ControlX, RowY(row), ControlWidth, RowHeight);
            bgBounds.WithChildren(bounds);
            composer.AddDropDown(values, names, selected, (code, on) =>
            {
                if (on) onSelect(code);
            }, bounds, key);
        }

        // A thin, semi-transparent line across the bounds' width.
        static void DrawSeparator(Cairo.Context ctx, Cairo.ImageSurface surface, ElementBounds b)
        {
            ctx.SetSourceRGBA(1, 1, 1, 0.3);
            ctx.Rectangle(b.drawX, b.drawY, b.InnerWidth, Math.Max(1, Math.Round(b.InnerHeight)));
            ctx.Fill();
        }
    }
}
