using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using FCZBroadcaster.Helpers;

namespace FCZBroadcaster.Controls.Booth
{
    /// <summary>One shared ~30 fps clock for every animated studio element. It stops by itself when nothing moves.</summary>
    public static class BoothClock
    {
        private static readonly List<BoothElement> Items = new();
        private static readonly Stopwatch Watch = Stopwatch.StartNew();
        private static double _last;
        private static double _idleSince;
        private static bool _running;
        private static bool _enabled = true;

        /// <summary>The "Animations" switch in Settings.</summary>
        public static bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                foreach (var item in Items.ToArray()) item.Refresh();
                Wake();
            }
        }

        public static double Time { get; private set; }

        internal static void Add(BoothElement e) { if (!Items.Contains(e)) Items.Add(e); Wake(); }
        internal static void Remove(BoothElement e) => Items.Remove(e);

        internal static void Wake()
        {
            _idleSince = Watch.Elapsed.TotalSeconds;
            if (_running || !_enabled) return;
            _running = true;
            _last = _idleSince;
            CompositionTarget.Rendering += OnRendering;
        }

        private static void Stop()
        {
            if (!_running) return;
            _running = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private static void OnRendering(object? sender, EventArgs e)
        {
            double now = Watch.Elapsed.TotalSeconds;
            if (now - _last < 0.029) return;                       // every second screen refresh is plenty
            double dt = Math.Min(0.1, now - _last);
            _last = now;

            if (!_enabled) { Stop(); return; }
            if (Application.Current?.MainWindow is { WindowState: WindowState.Minimized }) return;

            Time += dt;
            bool moving = false;
            bool pulse = false;
            for (int i = 0; i < Items.Count; i++)
            {
                moving |= Items[i].NeedsFrames;
                pulse |= Items[i].UsesMusic;
            }
            if (pulse && moving) AudioPulse.Update(dt);

            var list = Items.ToArray();
            foreach (var item in list) item.Tick(dt);

            if (moving) _idleSince = now;
            else if (now - _idleSince > 1.5) Stop();
        }
    }

    /// <summary>Base for the hand-drawn animated parts. Draws only while visible.</summary>
    public abstract class BoothElement : FrameworkElement
    {
        private readonly DrawingVisual _main = new();
        private readonly Dictionary<string, Brush> _brushes = new();
        protected readonly VisualCollection Parts;
        private bool _attached;

        protected BoothElement()
        {
            Parts = new VisualCollection(this) { _main };
            IsHitTestVisible = false;
            IsVisibleChanged += (_, _) => Attach(IsVisible);
            Unloaded += (_, _) => Attach(false);
            Loaded += (_, _) => { if (IsVisible) Attach(true); };
        }

        protected override int VisualChildrenCount => Parts?.Count ?? 0;
        protected override Visual GetVisualChild(int index) => Parts[index];

        /// <summary>True while the element is actually moving.</summary>
        internal virtual bool NeedsFrames => true;
        internal virtual bool UsesMusic => false;
        protected static bool Animated => BoothClock.Enabled;
        protected static double T => BoothClock.Time;

        private void Attach(bool on)
        {
            if (on == _attached) return;
            _attached = on;
            if (on)
            {
                Services.Configuration.ThemeService.ThemeApplied += OnTheme;
                BoothClock.Add(this);
                Refresh();
            }
            else
            {
                Services.Configuration.ThemeService.ThemeApplied -= OnTheme;
                BoothClock.Remove(this);
            }
        }

        private void OnTheme(Models.AppTheme _) => Dispatcher.BeginInvoke(new Action(Refresh));

        /// <summary>Redraw everything (size, theme or a property changed).</summary>
        internal void Refresh()
        {
            _brushes.Clear();
            Rebuild();
            Paint(0);
            BoothClock.Wake();
        }

        internal void Tick(double dt)
        {
            if (NeedsFrames) OnTick(dt);
        }

        protected virtual void OnTick(double dt) => Paint(dt);

        /// <summary>Re-create cached parts. Called when the size or theme changes.</summary>
        protected virtual void Rebuild() { }

        protected void Paint(double dt)
        {
            if (ActualWidth < 2 || ActualHeight < 2) return;
            using var dc = _main.RenderOpen();
            Draw(dc, ActualWidth, ActualHeight, dt);
        }

        protected abstract void Draw(DrawingContext dc, double w, double h, double dt);

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            Refresh();
        }

        protected Brush Res(string key)
        {
            if (_brushes.TryGetValue(key, out var b)) return b;
            b = TryFindResource(key) as Brush ?? Brushes.Gray;
            _brushes[key] = b;
            return b;
        }

        protected static DependencyProperty Prop<TOwner, T>(string name, T def) where TOwner : BoothElement =>
            DependencyProperty.Register(name, typeof(T), typeof(TOwner), new PropertyMetadata(def, (d, _) => ((BoothElement)d).OnValueChanged()));

        private void OnValueChanged()
        {
            if (!_attached) return;
            if (Animated && NeedsFrames) BoothClock.Wake();
            else { Paint(0); BoothClock.Wake(); }
        }

        // ---- small drawing helpers ----
        protected static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        protected internal static SolidColorBrush Fill(uint c, double opacity = 1)
        {
            var b = new SolidColorBrush(Rgb(c)) { Opacity = opacity };
            b.Freeze();
            return b;
        }
        protected internal static Pen Line(Brush b, double width, bool round = true)
        {
            var p = new Pen(b, width);
            if (round) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round; }
            if (b.IsFrozen) p.Freeze();
            return p;
        }
        protected static Geometry Shape(string data) { var g = Geometry.Parse(data); if (g.CanFreeze) g.Freeze(); return g; }
        protected static double Ease(double from, double to, double dt, double speed) => from + (to - from) * Math.Min(1, dt * speed);
        protected static void Turn(DrawingContext dc, double angle, double cx, double cy, double dx = 0, double dy = 0)
        {
            var m = Matrix.Identity;
            m.RotateAt(angle, cx, cy);
            m.Translate(dx, dy);
            dc.PushTransform(new MatrixTransform(m));
        }
        protected static Geometry TopRounded(double w, double h, double r) =>
            new RectangleGeometry(new Rect(0, 0, w, h + r + 1), r, r);
    }
}
