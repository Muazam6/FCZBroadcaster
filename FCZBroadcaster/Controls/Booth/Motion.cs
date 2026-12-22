using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FCZBroadcaster.Controls.Booth
{
    public enum EnterFrom { None, Up, Left, Right }

    /// <summary>Page transitions: cards spring in one after another when their page opens.</summary>
    public static class Motion
    {
        /// <summary>+1 when moving down the menu, −1 when moving up.</summary>
        public static int Direction { get; set; } = 1;

        // Set on a page: plays the entrance each time the page becomes visible
        public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached("Page", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPage));
        public static void SetPage(DependencyObject d, bool v) => d.SetValue(PageProperty, v);
        public static bool GetPage(DependencyObject d) => (bool)d.GetValue(PageProperty);

        // Optional: where an element comes in from. Everything using the "Card" style enters from below by itself
        public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached("Enter", typeof(EnterFrom), typeof(Motion), new PropertyMetadata(EnterFrom.None));
        public static void SetEnter(DependencyObject d, EnterFrom v) => d.SetValue(EnterProperty, v);
        public static EnterFrom GetEnter(DependencyObject d) => (EnterFrom)d.GetValue(EnterProperty);

        // Set on a list: its visible rows slide in one by one
        public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached("Rows", typeof(bool), typeof(Motion), new PropertyMetadata(false));
        public static void SetRows(DependencyObject d, bool v) => d.SetValue(RowsProperty, v);
        public static bool GetRows(DependencyObject d) => (bool)d.GetValue(RowsProperty);

        // Set on one element: pops in when it is loaded (dialogs, pop-up messages)
        public static readonly DependencyProperty PopProperty = DependencyProperty.RegisterAttached("Pop", typeof(EnterFrom), typeof(Motion), new PropertyMetadata(EnterFrom.None, OnPop));
        public static void SetPop(DependencyObject d, EnterFrom v) => d.SetValue(PopProperty, v);
        public static EnterFrom GetPop(DependencyObject d) => (EnterFrom)d.GetValue(PopProperty);

        private static void OnPage(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement page && (bool)e.NewValue)
                page.IsVisibleChanged += (_, _) => { if (page.IsVisible) PlayPage(page); };
        }

        private static void OnPop(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el)
                el.Loaded += (_, _) => Animate(el, GetPop(el), 0);
        }

        private static void PlayPage(FrameworkElement page)
        {
            if (!BoothClock.Enabled) return;
            try
            {
                page.UpdateLayout();
                var cards = new List<FrameworkElement>();
                var lists = new List<ItemsControl>();
                Collect(page, cards, lists, inside: false);
                for (int i = 0; i < cards.Count; i++)
                    Animate(cards[i], EntryOf(cards[i]), 0.05 + Math.Min(i, 9) * 0.05);
                foreach (var list in lists)
                {
                    int shown = 0;
                    for (int i = 0; i < list.Items.Count && shown < 22 && i < 400; i++)
                    {
                        if (list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement row && row.IsVisible)
                            Animate(row, EnterFrom.Right, 0.18 + shown++ * 0.03, 26);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Page animation skipped: {ex.Message}");
            }
        }

        private static EnterFrom EntryOf(FrameworkElement fe)
        {
            var set = GetEnter(fe);
            if (set != EnterFrom.None || fe is not Border) return set;
            var card = Application.Current?.TryFindResource("Card") as Style;
            for (var style = fe.Style; style != null && card != null; style = style.BasedOn)
                if (ReferenceEquals(style, card)) return EnterFrom.Up;
            return EnterFrom.None;
        }

        private static void Collect(DependencyObject root, List<FrameworkElement> cards, List<ItemsControl> lists, bool inside)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                bool nowInside = inside;
                if (child is FrameworkElement fe)
                {
                    if (fe.Visibility != Visibility.Visible) continue;
                    if (fe is ItemsControl ic && GetRows(ic)) lists.Add(ic);
                    if (!inside && EntryOf(fe) != EnterFrom.None) { cards.Add(fe); nowInside = true; }
                }
                Collect(child, cards, lists, nowInside);
            }
        }

        /// <summary>Slide + slight grow + fade, with a small overshoot. Leaves no transform behind (text stays sharp).</summary>
        public static void Animate(FrameworkElement el, EnterFrom from, double delay, double distance = 50)
        {
            if (!BoothClock.Enabled || from == EnterFrom.None) return;
            var move = new TranslateTransform();
            var grow = new ScaleTransform(1, 1);
            var group = new TransformGroup();
            group.Children.Add(grow);
            group.Children.Add(move);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = group;

            var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 };
            double start = from == EnterFrom.Left ? -distance * 1.6 : from == EnterFrom.Right ? distance : distance * Direction;
            var slide = Keys(start, 0, delay, 0.5, spring);
            slide.Completed += (_, _) => { if (ReferenceEquals(el.RenderTransform, group)) el.ClearValue(UIElement.RenderTransformProperty); };
            move.BeginAnimation(from == EnterFrom.Up ? TranslateTransform.YProperty : TranslateTransform.XProperty, slide);
            if (from == EnterFrom.Up)
            {
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, Keys(0.94, 1, delay, 0.5, spring));
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, Keys(0.94, 1, delay, 0.5, spring));
            }
            var fade = Keys(0, 1, delay, 0.24, null);
            fade.FillBehavior = FillBehavior.Stop;
            el.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private static DoubleAnimationUsingKeyFrames Keys(double from, double to, double delay, double length, IEasingFunction? ease)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(delay))));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(delay + length)), ease));
            return a;
        }
    }

    /// <summary>Two columns when there is room, one column when the chatroom is dragged wide.</summary>
    public class SplitPanel : Panel
    {
        public static readonly DependencyProperty LeftWidthProperty = DependencyProperty.Register(nameof(LeftWidth), typeof(double), typeof(SplitPanel),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
        public static readonly DependencyProperty SplitAtProperty = DependencyProperty.Register(nameof(SplitAt), typeof(double), typeof(SplitPanel),
            new FrameworkPropertyMetadata(680.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
        /// <summary>Fixed width of the first column; 0 = two equal columns.</summary>
        public double LeftWidth { get => (double)GetValue(LeftWidthProperty); set => SetValue(LeftWidthProperty, value); }
        /// <summary>Below this width the columns are stacked.</summary>
        public double SplitAt { get => (double)GetValue(SplitAtProperty); set => SetValue(SplitAtProperty, value); }
        private const double Gap = 8;

        private bool Split(double w) => w >= SplitAt && InternalChildren.Count > 1;
        private double Left(double w) => LeftWidth > 0 ? LeftWidth : Math.Max(0, (w - Gap) / 2);

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsInfinity(available.Width) ? 900 : available.Width, h = 0;
            bool split = Split(w);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var c = InternalChildren[i];
                double cw = !split ? w : i == 0 ? Left(w) : Math.Max(0, w - Gap - Left(w));
                c.Measure(new Size(cw, double.PositiveInfinity));
                h = split ? Math.Max(h, c.DesiredSize.Height) : h + c.DesiredSize.Height + (i > 0 && c.DesiredSize.Height > 0 ? Gap : 0);
            }
            return new Size(w, h);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double w = final.Width, y = 0;
            bool split = Split(w);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var c = InternalChildren[i];
                double ch = c.DesiredSize.Height;
                if (split)
                    c.Arrange(i == 0 ? new Rect(0, 0, Left(w), ch) : new Rect(Left(w) + Gap, 0, Math.Max(0, w - Gap - Left(w)), ch));
                else
                {
                    c.Arrange(new Rect(0, y, w, ch));
                    y += ch + (ch > 0 ? Gap : 0);
                }
            }
            return final;
        }
    }
}
