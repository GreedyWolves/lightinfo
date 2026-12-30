// ModUi 0.1.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using Cairo;
using Vintagestory.API.Client;

namespace GreedyWolves.ModUi
{
    // What a row can ask the window for.
    public interface IRowHost
    {
        void PlaySound(string name);
        // A value was changed: read all the rows again.
        void Changed();
        // Opens a list of options next to a control (box = pixels inside the row).
        void OpenOptions(UiRow row, UiRect box, string[] options, int selected, Action<int> onSelect);
    }

    // One row of the list. It draws itself into a texture; the list keeps that texture until Content changes.
    // Widths, heights and positions are pixels.
    public abstract class UiRow
    {
        // Identity: the scroll position is kept on the same row after the rows change.
        public string Key;

        // Everything the look depends on, as text.
        public abstract string Content { get; }

        public abstract double Measure(double width);

        public abstract void Draw(Context ctx, ImageSurface surface, double width, double height);

        // Can be selected and changed with the keyboard.
        public virtual bool Interactive => false;

        // The part that reacts to a click.
        public virtual bool Hit(double x, double y, double width, double height) => false;

        public virtual void Click(IRowHost host, double x, double y, double width, double height) { }

        // Enter or space.
        public virtual void Activate(IRowHost host, double width, double height) { }

        // Left (-1) or right (1) arrow key.
        public virtual void Step(IRowHost host, int direction) { }

        protected static double S(double units) => GuiElement.scaled(units);
    }

    // A small heading, e.g. the page above the settings found by the search.
    public class HeadingRow : UiRow
    {
        readonly string text;

        public HeadingRow(string key, string text) { Key = key; this.text = text; }

        public override string Content => text;

        public override double Measure(double width) => Math.Round(S(32));

        public override void Draw(Context ctx, ImageSurface surface, double width, double height)
        {
            double top = S(9);
            Paint.TextIn(ctx, Theme.SmallBold(), text, new UiRect(0, top, width, height - top));
        }
    }

    // A centered message in an empty list.
    public class MessageRow : UiRow
    {
        readonly string text;

        public MessageRow(string key, string text) { Key = key; this.text = text; }

        public override string Content => text;

        public override double Measure(double width) => Math.Round(S(80));

        public override void Draw(Context ctx, ImageSurface surface, double width, double height)
        {
            CairoFont font = Theme.Small();
            string[] lines = TextUtil.Wrap(font, text, width - S(16), 3);
            double lineHeight = Paint.LineHeight(font);
            double top = (height - lines.Length * lineHeight) / 2;
            foreach (string line in lines)
            {
                Paint.TextIn(ctx, font, line, new UiRect(S(8), top, width - S(16), lineHeight), EnumTextOrientation.Center);
                top += lineHeight;
            }
        }
    }

    // One line of text on the left and one on the right.
    public class TextRow : UiRow
    {
        readonly string left, right;

        public TextRow(string key, string left, string right) { Key = key; this.left = left; this.right = right; }

        public override string Content => left + "\n" + right;

        public override double Measure(double width) => Math.Round(S(30));

        public override void Draw(Context ctx, ImageSurface surface, double width, double height)
        {
            Paint.TextIn(ctx, Theme.Name(), left, new UiRect(0, 0, width * 0.6, height));
            Paint.TextIn(ctx, Theme.Small(), right, new UiRect(width * 0.6, 0, width * 0.4, height), EnumTextOrientation.Right);
            Paint.Fill(ctx, Theme.RowLine, 0, height - 1, width, 1);
        }
    }

    // Name and description on the left, the switch or the choice on the right.
    public class SettingRow : UiRow
    {
        const int MaxDescriptionLines = 3;
        // Up to this many options: arrows; more: a list.
        const int MaxArrowOptions = 3;

        readonly UiSetting setting;
        // Read once: the row is built again after every change.
        readonly bool on;
        readonly int index;
        readonly string content;
        string[] lines;
        double linesWidth;

        public SettingRow(string key, UiSetting setting)
        {
            Key = key;
            this.setting = setting;
            if (setting.IsChoice) index = Math.Clamp(setting.GetIndex(), 0, Math.Max(0, setting.Options.Length - 1));
            else on = setting.GetOn();
            content = string.Join("\n", setting.Name, setting.Locked ?? setting.Description, setting.Locked != null ? "locked" : "",
                setting.IsChoice ? Selected + "\n" + UsesList : on.ToString());
        }

        bool Locked => setting.Locked != null;
        bool UsesList => setting.Options.Length > MaxArrowOptions;
        string Selected => setting.Options.Length == 0 ? "" : setting.Options[index];

        public override string Content => content;
        public override bool Interactive => !Locked;

        UiRect Control(double width, double height)
        {
            double w = S(Theme.SwitchWidth), h = S(Theme.SwitchHeight);
            if (setting.IsChoice)
            {
                w = Math.Min(S(Theme.ControlWidth), width * 0.45);
                h = S(Theme.ControlHeight);
            }
            w = Math.Round(w);
            h = Math.Round(h);
            return new UiRect(Math.Round(width - w - S(2)), Math.Round((height - h) / 2), w, h);
        }

        double TextWidth(double width) => Control(width, 0).X - S(14);

