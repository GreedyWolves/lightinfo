using System;
using System.Collections;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace LightInfo
{
    // A HUD element placed at a screen anchor plus an offset, which the player can drag to
    // a new position while the settings window is open. Base of the tiles (InfoTile).
    // Taken over from the author's mod tempstormhud 1.9.0.
    public abstract class DraggableHud : HudElement
    {
        public const double Margin = 10;

        public override string ToggleKeyCombinationCode => null;

        // Anchors a dragged HUD can get: the 3x3 grid of screen areas, row by row.
        public static readonly EnumDialogArea[] Anchors =
        {
            EnumDialogArea.LeftTop, EnumDialogArea.CenterTop, EnumDialogArea.RightTop,
            EnumDialogArea.LeftMiddle, EnumDialogArea.CenterMiddle, EnumDialogArea.RightMiddle,
            EnumDialogArea.LeftBottom, EnumDialogArea.CenterBottom, EnumDialogArea.RightBottom
        };

        // Placement: anchored to a screen area, shifted by an offset in GUI units.
        protected EnumDialogArea area;
        protected double offsetX, offsetY;
        protected bool customPosition;

        // GUI scale and window size at the last composing (see CheckLayout).
        float composedScale;
        int composedFrameWidth, composedFrameHeight;

        // Dragging. Allowed only while CanDrag() is true (the settings window is open:
        // the mouse cursor is free then, and nothing gets moved by accident in normal play).
        public Func<bool> CanDrag;
        public Action<EnumDialogArea, double, double> OnDragged;
        // Called when a drag starts (the first move with the button pressed on the HUD).
        public Action OnDragStart;
        // Moves the top-left corner (GUI units, screen) shown while dragging, e.g. to snap it
        // to other elements. The mouse position itself is kept, so moving on lets it go again.
        public delegate void SnapHandler(ref double x, ref double y);
        public SnapHandler Snap;
        bool dragging;

        // The button is down on the HUD, but the mouse hasn't moved yet (screen pixels).
        bool pressed;
        const int DragThreshold = 3;
        double dragX, dragY;            // top-left corner in GUI units, following the mouse
        int lastMouseX, lastMouseY;

        // Top-left corner (GUI units, screen) of this element at the window edges with the
        // default margin, as a preset would place it. Measured when a drag starts.
        public double EdgeLeft { get; private set; }
        public double EdgeTop { get; private set; }
        public double EdgeRight { get; private set; }
        public double EdgeBottom { get; private set; }

        protected bool Dragging => dragging;

        internal static double Scale => RuntimeEnv.GUIScale > 0 ? RuntimeEnv.GUIScale : 1;

        protected DraggableHud(ICoreClientAPI capi, EnumDialogArea area, double? offX, double? offY) : base(capi)
        {
            SetPlacementFields(area, offX, offY);
        }

        // Builds SingleComposer from scratch (the previous one disposed) at the current placement,
        // using DialogBounds, and calls AfterCompose at the end.
        protected abstract void Recompose();

        // Called when the placement changes (before recomposing).
        protected virtual void OnPlacementChanged() { }

        // Null offsets = a preset position with the default margin.
        void SetPlacementFields(EnumDialogArea newArea, double? offX, double? offY)
        {
            area = newArea;
            customPosition = offX.HasValue && offY.HasValue;
            offsetX = offX ?? OffsetX(newArea);
            offsetY = offY ?? OffsetY(newArea);
            OnPlacementChanged();
        }

        public void SetPlacement(EnumDialogArea newArea, double? offX, double? offY)
        {
            SetPlacementFields(newArea, offX, offY);
            ApplyPlacement();
        }

        // Puts the element at its (new) placement. By default composes it again; an element whose
        // look doesn't depend on its place can only move (Reposition).
        protected virtual void ApplyPlacement() => Recompose();

        // Moves the composed element to the alignment and offset of target (DialogBounds) without
        // composing it again: disposing a composer deletes its texture, which took about 30 ms and up
        // to 99 ms in game (measured in tempstormhud). Dragging moves the bounds the same way on every mouse move,
        // and the composer's texture follows them.
        protected void Reposition(ElementBounds target)
        {
            if (SingleComposer == null)
            {
                Recompose();
                return;
            }
            ElementBounds b = SingleComposer.Bounds;
            b.Alignment = target.Alignment;
            b.fixedOffsetX = target.fixedOffsetX;
            b.fixedOffsetY = target.fixedOffsetY;
            b.fixedX = 0;
            b.fixedY = 0;
            b.absMarginX = 0;
            b.absMarginY = 0;
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();

            // The window size is handled now; a GUI scale change still needs composing (CheckLayout).
            composedFrameWidth = capi.Render.FrameWidth;
            composedFrameHeight = capi.Render.FrameHeight;
            if (dragging) ApplyDragPosition();
            else KeepOnScreen();
        }

        // The vanilla coordinates box (HudElementCoordinates) places itself below the first
        // opened GUI aligned exactly RightTop (IGuiAPI.GetDialogBoundsInArea), wherever it is.
        // A dragged HUD anchored top-right uses RightFixed instead: the same position
        // (Y comes from the offset alone), but the coordinates box no longer follows it.
        // One tile of the layout in that corner keeps RightTop (coordinatesBelow), so with the
        // minimap off the coordinates box stacks below the HUD instead of overlapping it.
        static EnumDialogArea LayoutAlignment(EnumDialogArea anchor, bool custom)
        {
            return custom && anchor == EnumDialogArea.RightTop ? EnumDialogArea.RightFixed : anchor;
        }

        // Bounds of the whole element at its placement.
        // coordinatesBelow: anchored top-right, keeps RightTop even with a custom offset, so the
        // coordinates box goes below it.
        protected ElementBounds DialogBounds(bool coordinatesBelow = false)
        {
            EnumDialogArea alignment = coordinatesBelow && area == EnumDialogArea.RightTop
                ? EnumDialogArea.RightTop
                : LayoutAlignment(area, customPosition);
            return ElementStdBounds.AutosizedMainDialog
                .WithAlignment(alignment)
                .WithFixedAlignmentOffset(offsetX, offsetY);
        }

        // To be called right after SingleComposer was composed.
        protected void AfterCompose()
        {
            composedScale = RuntimeEnv.GUIScale;
            composedFrameWidth = capi.Render.FrameWidth;
            composedFrameHeight = capi.Render.FrameHeight;

            if (dragging) ApplyDragPosition();
            else KeepOnScreen();
        }

        // The HUD must stay on screen when the window gets smaller, and sizes in GUI units must
        // follow the GUI scale. The API has no event for either, so this is called on every tick
        // and rebuilds the HUD when the scale or the window size changed.
        public void CheckLayout()
        {
            if (dragging) return;
            if (ScaleChanged
                || capi.Render.FrameWidth != composedFrameWidth
                || capi.Render.FrameHeight != composedFrameHeight)
            {
                OnLayoutChanged();
            }
        }

        // The GUI scale or the window size changed.
        protected virtual void OnLayoutChanged() => Recompose();

        // The GUI scale differs from the one at the last composing.
        protected bool ScaleChanged => RuntimeEnv.GUIScale != composedScale;

        // The game passes mouse events to the GUIs one by one, in its own order rather than the
        // drawing order (GuiManager), until one marks them handled, and GuiDialog's own handlers
        // mark every event over a composer as handled, so a HUD using them takes the clicks meant
        // for a window above it, e.g. the game's settings menu. So the HUD gets mouse events only while it can be dragged (settings window open, or a
        // drag in progress), never calls the base handlers (it has nothing to click) and doesn't
        // start a drag under an opened dialog.
        public override bool ShouldReceiveMouseEvents() => dragging || pressed || (CanDrag != null && CanDrag() && IsOpened());

        // capi.OpenedGuis (IEnumerable<object>), not capi.Gui.OpenedGuis: that one is a List<>,
        // and the game's mod compiler has no reference to System.Collections (CS0012).
        internal static bool IsUnderDialog(ICoreClientAPI capi, int x, int y)
        {
            foreach (object gui in capi.OpenedGuis)
            {
                if (!(gui is GuiDialog dialog) || dialog.DialogType == EnumDialogType.HUD) continue;
                foreach (GuiComposer composer in dialog.Composers.Values)
                {
                    if (composer.Bounds.PointInside(x, y) || IsOnElement(composer, x, y)) return true;
                }
            }
            return false;
        }

        // Elements can stick out of their window, e.g. the tabs beside the world map. The composer's
        // list of them is internal; if it can't be read, only the window itself counts.
        static bool IsOnElement(GuiComposer composer, int x, int y)
        {
            if (!composer.Enabled) return false;
            try
            {
                if (!(LightInfoSystem.Get(composer, "interactiveElements") is IDictionary elements)) return false;
                foreach (object element in elements.Values)
                {
                    if (element is GuiElement e && e.IsPositionInside(x, y)) return true;
                }
            }
            catch (MissingFieldException) { }
            return false;
        }

        public override void OnMouseWheel(MouseWheelEventArgs args) { }

        // Mouse handling follows the game's own dialog dragging (GuiElementDialogTitleBar):
        // switch the bounds to a fixed position, move it by the mouse delta / GUI scale.
        public override void OnMouseDown(MouseEvent args)
        {
            if (!args.Handled && args.Button == EnumMouseButton.Left && CanDrag != null && CanDrag()
                && SingleComposer != null && SingleComposer.Bounds.PointInside(args.X, args.Y)
                && !IsUnderDialog(capi, args.X, args.Y))
            {
                pressed = true;
                lastMouseX = args.X;
                lastMouseY = args.Y;
                args.Handled = true;
                return;
            }
        }

        // Only once the mouse moves: a click alone must not store a position of its own.
        void StartDrag()
        {
            pressed = false;
            if (SingleComposer == null) return;
            ElementBounds b = SingleComposer.Bounds;
            dragging = true;
            dragX = b.absX / Scale;
            dragY = b.absY / Scale;
            MeasureEdges(b);
            OnDragStart?.Invoke();
        }

        public override void OnMouseMove(MouseEvent args)
        {
            if (pressed)
            {
                if (Math.Abs(args.X - lastMouseX) < DragThreshold && Math.Abs(args.Y - lastMouseY) < DragThreshold)
                {
                    args.Handled = true;
                    return;
                }
                StartDrag();
            }
            if (dragging)
            {
                dragX += (args.X - lastMouseX) / Scale;
                dragY += (args.Y - lastMouseY) / Scale;
                lastMouseX = args.X;
                lastMouseY = args.Y;
                ApplyDragPosition();
                args.Handled = true;
                return;
            }
        }

        public override void OnMouseUp(MouseEvent args)
        {
            if (pressed)
            {
                pressed = false;
                args.Handled = true;
                return;
            }
            if (dragging)
            {
                dragging = false;
                args.Handled = true;
                FinishDrag();
                return;
            }
        }

        // Where the game puts this element at the top-left and the bottom-right corner with the
        // default margin (the same calculation as in FinishDrag, so GuiStyle's dialog margins count).
        void MeasureEdges(ElementBounds b)
        {
            b.fixedX = 0;
            b.fixedY = 0;
            b.absMarginX = 0;
            b.absMarginY = 0;

            b.Alignment = EnumDialogArea.LeftTop;
            b.fixedOffsetX = Margin;
            b.fixedOffsetY = Margin;
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();
            EdgeLeft = b.absX / Scale;
            EdgeTop = b.absY / Scale;

            b.Alignment = EnumDialogArea.RightBottom;
            b.fixedOffsetX = -Margin;
            b.fixedOffsetY = -Margin;
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();
            EdgeRight = b.absX / Scale;
            EdgeBottom = b.absY / Scale;
        }

        // Puts the HUD's top-left corner at dragX/dragY (moved by Snap, if set), kept inside the window.
        void ApplyDragPosition()
        {
            ElementBounds b = SingleComposer.Bounds;
            ElementBounds window = capi.Gui.WindowBounds;
            double maxX = Math.Max(0, (window.InnerWidth - b.OuterWidth) / Scale);
            double maxY = Math.Max(0, (window.InnerHeight - b.OuterHeight) / Scale);
            dragX = Math.Clamp(dragX, 0, maxX);
            dragY = Math.Clamp(dragY, 0, maxY);
            double x = dragX;
            double y = dragY;
            Snap?.Invoke(ref x, ref y);

            b.Alignment = EnumDialogArea.None;
            b.fixedOffsetX = 0;
            b.fixedOffsetY = 0;
            b.absMarginX = 0;
            b.absMarginY = 0;
            b.fixedX = Math.Clamp(x, 0, maxX);
            b.fixedY = Math.Clamp(y, 0, maxY);
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();
        }

        // Anchors the dropped HUD (DropAnchor) and stores the offset from that anchor. A HUD near
        // the right edge then stays at that edge when the window is resized.
        void FinishDrag()
        {
            ElementBounds b = SingleComposer.Bounds;
            ElementBounds window = capi.Gui.WindowBounds;
            double x = b.absX;
            double y = b.absY;

            EnumDialogArea anchor = DropAnchor(x + b.OuterWidth / 2, y + b.OuterHeight / 2,
                window.InnerWidth, window.InnerHeight);

            // Where the game puts the HUD for this anchor with no offset.
            b.Alignment = LayoutAlignment(anchor, true);
            b.fixedX = 0;
            b.fixedY = 0;
            b.fixedOffsetX = 0;
            b.fixedOffsetY = 0;
            b.absMarginX = 0;
            b.absMarginY = 0;
            b.MarkDirtyRecursive();
            b.CalcWorldBounds();

            double offX = Math.Round((x - b.absX) / Scale);
            double offY = Math.Round((y - b.absY) / Scale);

            SetPlacement(anchor, offX, offY);
            OnDragged?.Invoke(anchor, offX, offY);
        }

        // The anchor of a dropped HUD: the screen area (3x3 grid) its center is in.
        protected virtual EnumDialogArea DropAnchor(double centerX, double centerY, double width, double height)
        {
            return Anchors[GridIndex(centerY, height) * 3 + GridIndex(centerX, width)];
        }

        protected static int GridIndex(double center, double size)
        {
            if (center < size / 3) return 0;
            if (center > size * 2 / 3) return 2;
            return 1;
        }

        // Shifts the HUD back inside the window if it sticks out (e.g. a custom position
        // after the window got smaller). Only for display: the stored position is kept,
        // so the HUD returns to it when the window is big enough again.
        void KeepOnScreen()
        {
            ElementBounds b = SingleComposer.Bounds;
            ElementBounds window = capi.Gui.WindowBounds;
            if (window.InnerWidth <= 0 || window.InnerHeight <= 0) return; // e.g. minimized window
            double dx = 0;
            double dy = 0;

            if (b.absX + b.OuterWidth > window.InnerWidth) dx = window.InnerWidth - b.OuterWidth - b.absX;
            if (b.absX + dx < 0) dx = -b.absX;
            if (b.absY + b.OuterHeight > window.InnerHeight) dy = window.InnerHeight - b.OuterHeight - b.absY;
            if (b.absY + dy < 0) dy = -b.absY;

            if (dx == 0 && dy == 0) return;
            b.fixedOffsetX += dx / Scale;
            b.fixedOffsetY += dy / Scale;
            b.CalcWorldBounds();
        }

        // The offset is added after alignment (ElementBounds.calcMarginFromAlignment),
        // so it points inwards: negative from the right/bottom edge, zero on a centered axis.
        internal static double OffsetX(EnumDialogArea a)
        {
            switch (a)
            {
                case EnumDialogArea.LeftTop:
                case EnumDialogArea.LeftMiddle:
                case EnumDialogArea.LeftBottom:
                    return Margin;
                case EnumDialogArea.RightTop:
                case EnumDialogArea.RightMiddle:
                case EnumDialogArea.RightBottom:
                    return -Margin;
                default:
                    return 0;
            }
        }

        internal static double OffsetY(EnumDialogArea a)
        {
            switch (a)
            {
                case EnumDialogArea.LeftTop:
                case EnumDialogArea.CenterTop:
                case EnumDialogArea.RightTop:
                    return Margin;
                case EnumDialogArea.LeftBottom:
                case EnumDialogArea.CenterBottom:
                case EnumDialogArea.RightBottom:
                    return -Margin;
                default:
                    return 0;
            }
        }
    }
}
