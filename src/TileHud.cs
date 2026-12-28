using System;
using System.Collections.Generic;
using Vintagestory.API.Client;

namespace LightInfo
{
    // The two tiles: what they look like and where they are.
    //
    // Layout: one row from the chosen corner, the light tile next to the screen edge (the room tile
    // comes and goes, so it never leaves a gap at the edge). In its way are the windows of the
    // author's other mod, tempstormhud, and the minimap: the row then goes below them (above them in
    // a bottom corner). They are found by their type name and their bounds on the screen.
    // A dragged tile keeps its own position (LightInfoConfig.Tiles) and leaves the layout.
    public class TileHud
    {
        public const int Light = 0;
        public const int Room = 1;
        public static readonly string[] Names = { "light", "room" };
        const int TileCount = 2;

        const double Alpha = 0.75;
        // Orange amber; darker where monsters can spawn. Kept apart from tempstormhud's rust brown.
        static readonly double[] AmberBright = Hsl(31, 0.92, 0.42);
        static readonly double[] AmberDark = Hsl(31, 0.92, 0.21);
        static readonly double[] GreyBlue = Hsl(208, 0.22, 0.34);

        readonly ICoreClientAPI capi;
        readonly LightInfoSystem system;
        readonly Func<bool> canDrag;
        readonly TileIcons icons;
        readonly InfoTile[] tiles = new InfoTile[TileCount];
        // The placement last given to each tile.
        readonly Placement[] placed = new Placement[TileCount];
        TileContent[] lastContents;

        // Snapping while a tile is dragged: an edge closer than this (GUI units) to an edge of another
        // tile (touching with the layout gap, or lined up) or to the window edge (default margin).
        const double SnapDistance = 8;
        // The tile being dragged (-1: none). It leaves the layout as soon as it is picked up.
        int draggingTile = -1;
        // The anchor of what the dragged tile is snapped to (null: nothing, see InfoTile.DropAnchor).
        EnumDialogArea? snappedAnchor;

        struct Placement
        {
            public EnumDialogArea Area;
            public double X, Y;
            public bool Equals(Placement o) => Area == o.Area && X == o.X && Y == o.Y;
        }

        // A rectangle on the screen in pixels.
        struct Rect
        {
            public double Left, Top, Right, Bottom;

            public Rect(ElementBounds b)
            {
                Left = b.absX;
                Top = b.absY;
                Right = b.absX + b.OuterWidth;
                Bottom = b.absY + b.OuterHeight;
            }
        }

        public TileHud(ICoreClientAPI capi, LightInfoSystem system, Func<bool> canDrag)
        {
            this.capi = capi;
            this.system = system;
            this.canDrag = canDrag;
            icons = new TileIcons(capi);
        }

        // light = null: nothing to measure at (a dash).
        public static TileContent LightContent(LightReading light) => new TileContent
        {
            Icon = light == null || light.Safe ? "light" : "monster",
            Text = light == null ? "—" : light.Level.ToString(LightInfoSystem.Culture),
            Color = light == null || light.Safe ? AmberBright : AmberDark
        };

        // null: no room, the tile is hidden.
        public static TileContent RoomContent(RoomReading room)
        {
            if (room == null) return null;
            return new TileContent
            {
                Icon = room.Kind == RoomKind.Greenhouse ? "greenhouse" : room.Kind == RoomKind.Cellar ? "cellar" : "house",
                Text = KeepsText(room.KeepsFood),
                Color = GreyBlue
            };
        }

        // "x3.8": food lasts 3.8 times longer than in the inventory; "x0.50": half as long.
        static string KeepsText(double times)
        {
            string format = times >= 9.95 ? "0" : times >= 0.995 ? "0.0" : "0.00";
            return "x" + times.ToString(format, LightInfoSystem.Culture);
        }

