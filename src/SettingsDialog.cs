using System;
using GreedyWolves.ModUi;
using Vintagestory.API.Client;
using static LightInfo.LightInfoSystem;

namespace LightInfo
{
    // What the settings window shows, opened with the mod's hotkey. The window itself is the shared
    // library in src/lib. Every change is saved and applied right away.
    public class LightInfoSettings
    {
        const string Icons = "lightinfo:textures/icons/";

        readonly LightInfoSystem system;
        readonly UiSettingsWindow window;

        public LightInfoSettings(ICoreClientAPI capi, LightInfoSystem system)
        {
            this.system = system;
            LightInfoConfig config = system.Config;
            var placement = new UiPlacement
            {
                X = config.WindowX, Y = config.WindowY, Width = config.WindowWidth, Height = config.WindowHeight
            };
            window = new UiSettingsWindow(capi, new UiWindowSpec
            {
                Id = "lightinfo",
                // One window with the other GreedyWolves mods, each with its own group of pages.
                Family = "greedywolves",
                Order = 20,
                ComposerName = "lightinfo-window",
                HotkeyCode = LightInfoSystem.HotkeyCode,
                Icon = Icons + "light.svg",
                Texts = Texts,
                Pages = Pages,
                Placement = placement,
                PlacementChanged = () => system.SetWindowPlacement(placement.X, placement.Y, placement.Width, placement.Height)
            });
        }

        public bool IsOpened() => window.IsOpened();

        public void Toggle() => window.Toggle();

        // Shows the current settings again (e.g. "Custom" after a tile was dragged).
        public void Refresh() => window.Refresh();

        // For the other mods of the family.
        public object Share() => window.Share();

        public void Dispose() => window.Dispose();

        static UiTexts Texts() => new UiTexts
        {
            Title = L("settings-title"),
            Search = L("settings-search"),
            Results = L("settings-results"),
            // The placeholder is filled in by the window.
            NoResults = L("settings-no-results", "{0}"),
            FooterLeft = L("settings-saved"),
            FooterRight = L("settings-drag-hint")
        };

        UiPage[] Pages()
        {
            LightInfoConfig config = system.Config;
            return new[]
            {
                new UiPage
                {
                    Id = "general",
                    Name = L("settings-tab-general"),
                    Icon = Icons + "light.svg",
                    Settings = new[]
                    {
                        Switch("show", () => config.ShowHud, system.SetShowHud),
                        Switch("show-room", () => config.ShowRoom, system.SetShowRoom),
                        Switch("show-light", () => config.ShowLight, system.SetShowLight),
                        Switch("include-sunlight", () => config.IncludeSunlight, system.SetIncludeSunlight),
                        Target(),
                        Position()
                    }
                }
            };
        }

        // Name and description: settings-<id> and settings-<id>-desc in the language files.
        static UiSetting Switch(string id, Func<bool> get, Action<bool> set)
        {
            return UiSetting.Switch(id, L("settings-" + id), L("settings-" + id + "-desc"), get, set);
        }

        // The options in the order of LightTarget.
        UiSetting Target()
        {
            string[] names = { L("target-feet"), L("target-cursor") };
            return UiSetting.Choice("target", L("settings-target"), L("settings-target-desc"), names,
                () => (int)system.Target, i => system.SetTarget((LightTarget)i));
        }

        // The presets, plus "Custom" while a tile has a dragged position (choosing a preset lays both
        // tiles out there again; choosing "Custom" changes nothing).
        UiSetting Position()
        {
            EnumDialogArea[] positions = LightInfoSystem.Positions;
            bool custom = system.CustomPosition;
            string[] names = new string[positions.Length + (custom ? 1 : 0)];
            for (int i = 0; i < positions.Length; i++) names[i] = L("position-" + positions[i].ToString().ToLowerInvariant());
            if (custom) names[positions.Length] = L("position-custom");
            int selected = custom ? positions.Length : Math.Max(0, Array.IndexOf(positions, system.Area));

            return UiSetting.Choice("position", L("settings-position"), L("settings-position-desc"), names, () => selected,
                i => { if (i < positions.Length) system.SetPosition(positions[i]); });
        }
    }
}
