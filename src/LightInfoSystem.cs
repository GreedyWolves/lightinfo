using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using GreedyWolves.ModUi;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace LightInfo
{
    // Where the light is measured (the room: always at the feet).
    public enum LightTarget { Feet, Cursor }

    // Stored in VintagestoryData/ModConfig/lightinfo.json. Edited through the settings dialog.
    public class LightInfoConfig
    {
        // 2: WindowX, WindowY, WindowWidth and WindowHeight added (the settings window).
        public int ConfigVersion = 2;
        public bool ShowHud = true;
        public bool ShowLight = true;
        // Daylight counts too; off: only the light from blocks.
        public bool IncludeSunlight = true;
        public bool ShowRoom = true;
        // A LightTarget name.
        public string LightTarget = "Feet";
        // The corner of the tile layout, a preset from the list (EnumDialogArea name).
        public string Position = "LeftTop";
        // Tiles dragged to their own position, by name (TileHud.Names); the others follow the layout.
        public Dictionary<string, TilePlacement> Tiles = new Dictionary<string, TilePlacement>();
        // The settings window: distance of its center from the center of the screen, and its size (GUI units).
        public double WindowX;
        public double WindowY;
        public double WindowWidth = Theme.DefaultWidth;
        public double WindowHeight = Theme.DefaultHeight;
    }

    // A dragged tile: the anchor (EnumDialogArea name) and the offset from it in GUI units.
    public class TilePlacement
    {
        public string Position;
        public double? OffsetX;
        public double? OffsetY;
    }

    public class LightInfoSystem : ModSystem
    {
        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const string Domain = "lightinfo:";
        const string ConfigFile = "lightinfo.json";
        public const string HotkeyCode = "lightinfo";

        // Positions offered in the settings dialog. Not the bottom center (the hotbar) and not the
        // top center (the game's box with the name of the block looked at).
        public static readonly EnumDialogArea[] Positions =
        {
            EnumDialogArea.LeftTop, EnumDialogArea.RightTop,
            EnumDialogArea.LeftMiddle, EnumDialogArea.RightMiddle,
            EnumDialogArea.LeftBottom, EnumDialogArea.RightBottom
        };

        ICoreClientAPI capi;
        LightMeter light;
        RoomInfo room;
        TileHud hud;
        LightInfoSettings settings;

        public LightInfoConfig Config { get; private set; }
        public LightTarget Target { get; private set; }
        // The corner of the tile layout.
        public EnumDialogArea Area { get; private set; }
        // Tiles dragged to their own position (the position list shows "Custom").
        public bool CustomPosition => Config.Tiles.Count > 0;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            LoadConfig();

            light = new LightMeter(api);
            room = new RoomInfo(api);
            settings = new LightInfoSettings(api, this);
            // The tiles can be dragged only while the settings window is open.
            hud = new TileHud(api, this, () => settings.IsOpened());

            // The hotkey code stays "lightinfo" so players keep their key bindings.
            api.Input.RegisterHotKey(HotkeyCode, L("hotkey-settings"),
                GlKeys.L, HotkeyType.GUIOrOtherControls, altPressed: true, ctrlPressed: true);
            api.Input.SetHotKeyHandler(HotkeyCode, _ =>
            {
                settings.Toggle();
                return true;
            });

            api.Event.RegisterGameTickListener(Update, 1000);
        }

        void Update(float dt)
        {
            room.Listening = Config.ShowHud && Config.ShowRoom;
            if (!Config.ShowHud || capi.World?.Calendar == null || capi.World.Player?.Entity == null)
            {
                hud.Update(null);
                return;
            }

            long started = Perf.Start();
            var contents = new TileContent[2];
            if (Config.ShowLight)
            {
                BlockPos pos = light.TargetPos(Target);
                contents[TileHud.Light] = TileHud.LightContent(pos == null ? null : light.Read(pos, Config.IncludeSunlight));
            }
            if (Config.ShowRoom)
            {
                contents[TileHud.Room] = TileHud.RoomContent(room.Read(light.TargetPos(LightTarget.Feet)));
            }
            hud.Update(contents);
            Perf.Stop("tick", started);
            Perf.Report(Mod.Logger);
        }

        void LoadConfig()
        {
            try
            {
                Config = capi.LoadModConfig<LightInfoConfig>(ConfigFile);
            }
            catch (Exception e)
            {
                // Keep the broken file as it is (the player may have edited it by hand);
                // it is only overwritten once a setting is changed in the dialog.
                Mod.Logger.Warning("Could not read ModConfig/{0}, using default settings: {1}", ConfigFile, e.Message);
                Config = new LightInfoConfig();
            }

            if (Config == null)
            {
                Config = new LightInfoConfig();
                SaveConfig();
            }

            Target = Config.LightTarget == nameof(LightTarget.Cursor) ? LightTarget.Cursor : LightTarget.Feet;
            Config.LightTarget = Target.ToString();
            Area = ParseArea(Config.Position, Positions);
            Config.Position = Area.ToString();

            // Unknown tiles and broken positions dropped: those tiles go back to the layout.
            var tiles = new Dictionary<string, TilePlacement>();
            if (Config.Tiles != null)
            {
                foreach (var entry in Config.Tiles)
                {
                    TilePlacement p = entry.Value;
                    if (Array.IndexOf(TileHud.Names, entry.Key) >= 0 && p != null
                        && p.OffsetX.HasValue && p.OffsetY.HasValue && IsUsable(p.OffsetX.Value) && IsUsable(p.OffsetY.Value)
                        && ParseArea(p.Position, DraggableHud.Anchors).ToString() == p.Position)
                    {
                        tiles[entry.Key] = p;
                    }
                }
            }
            Config.Tiles = tiles;
            Config.ConfigVersion = 2;
        }

        static bool IsUsable(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        void SaveConfig()
        {
            try
            {
                capi.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                Mod.Logger.Warning("Could not save ModConfig/{0}: {1}", ConfigFile, e.Message);
            }
        }

        // An unknown name falls back to LeftTop.
        internal static EnumDialogArea ParseArea(string value, EnumDialogArea[] allowed)
        {
            foreach (EnumDialogArea area in allowed)
            {
                if (area.ToString() == value) return area;
            }
            return EnumDialogArea.LeftTop;
        }

        // The player moved or resized the settings window.
        public void SetWindowPlacement(double x, double y, double width, double height)
        {
            Config.WindowX = x;
            Config.WindowY = y;
            Config.WindowWidth = width;
            Config.WindowHeight = height;
            SaveConfig();
        }

        // Settings changed in the dialog: saved and applied right away. The window reads them again
        // after every change.

        public void SetShowHud(bool show) => SetOption(ref Config.ShowHud, show);
        public void SetShowLight(bool show) => SetOption(ref Config.ShowLight, show);
        public void SetIncludeSunlight(bool include) => SetOption(ref Config.IncludeSunlight, include);
        public void SetShowRoom(bool show) => SetOption(ref Config.ShowRoom, show);

        void SetOption(ref bool option, bool value)
        {
            if (option == value) return;
            option = value;
            SaveConfig();
            Update(0);
        }

        public void SetTarget(LightTarget target)
        {
            if (target == Target) return;
            Target = target;
            Config.LightTarget = target.ToString();
            SaveConfig();
            Update(0);
        }

        // A corner from the list: the layout there, dragged positions dropped.
        public void SetPosition(EnumDialogArea area)
        {
            if (Array.IndexOf(Positions, area) < 0) return;
            if (area == Area && !CustomPosition) return;
            Area = area;
            Config.Position = area.ToString();
            Config.Tiles.Clear();
            SaveConfig();
            Update(0);
        }

        // After dragging a tile: the nearest anchor and the offset from it.
        public void SetTilePosition(string name, EnumDialogArea area, double offsetX, double offsetY)
        {
            Config.Tiles[name] = new TilePlacement { Position = area.ToString(), OffsetX = offsetX, OffsetY = offsetY };
            SaveConfig();
            Update(0);
            // So the position list shows "Custom".
            settings.Refresh();
        }

        // Shared helpers.

        internal static string L(string key, params object[] args) => Lang.Get(Domain + key, args);

        static string cultureLocale;
        static CultureInfo culture = CultureInfo.InvariantCulture;

        // Number formatting follows the game's language, not the thread's culture.
        internal static CultureInfo Culture
        {
            get
            {
                string locale = Lang.CurrentLocale;
                if (locale != cultureLocale)
                {
                    cultureLocale = locale;
                    try { culture = CultureInfo.GetCultureInfo(locale ?? ""); }
                    catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
                }
                return culture;
            }
        }

        // Reads a property or a field (public or private) of a game object.
        internal static object Get(object obj, string name)
        {
            Type t = obj.GetType();
            PropertyInfo p = t.GetProperty(name, BF);
            if (p != null) return p.GetValue(obj);
            FieldInfo f = t.GetField(name, BF);
            if (f == null) throw new MissingFieldException(t.FullName, name);
            return f.GetValue(obj);
        }

        // Called by the other GreedyWolves mods (src/lib/Shared.cs): all of them share one settings
        // window. Null until the mod has started.
        public object SharedSettings() => settings?.Share();

        public override void Dispose()
        {
            settings?.Dispose();
            hud?.Dispose();
            room?.Dispose();
            base.Dispose();
        }
    }
}