        // contents: by tile, null = the tile is hidden. contents = null: all hidden.
        public void Update(TileContent[] contents)
        {
            lastContents = contents;
            if (contents == null)
            {
                foreach (InfoTile tile in tiles)
                {
                    if (tile != null && tile.IsOpened()) tile.TryClose();
                }
                return;
            }

            // Laid out are the tiles switched on in the settings, shown right now or not, so the
            // light tile doesn't move when a room is entered.
            bool[] enabled = { system.Config.ShowLight, system.Config.ShowRoom };
            Placement[] placements = Layout(enabled, contents, out int coordinatesTile);

            for (int i = 0; i < TileCount; i++)
            {
                if (!enabled[i] || contents[i] == null)
                {
                    if (tiles[i] != null && tiles[i].IsOpened()) tiles[i].TryClose();
                    continue;
                }

                InfoTile tile = GetTile(i, placements[i]);
                if (!placements[i].Equals(placed[i]))
                {
                    placed[i] = placements[i];
                    tile.SetPlacement(placements[i].Area, placements[i].X, placements[i].Y);
                }
                tile.SetCoordinatesBelow(i == coordinatesTile);
                tile.SetContent(contents[i]);
                if (!tile.IsOpened()) tile.TryOpen();
                tile.CheckLayout();
            }
        }

        InfoTile GetTile(int i, Placement p)
        {
            if (tiles[i] != null) return tiles[i];
            string name = Names[i];
            var tile = new InfoTile(capi, name, icons, p.Area, p.X, p.Y);
            tile.CanDrag = canDrag;
            tile.OnDragStart = () =>
            {
                draggingTile = i;
                snappedAnchor = null;
                Update(lastContents);
            };
            tile.Snap = (ref double x, ref double y) => SnapTile(i, ref x, ref y);
            tile.SnappedAnchor = () => snappedAnchor;
            tile.OnDragged = (area, x, y) =>
            {
                // The tile has placed itself already.
                draggingTile = -1;
                snappedAnchor = null;
                placed[i] = new Placement { Area = area, X = x, Y = y };
                system.SetTilePosition(name, area, x, y);
            };
            placed[i] = p;
            tiles[i] = tile;
            return tile;
        }

        // Dragged tiles at their stored positions, the others in a row from the chosen corner.
        // coordinatesTile: the tile the vanilla coordinates box goes below (-1: none).
        Placement[] Layout(bool[] enabled, TileContent[] contents, out int coordinatesTile)
        {
            var result = new Placement[TileCount];
            var inLayout = new bool[TileCount];
            coordinatesTile = -1;
            int count = 0;
            for (int i = 0; i < TileCount; i++)
            {
                if (system.Config.Tiles.TryGetValue(Names[i], out TilePlacement own))
                {
                    result[i] = new Placement
                    {
                        Area = LightInfoSystem.ParseArea(own.Position, DraggableHud.Anchors),
                        X = own.OffsetX ?? 0,
                        Y = own.OffsetY ?? 0
                    };
                }
                else if (i == draggingTile)
                {
                    result[i] = placed[i]; // out of the layout, placed by the drag
                }
                else if (enabled[i])
                {
                    inLayout[i] = true;
                    count++;
                }
            }
            if (count == 0) return result;

            const double Step = InfoTile.Size + InfoTile.Gap;
            EnumDialogArea corner = system.Area;
            double shift = Dodge(corner, count * Step - InfoTile.Gap);

            // The offset is added after alignment: from the right edge it is negative.
            double x = DraggableHud.OffsetX(corner);
            double y = DraggableHud.OffsetY(corner) + shift;
            double direction = x < 0 ? -1 : 1;
            for (int i = 0; i < TileCount; i++)
            {
                if (!inLayout[i]) continue;
                result[i] = new Placement { Area = corner, X = x, Y = y };
                x += direction * Step;

                // In the top right corner the vanilla coordinates box places itself below the first
                // opened GUI aligned exactly RightTop: one shown tile keeps that alignment, the others
                // use RightFixed. Not when the row was moved: then the box belongs to the windows above.
                if (corner == EnumDialogArea.RightTop && shift == 0 && coordinatesTile < 0 && contents[i] != null)
                {
                    coordinatesTile = i;
                }
            }
            return result;
        }

        // The last result of Dodge and the corner it is for.
        double lastShift;
        EnumDialogArea lastShiftCorner;

        // How far (GUI units) the row has to move from its place in the corner to clear the windows of
        // tempstormhud and the minimap: down, or up in a bottom corner. 0: nothing in the way.
        double Dodge(EnumDialogArea corner, double rowWidth)
        {
            // The opened world map is the same window as the minimap, which is gone meanwhile: the row
            // stays where it is instead of jumping to the corner and back.
            if (corner == lastShiftCorner && WorldMap(EnumDialogType.Dialog) != null) return lastShift;
            lastShift = FindShift(corner, rowWidth);
            lastShiftCorner = corner;
            return lastShift;
        }

