using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenDock
{
    // A wrapping grid that builds only the tiles you can see (plus a row either side). WPF's WrapPanel builds every
    // tile of a folder at once, so a folder of thousands of files -- or Photos' 800 pictures -- took seconds to open
    // and kept all of them in memory. All the tiles are the same size, as in Finder's icon and Photos views.
    class VirtualWrapPanel : VirtualizingPanel, IScrollInfo
    {
        Size cell = new Size(0, 0), extent, viewport;
        Point offset;
        int first = -1, last = -1;

        // ---------- layout ----------

        int Count { get { var o = ItemsControl.GetItemsOwner(this); return o == null ? 0 : o.Items.Count; } }

        int PerRow(double width) { return cell.Width <= 0 ? 1 : Math.Max(1, (int)Math.Floor((width + 0.5) / cell.Width)); }

        protected override Size MeasureOverride(Size available)
        {
            var _ = InternalChildren;   // (the generator exists only once this has been read)
            var gen = (IItemContainerGenerator)ItemContainerGenerator;
            int count = Count;
            if (count == 0)
            {
                CleanUp(-1, -1);
                first = last = -1;
                Update(new Size(0, 0), available);
                return new Size(0, 0);
            }
            if (double.IsInfinity(available.Width)) available.Width = cell.Width > 0 ? cell.Width * 4 : 600;
            if (double.IsInfinity(available.Height)) available.Height = cell.Height > 0 ? cell.Height * 4 : 600;

            if (cell.Width <= 0 || cell.Height <= 0) MeasureCell(gen);
            if (cell.Width <= 0 || cell.Height <= 0) return new Size(0, 0);

            int perRow = PerRow(available.Width), rows = (count + perRow - 1) / perRow;
            var ext = new Size(perRow * cell.Width, rows * cell.Height);
            Update(ext, available);

            int firstRow = Math.Max(0, (int)Math.Floor(offset.Y / cell.Height) - 1);
            int lastRow = Math.Min(rows - 1, (int)Math.Ceiling((offset.Y + available.Height) / cell.Height));
            first = firstRow * perRow;
            last = Math.Min(count - 1, (lastRow + 1) * perRow - 1);
            Realize(gen, first, last);
            CleanUp(first, last);
            return new Size(Math.Min(available.Width, ext.Width), Math.Min(available.Height, ext.Height));
        }

        // The tile size: the first tile, measured on its own (and again whenever the tiles change look).
        void MeasureCell(IItemContainerGenerator gen)
        {
            var pos = gen.GeneratorPositionFromIndex(0);
            using (gen.StartAt(pos, GeneratorDirection.Forward, true))
            {
                bool isNew;
                var el = gen.GenerateNext(out isNew) as UIElement;
                if (el == null) return;
                if (isNew) { InsertInternalChild(0, el); gen.PrepareItemContainer(el); }
                el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                cell = el.DesiredSize;
            }
        }

        void Realize(IItemContainerGenerator gen, int from, int to)
        {
            var start = gen.GeneratorPositionFromIndex(from);
            int childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
            using (gen.StartAt(start, GeneratorDirection.Forward, true))
            {
                for (int i = from; i <= to; i++, childIndex++)
                {
                    bool isNew;
                    var el = gen.GenerateNext(out isNew) as UIElement;
                    if (el == null) break;
                    if (isNew)
                    {
                        if (childIndex >= InternalChildren.Count) AddInternalChild(el); else InsertInternalChild(childIndex, el);
                        gen.PrepareItemContainer(el);
                    }
                    el.Measure(cell);
                }
            }
        }

        void CleanUp(int from, int to)
        {
            var gen = (IItemContainerGenerator)ItemContainerGenerator;
            for (int i = InternalChildren.Count - 1; i >= 0; i--)
            {
                var pos = new GeneratorPosition(i, 0);
                int index = gen.IndexFromGeneratorPosition(pos);
                if (index < from || index > to) { gen.Remove(pos, 1); RemoveInternalChildRange(i, 1); }
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var gen = (IItemContainerGenerator)ItemContainerGenerator;
            if (cell.Width <= 0) return finalSize;
            int perRow = PerRow(finalSize.Width);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                int index = gen.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
                if (index < 0) continue;
                InternalChildren[i].Arrange(new Rect(new Point((index % perRow) * cell.Width - offset.X, (index / perRow) * cell.Height - offset.Y), cell));
            }
            return finalSize;
        }

        protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
        {
            switch (args.Action)
            {
                case NotifyCollectionChangedAction.Remove:
                case NotifyCollectionChangedAction.Replace:
                    RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                    break;
                case NotifyCollectionChangedAction.Move:
                    RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    cell = new Size(0, 0);   // (the tiles may look different now)
                    if (InternalChildren.Count > 0) RemoveInternalChildRange(0, InternalChildren.Count);
                    break;
            }
            InvalidateMeasure();
        }

        protected override void BringIndexIntoView(int index)
        {
            if (cell.Height <= 0 || index < 0) return;
            int row = index / PerRow(viewport.Width);
            double top = row * cell.Height, bottom = top + cell.Height;
            if (top < offset.Y) SetVerticalOffset(top);
            else if (bottom > offset.Y + viewport.Height) SetVerticalOffset(bottom - viewport.Height);
        }

        // ---------- scrolling ----------

        void Update(Size ext, Size view)
        {
            bool changed = ext != extent || view != viewport;
            extent = ext; viewport = view;
            double max = Math.Max(0, extent.Height - viewport.Height);
            if (offset.Y > max) offset.Y = max;
            offset.X = 0;
            if (changed && ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();
        }

        public ScrollViewer ScrollOwner { get; set; }
        public bool CanHorizontallyScroll { get; set; }
        public bool CanVerticallyScroll { get; set; }
        public double ExtentWidth { get { return extent.Width; } }
        public double ExtentHeight { get { return extent.Height; } }
        public double ViewportWidth { get { return viewport.Width; } }
        public double ViewportHeight { get { return viewport.Height; } }
        public double HorizontalOffset { get { return offset.X; } }
        public double VerticalOffset { get { return offset.Y; } }

        public void SetHorizontalOffset(double value) { }
        public void SetVerticalOffset(double value)
        {
            value = Math.Max(0, Math.Min(value, Math.Max(0, extent.Height - viewport.Height)));
            if (Math.Abs(value - offset.Y) < 0.01) return;
            offset.Y = value;
            if (ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();
            InvalidateMeasure();
        }

        double Line { get { return Math.Max(24, cell.Height / 3); } }
        public void LineUp() { SetVerticalOffset(offset.Y - Line); }
        public void LineDown() { SetVerticalOffset(offset.Y + Line); }
        public void LineLeft() { }
        public void LineRight() { }
        public void PageUp() { SetVerticalOffset(offset.Y - viewport.Height); }
        public void PageDown() { SetVerticalOffset(offset.Y + viewport.Height); }
        public void PageLeft() { }
        public void PageRight() { }
        public void MouseWheelUp() { SetVerticalOffset(offset.Y - Line * 1.5); }
        public void MouseWheelDown() { SetVerticalOffset(offset.Y + Line * 1.5); }
        public void MouseWheelLeft() { }
        public void MouseWheelRight() { }

        public Rect MakeVisible(Visual visual, Rect rectangle)
        {
            var el = visual as UIElement;
            if (el == null) return rectangle;
            int i = InternalChildren.IndexOf(el);
            if (i < 0) return rectangle;
            int index = ((IItemContainerGenerator)ItemContainerGenerator).IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            BringIndexIntoView(index);
            return rectangle;
        }
    }
}
