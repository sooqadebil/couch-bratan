using System;
using System.Windows;
using System.Windows.Controls;

namespace CouchBratan.UI
{
    /// <summary>
    /// Окно прокрутки: содержимое раскладывается во всю свою высоту и сдвигается трансформацией,
    /// а показывается только видимая часть. Обычный Grid подрезал бы содержимое по высоте окна,
    /// и при прокрутке нижние ряды оказывались обрезанными по прямой линии.
    /// </summary>
    public class ScrollHost : Grid
    {
        public ScrollHost() { ClipToBounds = true; }

        protected override Size MeasureOverride(Size available)
        {
            double w = 0, h = 0;
            foreach (UIElement c in InternalChildren)
            {
                c.Measure(new Size(available.Width, double.PositiveInfinity));
                w = Math.Max(w, c.DesiredSize.Width);
                h = Math.Max(h, c.DesiredSize.Height);
            }
            return new Size(double.IsInfinity(available.Width) ? w : Math.Min(w, available.Width),
                            double.IsInfinity(available.Height) ? h : Math.Min(h, available.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            foreach (UIElement c in InternalChildren)
                c.Arrange(new Rect(0, 0, final.Width, Math.Max(final.Height, c.DesiredSize.Height)));
            return final;
        }
    }
}