        // The game's map (vsessentialsmod) if opened as the given type: Dialog = the large map, HUD = the minimap.
        GuiDialog WorldMap(EnumDialogType type)
        {
            foreach (object gui in capi.OpenedGuis)
            {
                if (gui is GuiDialog dialog && dialog.GetType().FullName == "Vintagestory.GameContent.GuiDialogWorldMap"
                    && dialog.IsOpened() && dialog.DialogType == type) return dialog;
            }
            return null;
        }

        double FindShift(EnumDialogArea corner, double rowWidth)
        {
            var obstacles = new List<Rect>();
            var coordinates = new List<Rect>();
            foreach (object gui in capi.OpenedGuis)
            {
                if (!(gui is GuiDialog dialog)) continue;
                Type type = dialog.GetType();
                if (IsTempStormHud(type)) AddBounds(dialog, obstacles);
                else if (type.Name == "HudElementCoordinates") AddBounds(dialog, coordinates);
            }
            // Only its main composer: the others belong to the large map and stay in the list.
            ElementBounds minimap = WorldMap(EnumDialogType.HUD)?.SingleComposer?.Bounds;
            if (minimap != null) obstacles.Add(new Rect(minimap));
            if (obstacles.Count == 0) return 0;

            // The row at its place in the corner, as the game aligns it.
            ElementBounds row = ElementBounds.FixedOffseted(corner, DraggableHud.OffsetX(corner), DraggableHud.OffsetY(corner),
                rowWidth, InfoTile.Size).WithParent(capi.Gui.WindowBounds);
            row.CalcWorldBounds();
            var rect = new Rect(row);
            bool up = corner == EnumDialogArea.LeftBottom || corner == EnumDialogArea.RightBottom;

            double top = Clear(rect, rect.Top, obstacles, up);
            if (top == rect.Top) return 0;
            // Moved in the top right corner: the coordinates box goes below those windows, too.
            // Only then: otherwise the box follows our own tile, and dodging it would never settle.
            if (corner == EnumDialogArea.RightTop && coordinates.Count > 0)
            {
                obstacles.AddRange(coordinates);
                top = Clear(rect, top, obstacles, up);
            }
            return (top - rect.Top) / DraggableHud.Scale;
        }

        // Moves the row past every obstacle it touches (closer than the tile gap) until it is free.
        static double Clear(Rect row, double top, List<Rect> obstacles, bool up)
        {
            double height = row.Bottom - row.Top;
            double gap = InfoTile.Gap * DraggableHud.Scale;
            const double Tolerance = 0.5; // pixels
            // Each step clears at least one obstacle for good.
            for (int step = 0; step <= obstacles.Count; step++)
            {
                bool moved = false;
                foreach (Rect o in obstacles)
                {
                    if (o.Right <= row.Left || o.Left >= row.Right) continue;
                    if (o.Bottom + gap <= top + Tolerance || o.Top - gap >= top + height - Tolerance) continue;
                    top = up ? o.Top - gap - height : o.Bottom + gap;
                    moved = true;
                }
                if (!moved) break;
            }
            return top;
        }

        // tempstormhud 1.9.0: the text fields and the compact tiles. It closes the ones it hides, so
        // opened means visible. No reference to that mod, only the names.
        static bool IsTempStormHud(Type type)
            => type.FullName == "TempStormHud.HudTempStorm" || type.FullName == "TempStormHud.CompactTile";

        static void AddBounds(GuiDialog dialog, List<Rect> list)
        {
            if (!dialog.IsOpened()) return;
            foreach (GuiComposer composer in dialog.Composers.Values)
            {
                if (composer?.Bounds != null) list.Add(new Rect(composer.Bounds));
            }
        }

        // The nearest snapping target on one axis.
        struct SnapAxis
        {
            public double Value, Distance;
            public EnumDialogArea? Anchor;  // null: the window edge or nothing
            public bool Contact;            // touching (not only lined up)

            public SnapAxis(double value)
            {
                Value = value;
                Distance = SnapDistance;
                Anchor = null;
                Contact = false;
            }