        // Broken into lines once for a width: needed for both the height and the drawing.
        string[] DescriptionLines(double width)
        {
            if (lines == null || linesWidth != width)
            {
                lines = TextUtil.Wrap(Theme.Small(), setting.Locked ?? setting.Description, TextWidth(width) - S(2), MaxDescriptionLines);
                linesWidth = width;
            }
            return lines;
        }

        public override double Measure(double width)
        {
            double text = Paint.LineHeight(Theme.Name()) + DescriptionLines(width).Length * Paint.LineHeight(Theme.Small());
            return Math.Round(Math.Max(text, S(Theme.ControlHeight)) + S(18));
        }

        public override void Draw(Context ctx, ImageSurface surface, double width, double height)
        {
            double alpha = Locked ? Theme.LockedAlpha : 1;
            CairoFont name = Theme.Name();
            CairoFont small = Theme.Small();
            name.Color[3] = alpha;
            // The reason for the lock stays readable.
            string[] description = DescriptionLines(width);
            double nameHeight = Paint.LineHeight(name), lineHeight = Paint.LineHeight(small);
            double top = (height - nameHeight - description.Length * lineHeight) / 2;

            Paint.TextIn(ctx, name, setting.Name, new UiRect(S(2), top, TextWidth(width) - S(2), nameHeight));
            for (int i = 0; i < description.Length; i++) Paint.Text(ctx, small, description[i], S(2), top + nameHeight + i * lineHeight);

            UiRect c = Control(width, height);
            if (!setting.IsChoice) DrawSwitch(ctx, c, on && !Locked, alpha);
            else if (UsesList) DrawList(ctx, c, alpha);
            else DrawArrows(ctx, c, alpha);

            Paint.Fill(ctx, Theme.RowLine, 0, height - 1, width, 1);
        }

        static void DrawSwitch(Context ctx, UiRect r, bool on, double alpha)
        {
            Paint.RoundRect(ctx, r.X + 0.5, r.Y + 0.5, r.W - 1, r.H - 1, r.H / 2);
            Paint.Source(ctx, on ? Theme.SwitchOn : Theme.SwitchOff, alpha);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(0, 0, 0, 0.4 * alpha);
            ctx.LineWidth = 1;
            ctx.Stroke();

            double radius = r.H / 2 - S(3);
            ctx.NewPath();
            ctx.Arc(on ? r.X + r.W - r.H / 2 : r.X + r.H / 2, r.Y + r.H / 2, radius, 0, Math.PI * 2);
            Paint.Source(ctx, on ? Theme.KnobOn : Theme.KnobOff, alpha);
            ctx.Fill();
        }

        CairoFont ControlFont(double alpha)
        {
            CairoFont font = Theme.Name();
            font.Color[3] = alpha;
            return font;
        }

        void DrawArrows(Context ctx, UiRect r, double alpha)
        {
            Paint.Box(ctx, r, Theme.Sunk, Theme.Line, alpha);
            double cy = r.Y + r.H / 2, side = r.H;
            Paint.Arrow(ctx, r.X + side / 2, cy, S(5), 0, Theme.Text, alpha);
            Paint.Arrow(ctx, r.X + r.W - side / 2, cy, S(5), 1, Theme.Text, alpha);
            Paint.TextIn(ctx, ControlFont(alpha), Selected, new UiRect(r.X + side, r.Y, r.W - 2 * side, r.H), EnumTextOrientation.Center);
        }

        void DrawList(Context ctx, UiRect r, double alpha)
        {
            Paint.Box(ctx, r, Theme.Sunk, Theme.Line, alpha);
            Paint.Arrow(ctx, r.X + r.W - S(15), r.Y + r.H / 2, S(5), 2, Theme.Text, alpha);
            Paint.TextIn(ctx, ControlFont(alpha), Selected, new UiRect(r.X + S(10), r.Y, r.W - S(36), r.H));
        }

        public override bool Hit(double x, double y, double width, double height)
        {
            if (Locked) return false;
            UiRect c = Control(width, height);
            if (!c.Contains(x, y)) return false;
            // Between the arrows there is only text.
            return !setting.IsChoice || UsesList || x < c.X + c.H || x >= c.X + c.W - c.H;
        }

        public override void Click(IRowHost host, double x, double y, double width, double height)
        {
            if (!Hit(x, y, width, height)) return;
            UiRect c = Control(width, height);
            if (setting.IsChoice && !UsesList) Step(host, x < c.X + c.H ? -1 : 1);
            else Activate(host, width, height);
        }

        public override void Activate(IRowHost host, double width, double height)
        {
            if (Locked) return;
            if (!setting.IsChoice)
            {
                host.PlaySound("toggleswitch");
                setting.SetOn(!on);
                host.Changed();
            }
            else if (UsesList)
            {
                host.PlaySound("menubutton");
                host.OpenOptions(this, Control(width, height), setting.Options, index, i => Select(host, i));
            }
            else
            {
                Step(host, 1);
            }
        }

        public override void Step(IRowHost host, int direction)
        {
            if (Locked) return;
            if (!setting.IsChoice)
            {
                if (on != direction > 0) Activate(host, 0, 0);
                return;
            }
            int count = setting.Options.Length;
            if (count == 0) return;
            host.PlaySound("menubutton");
            Select(host, (index + direction + count) % count);
        }

        void Select(IRowHost host, int i)
        {
            if (i != index) setting.SetIndex(i);
            host.Changed();
        }
    }
}
