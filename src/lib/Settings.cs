// ModUi 0.2.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;

namespace GreedyWolves.ModUi
{
    // One setting: a switch, or a choice from a list. The mod gives the texts and how to read and
    // change the value; the window draws it. Only plain types, so a description can be passed between
    // mods that each have their own copy of this library (UiSettingsWindow).
    public class UiSetting
    {
        public string Id;
        public string Name;
        public string Description;
        // Not null: the setting can't be changed now, and why (shown in place of the description).
        public string Locked;

        // A switch.
        public Func<bool> GetOn;
        public Action<bool> SetOn;

        // A choice: the names of the options and the index of the selected one.
        public string[] Options;
        public Func<int> GetIndex;
        public Action<int> SetIndex;

        public bool IsChoice => Options != null;

        public static UiSetting Switch(string id, string name, string description, Func<bool> get, Action<bool> set, string locked = null)
        {
            return new UiSetting { Id = id, Name = name, Description = description, GetOn = get, SetOn = set, Locked = locked };
        }

        public static UiSetting Choice(string id, string name, string description, string[] options, Func<int> get, Action<int> set, string locked = null)
        {
            return new UiSetting { Id = id, Name = name, Description = description, Options = options, GetIndex = get, SetIndex = set, Locked = locked };
        }
    }

    // One entry of the side menu.
    public class UiPage
    {
        public string Id;
        public string Name;
        // Asset path of an SVG icon, e.g. "mymod:textures/icons/x.svg".
        public string Icon;
        // Heading in the side menu; shown only when the pages belong to more than one group. In a
        // window shared by several mods the headings are UiWindowSpec.Group of each mod instead.
        public string Group;
        public UiSetting[] Settings = new UiSetting[0];
        // Other rows, below the settings (not searched). Shown only in the window of the mod's own
        // copy of the library.
        public UiRow[] Rows;

        // Set by the window.
        internal UiSection Section;
        internal string Heading;
        internal string Key => Section.Id + "/" + Id;
    }

    // What one mod has in the window, read again on every refresh.
    public class UiSection
    {
        public string Id;
        public string HotkeyCode;
        public string Icon;
        public string Group;
        public UiTexts Texts;
        public UiPage[] Pages;
    }

    // Translated texts of the window itself.
    public class UiTexts
    {
        public string Title;
        public string Search;
        public string Results;
        public string NoResults;        // {0} = the searched text
        public string FooterLeft;
        public string FooterRight;
    }

    // Size of the window and the distance of its center from the center of the screen (GUI units).
    public class UiPlacement
    {
        public double X, Y;
        public double Width = Theme.DefaultWidth, Height = Theme.DefaultHeight;

        // Values from a file edited by hand may be anything.
        public void Validate()
        {
            if (!Usable(X) || !Usable(Y)) X = Y = 0;
            if (!Usable(Width) || !Usable(Height) || Width <= 0 || Height <= 0)
            {
                Width = Theme.DefaultWidth;
                Height = Theme.DefaultHeight;
            }
        }

        static bool Usable(double v) => !double.IsNaN(v) && Math.Abs(v) < 100000;
    }

    // Everything a mod gives to its window. Pages and Texts are asked for on every refresh, so they
    // always follow the current settings and language.
    public class UiWindowSpec
    {
        // The mod id.
        public string Id;
        // Mods with the same family share one window. Null: always an own window.
        public string Family;
        // Place among the mods of the family, lower first.
        public int Order;
        // Name of this mod's pages in the side menu of a shared window, at most two lines. Null: the
        // title of the window, usually the name of the mod.
        public Func<string> Group;
        public string ComposerName;
        public string HotkeyCode;
        public string Icon;
        public Func<UiTexts> Texts;
        public Func<UiPage[]> Pages;
        public UiPlacement Placement = new UiPlacement();
        // The player moved or resized the window: save Placement.
        public Action PlacementChanged;
    }
}