            public void Consider(double target, double current, EnumDialogArea? anchor, bool contact)
            {
                double d = Math.Abs(target - current);
                if (d >= Distance) return;
                Distance = d;
                Value = target;
                Anchor = anchor;
                Contact = contact;
            }
        }

        // x, y: top-left corner of the dragged tile in GUI units (screen); moved to the nearest snapping
        // target on each axis, if any: the window edge, the other tile, a window of tempstormhud.
        void SnapTile(int i, ref double x, ref double y)
        {
            InfoTile me = tiles[i];
            var sx = new SnapAxis(x);
            var sy = new SnapAxis(y);
            sx.Consider(me.EdgeLeft, x, null, false);
            sx.Consider(me.EdgeRight, x, null, false);
            sy.Consider(me.EdgeTop, y, null, false);
            sy.Consider(me.EdgeBottom, y, null, false);

            foreach (object gui in capi.OpenedGuis)
            {
                if (!(gui is GuiDialog dialog) || ReferenceEquals(dialog, me) || !dialog.IsOpened()) continue;
                if (!(dialog is InfoTile) && !IsTempStormHud(dialog.GetType())) continue;
                ElementBounds b = dialog.SingleComposer?.Bounds;
                if (b != null) SnapTo(b, x, y, ref sx, ref sy);
            }

            x = sx.Value;
            y = sy.Value;
            // The anchor comes from what the tile touches first, then from what it is lined up with.
            snappedAnchor = sx.Contact ? sx.Anchor
                : sy.Contact ? sy.Anchor
                : sx.Anchor ?? sy.Anchor;
        }

        static void SnapTo(ElementBounds b, double x, double y, ref SnapAxis sx, ref SnapAxis sy)
        {
            const double Gap = InfoTile.Gap;
            const double Size = InfoTile.Size;
            double scale = DraggableHud.Scale;
            double ox = b.absX / scale;
            double oy = b.absY / scale;
            double ow = b.OuterWidth / scale;
            double oh = b.OuterHeight / scale;
            // RightFixed is the top right anchor (DraggableHud.LayoutAlignment).
            EnumDialogArea? anchor = b.Alignment == EnumDialogArea.RightFixed ? EnumDialogArea.RightTop
                : Array.IndexOf(DraggableHud.Anchors, b.Alignment) >= 0 ? b.Alignment
                : (EnumDialogArea?)null;

            // Side by side (the rows overlap or nearly): touching on the left or right.
            if (y < oy + oh + SnapDistance && y + Size > oy - SnapDistance)
            {
                sx.Consider(ox + ow + Gap, x, anchor, true);
                sx.Consider(ox - Gap - Size, x, anchor, true);
            }
            // One above the other: touching at the top or bottom.
            if (x < ox + ow + SnapDistance && x + Size > ox - SnapDistance)
            {
                sy.Consider(oy + oh + Gap, y, anchor, true);
                sy.Consider(oy - Gap - Size, y, anchor, true);
            }
            // Lined up with a window it nearly touches on the other axis.
            if (Math.Abs(y - (oy + oh + Gap)) < SnapDistance || Math.Abs(y + Size + Gap - oy) < SnapDistance)
            {
                sx.Consider(ox, x, anchor, false);
                sx.Consider(ox + ow - Size, x, anchor, false);
            }
            if (Math.Abs(x - (ox + ow + Gap)) < SnapDistance || Math.Abs(x + Size + Gap - ox) < SnapDistance)
            {
                sy.Consider(oy, y, anchor, false);
                sy.Consider(oy + oh - Size, y, anchor, false);
            }
        }

        // h in degrees, s and l 0-1; with the tiles' opacity.
        static double[] Hsl(double h, double s, double l)
        {
            double chroma = (1 - Math.Abs(2 * l - 1)) * s;
            double x = chroma * (1 - Math.Abs(h / 60 % 2 - 1));
            double m = l - chroma / 2;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = chroma; g = x; }
            else if (h < 120) { r = x; g = chroma; }
            else if (h < 180) { g = chroma; b = x; }
            else if (h < 240) { g = x; b = chroma; }
            else if (h < 300) { r = x; b = chroma; }
            else { r = chroma; b = x; }
            return new[] { r + m, g + m, b + m, Alpha };
        }

        public void Dispose()
        {
            foreach (InfoTile tile in tiles)
            {
                tile?.TryClose();
                tile?.Dispose();
            }
        }
    }
}
