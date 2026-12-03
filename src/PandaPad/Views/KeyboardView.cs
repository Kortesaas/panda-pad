using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using PandaPad.Core.Model;
using PandaPad.Services;
using PandaPad.ViewModels;
using Ellipse = System.Windows.Shapes.Ellipse;
using Path = System.Windows.Shapes.Path;

namespace PandaPad.Views
{
    /// <summary>
    /// The interactive, top-down PandaPad. Everything is vector-drawn from the traced
    /// geometry in <see cref="KeyboardArt"/> so it stays crisp at any size and DPI.
    /// Labels live in callouts around the keyboard so the holds stay unobstructed.
    /// </summary>
    public sealed class KeyboardView : Viewbox
    {
        private const double StageW = 1580, StageH = 770, OffsetY = 66;
        private static readonly Point KnobC = new(KeyboardArt.KnobCenter.X, KeyboardArt.KnobCenter.Y + OffsetY);

        private readonly Canvas _stage = new() { Width = StageW, Height = StageH, ClipToBounds = false };
        private readonly Dictionary<InputId, HoldParts> _parts = new();
        private readonly Dictionary<InputId, Callout> _callouts = new();
        private readonly Random _rng = new(7);
        private MainViewModel? _vm;
        private DispatcherTimer? _lightTimer;
        private InputId? _litKey;
        private int _cycleTick;

        private sealed class HoldParts
        {
            public FrameworkElement Root = null!;
            public Shape Body = null!;
            public UIElement HoverRing = null!;
            public UIElement SelectRing = null!;
            public UIElement SelectGlow = null!;
            public Ellipse Led = null!;
            public Geometry Outline = null!;
            public Point Center;
            public Canvas FxLayer = null!;
        }

        private sealed class Callout
        {
            public Border Root = null!;
            public TextBlock Text = null!;
            public Path Icon = null!;
            public Ellipse ChangedDot = null!;
            public Border ErrorDot = null!;
        }

        public KeyboardView()
        {
            Stretch = Stretch.Uniform;
            StretchDirection = StretchDirection.Both;
            Child = _stage;
            Focusable = false;
            DataContextChanged += (_, _) => Bind(DataContext as MainViewModel);
            ThemeService.ThemeChanged += (_, _) => Build();
            Unloaded += (_, _) => _lightTimer?.Stop();
        }

        private void Bind(MainViewModel? vm)
        {
            if (_vm != null)
                _vm.PropertyChanged -= OnVmChanged;
            _vm = vm;
            if (vm == null)
                return;
            vm.PropertyChanged += OnVmChanged;
            foreach (var slot in vm.Slots)
            {
                slot.PropertyChanged += (_, _) => UpdateSlot(slot);
                slot.Pressed += (_, _) => PressFx(slot.Id, physical: true);
            }
            vm.InputWritten += (_, id) => Pulse(id, 0.55);
            vm.ApplySucceeded += (_, _) => SuccessSweep();
            Build();
        }

        private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainViewModel.Stage) or nameof(MainViewModel.LightingMode) or "")
                UpdateLighting();
        }

        // =============================================================== build
        private void Build()
        {
            if (_vm == null)
                return;
            _stage.Children.Clear();
            _parts.Clear();
            _callouts.Clear();
            bool dark = ThemeService.IsDark;

            var board = new Canvas { Width = KeyboardArt.CanvasWidth, Height = KeyboardArt.CanvasHeight };
            Canvas.SetTop(board, OffsetY);
            _stage.Children.Add(board);

            DrawPlate(board, dark);
            DrawBases(board, dark);
            foreach (var hold in KeyboardArt.Holds)
                DrawHold(board, hold, dark);
            DrawKnob(dark);
            DrawCallouts(dark);

            foreach (var slot in _vm.Slots)
                UpdateSlot(slot);
            UpdateLighting();
        }

        private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private static Color FromUInt(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
        private static Color ResColor(string key) => (Color)Application.Current.Resources[key];

        private void DrawPlate(Canvas board, bool dark)
        {
            var r = KeyboardArt.Plate;
            var shadow = new Rectangle
            {
                Width = r.Width, Height = r.Height, RadiusX = KeyboardArt.PlateRadius, RadiusY = KeyboardArt.PlateRadius,
                Fill = new SolidColorBrush(Color.FromArgb(dark ? (byte)150 : (byte)70, 0, 0, 0)),
                Effect = new BlurEffect { Radius = 40 },
            };
            Place(board, shadow, r.X, r.Y + 18);

            var top = dark ? Color.FromRgb(0x2E, 0x33, 0x42) : Color.FromRgb(0xD5, 0xDA, 0xE4);
            var bottom = dark ? Color.FromRgb(0x20, 0x24, 0x30) : Color.FromRgb(0xC3, 0xC9, 0xD6);
            var plate = new Rectangle
            {
                Width = r.Width, Height = r.Height, RadiusX = KeyboardArt.PlateRadius, RadiusY = KeyboardArt.PlateRadius,
                Fill = new LinearGradientBrush(top, bottom, 90),
                Stroke = new LinearGradientBrush(Color.FromArgb(dark ? (byte)90 : (byte)200, 255, 255, 255), Color.FromArgb(dark ? (byte)18 : (byte)60, 255, 255, 255), 90),
                StrokeThickness = 2,
            };
            Place(board, plate, r.X, r.Y);
            // inner bevel of the acrylic edge
            var bevel = new Rectangle
            {
                Width = r.Width - 18, Height = r.Height - 18, RadiusX = KeyboardArt.PlateRadius - 9, RadiusY = KeyboardArt.PlateRadius - 9,
                Stroke = new SolidColorBrush(Color.FromArgb(dark ? (byte)16 : (byte)50, 255, 255, 255)), StrokeThickness = 1.5,
            };
            Place(board, bevel, r.X + 9, r.Y + 9);

            foreach (var s in KeyboardArt.Screws)
                DrawScrew(board, s, 9.5, brass: true);
        }

        private static void DrawScrew(Canvas c, Point p, double r, bool brass)
        {
            var light = brass ? Color.FromRgb(0xE2, 0xD2, 0xA4) : Color.FromRgb(0xE4, 0xE7, 0xEE);
            var deep = brass ? Color.FromRgb(0x84, 0x74, 0x4A) : Color.FromRgb(0x7E, 0x85, 0x94);
            var head = new Ellipse
            {
                Width = r * 2, Height = r * 2,
                Fill = new RadialGradientBrush(light, deep) { GradientOrigin = new Point(0.3, 0.28), Center = new Point(0.4, 0.38), RadiusX = 0.75, RadiusY = 0.75 },
                Stroke = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), StrokeThickness = 1,
                IsHitTestVisible = false,
            };
            Place(c, head, p.X - r, p.Y - r);
            var cross = new Path
            {
                Data = new GeometryGroup { Children = { new LineGeometry(new Point(p.X - r * 0.55, p.Y), new Point(p.X + r * 0.55, p.Y)), new LineGeometry(new Point(p.X, p.Y - r * 0.55), new Point(p.X, p.Y + r * 0.55)) } },
                Stroke = new SolidColorBrush(Color.FromArgb(170, 20, 20, 24)), StrokeThickness = Math.Max(1.6, r * 0.2), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = new RotateTransform(22, p.X, p.Y),
                IsHitTestVisible = false,
            };
            c.Children.Add(cross);
        }

        private void DrawBases(Canvas board, bool dark)
        {
            double size = KeyboardArt.BaseSize;
            foreach (var hold in KeyboardArt.Holds)
            {
                var c = hold.Center;
                var b = new Rectangle
                {
                    Width = size, Height = size, RadiusX = KeyboardArt.BaseRadius, RadiusY = KeyboardArt.BaseRadius,
                    Fill = new LinearGradientBrush(Color.FromRgb(0x23, 0x25, 0x2C), Color.FromRgb(0x14, 0x15, 0x1A), 90),
                    Stroke = new LinearGradientBrush(Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90), StrokeThickness = 1.5,
                    IsHitTestVisible = false,
                };
                Place(board, b, c.X - size / 2, c.Y - size / 2);
            }
        }

        private void DrawHold(Canvas board, HoldArt art, bool dark)
        {
            var id = (InputId)art.Key;
            var color = FromUInt(art.Color);
            var outline = Geometry.Parse(art.Outline);
            outline.Freeze();

            var root = new Canvas { Width = KeyboardArt.CanvasWidth, Height = KeyboardArt.CanvasHeight, Background = null };
            var center = art.Center;
            root.RenderTransform = new ScaleTransform(1, 1, center.X, center.Y);
            board.Children.Add(root);

            // LED glow (lighting stage)
            var led = new Ellipse
            {
                Width = 360, Height = 320, Opacity = 0, IsHitTestVisible = false,
                Fill = new RadialGradientBrush(Color.FromArgb(255, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)),
                Effect = new BlurEffect { Radius = 26 },
            };
            Place(root, led, center.X - 180, center.Y - 160);

            // shadow
            root.Children.Add(new Path
            {
                Data = outline, Fill = new SolidColorBrush(Color.FromArgb(dark ? (byte)170 : (byte)90, 0, 0, 0)),
                RenderTransform = new TranslateTransform(5, 12), Effect = new BlurEffect { Radius = 22 }, IsHitTestVisible = false,
            });

            // selection glow + ring (drawn under the body so only the outer half shows)
            var glow = new Path { Data = outline, Stroke = Res("B.Accent"), StrokeThickness = 26, Opacity = 0, IsHitTestVisible = false, Effect = new BlurEffect { Radius = 16 }, StrokeLineJoin = PenLineJoin.Round };
            var ring = new Path { Data = outline, Stroke = Res("B.Ice"), StrokeThickness = 9, Opacity = 0, IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round };
            var hover = new Path { Data = outline, Stroke = new SolidColorBrush(Color.FromArgb(dark ? (byte)120 : (byte)150, dark ? (byte)255 : (byte)36, dark ? (byte)255 : (byte)75, 255)), StrokeThickness = 8, Opacity = 0, IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round };
            root.Children.Add(glow);
            root.Children.Add(ring);
            root.Children.Add(hover);

            // body
            var body = new Path
            {
                Data = outline,
                Fill = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Mix(color, Colors.White, 0.28), 0),
                    new GradientStop(color, 0.42),
                    new GradientStop(Mix(color, Colors.Black, 0.30), 1),
                }, new Point(0.1, 0), new Point(0.9, 1)),
                Cursor = Cursors.Hand,
            };
            root.Children.Add(body);

            // inner rim shading and sheen, clipped to the hold
            var clip = outline;
            root.Children.Add(new Path { Data = outline, Stroke = new SolidColorBrush(Mix(color, Colors.Black, 0.45)), StrokeThickness = 10, Opacity = 0.45, Clip = clip, IsHitTestVisible = false, Effect = new BlurEffect { Radius = 6 } });
            root.Children.Add(new Path
            {
                Data = outline, IsHitTestVisible = false, Clip = clip,
                Fill = new RadialGradientBrush(Color.FromArgb(95, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Center = new Point(0.32, 0.26), GradientOrigin = new Point(0.3, 0.22), RadiusX = 0.55, RadiusY = 0.5 },
            });
            root.Children.Add(new Path { Data = outline, Stroke = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), StrokeThickness = 2, RenderTransform = new TranslateTransform(1.5, 2), Clip = clip, IsHitTestVisible = false });

            foreach (var p in art.Pockets)
                DrawRecess(root, p, color, deep: true);
            foreach (var d in art.Dimples)
                DrawRecess(root, d, color, deep: false);
            DrawScrew(root, art.Bolt, 19, brass: false);

            var fx = new Canvas { IsHitTestVisible = false };
            root.Children.Add(fx);

            body.MouseEnter += (_, _) => Fade(hover, 1, 120);
            body.MouseLeave += (_, _) => Fade(hover, 0, 160);
            body.MouseLeftButtonDown += (_, e) => { OnInputClicked(id); e.Handled = true; };
            body.ToolTip = null;

            _parts[id] = new HoldParts { Root = root, Body = body, HoverRing = hover, SelectRing = ring, SelectGlow = glow, Led = led, Outline = outline, Center = center, FxLayer = fx };
        }


        private static void DrawRecess(Canvas c, ArtEllipse p, Color color, bool deep)
        {
            var dark = Mix(color, Colors.Black, deep ? 0.62 : 0.42);
            var mid = Mix(color, Colors.Black, deep ? 0.35 : 0.2);
            var rec = new Ellipse
            {
                Width = p.RadiusX * 2, Height = p.RadiusY * 2, IsHitTestVisible = false,
                Fill = new RadialGradientBrush(dark, mid) { GradientOrigin = new Point(0.45, 0.35), Center = new Point(0.5, 0.45), RadiusX = 0.6, RadiusY = 0.6 },
                Stroke = new LinearGradientBrush(Color.FromArgb(150, 0, 0, 0), Color.FromArgb(110, 255, 255, 255), 90), StrokeThickness = deep ? 3 : 2,
                RenderTransform = new RotateTransform(p.Angle, p.RadiusX, p.RadiusY),
            };
            Place(c, rec, p.X - p.RadiusX, p.Y - p.RadiusY);
        }

        // knob ----------------------------------------------------------------
        private Path? _arcLeft, _arcRight;
        private Ellipse? _knobFace, _knobRing, _knobHover;
        private RotateTransform? _knobRotate;
        private double _knobAngle;

        /// <summary>One detent of the encoder, in degrees.</summary>
        private const double KnobDetent = 18;

        /// <summary>Turn the knob hold by one detent (clockwise for "turn right").</summary>
        internal void RotateKnobForQa(int notches) { for (int i = 0; i < Math.Abs(notches); i++) RotateKnob(notches > 0); }

        private void RotateKnob(bool clockwise)
        {
            if (_knobRotate == null) return;
            double from = _knobRotate.Angle;
            _knobAngle += clockwise ? KnobDetent : -KnobDetent;
            var anim = new DoubleAnimation(from, _knobAngle, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            _knobRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
        }

        private void DrawKnob(bool dark)
        {
            double R = KeyboardArt.KnobRadius;
            var c = KnobC;

            var shadow = new Ellipse { Width = R * 2, Height = R * 2, Fill = Brushes.Black, Opacity = dark ? 0.7 : 0.35, Effect = new BlurEffect { Radius = 30 }, IsHitTestVisible = false };
            Place(_stage, shadow, c.X - R + 4, c.Y - R + 14);

            // selection ring for "press"
            _knobRing = new Ellipse { Width = R * 2 + 18, Height = R * 2 + 18, Stroke = Res("B.Ice"), StrokeThickness = 6, Opacity = 0, IsHitTestVisible = false };
            Place(_stage, _knobRing, c.X - R - 9, c.Y - R - 9);
            _knobHover = new Ellipse { Width = R * 2 + 14, Height = R * 2 + 14, Stroke = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), StrokeThickness = 5, Opacity = 0, IsHitTestVisible = false };
            Place(_stage, _knobHover, c.X - R - 7, c.Y - R - 7);

            // The knob carries a round, metallic-blue hold with a smiley face: two eye dimples,
            // the bolt as nose and a smile groove (traced from the photo of the real hold).
            var blue = MainViewModel.HoldColors[InputId.KnobPress];
            _stage.Children.Add(Place(new Ellipse { Width = R * 2, Height = R * 2, Fill = new SolidColorBrush(Color.FromRgb(0x0E, 0x0F, 0x13)), IsHitTestVisible = false }, c.X - R, c.Y - R));
            double hr = R - 5;
            var holdGeo = new EllipseGeometry(new Point(c.X, c.Y + 1), hr, hr - 2);
            holdGeo.Freeze();
            _knobFace = new Ellipse
            {
                Width = hr * 2, Height = hr * 2 - 4, Cursor = Cursors.Hand,
                Fill = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Mix(blue, Colors.White, 0.30), 0),
                    new GradientStop(blue, 0.45),
                    new GradientStop(Mix(blue, Colors.Black, 0.40), 1),
                }, new Point(0.15, 0), new Point(0.85, 1)),
            };
            Place(_stage, _knobFace, c.X - hr, c.Y - hr + 3);
            _stage.Children.Add(new Path { Data = holdGeo, Stroke = new SolidColorBrush(Mix(blue, Colors.Black, 0.5)), StrokeThickness = 12, Opacity = 0.5, Clip = holdGeo, IsHitTestVisible = false, Effect = new BlurEffect { Radius = 7 } });
            _stage.Children.Add(new Path
            {
                Data = holdGeo, Clip = holdGeo, IsHitTestVisible = false,
                Fill = new RadialGradientBrush(Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Center = new Point(0.36, 0.24), GradientOrigin = new Point(0.34, 0.2), RadiusX = 0.5, RadiusY = 0.42 },
            });
            _stage.Children.Add(new Path { Data = holdGeo, Stroke = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), StrokeThickness = 2, RenderTransform = new TranslateTransform(1.5, 2), Clip = holdGeo, IsHitTestVisible = false });

            // Face features live on their own layer so they can turn with the physical knob.
            _knobRotate = new RotateTransform(_knobAngle, c.X, c.Y);
            var features = new Canvas { IsHitTestVisible = false, RenderTransform = _knobRotate };
            _stage.Children.Add(features);

            // eyes
            foreach (double side in new[] { -1.0, 1.0 })
                DrawRecess(features, new ArtEllipse(c.X + side * 0.40 * R, c.Y - 0.04 * R, 0.13 * R, 0.16 * R, side * -8), blue, deep: true);

            // smile: a carved curve with small smirk marks crossing both corners
            Point L = new(c.X - 0.44 * R, c.Y + 0.30 * R), Rt = new(c.X + 0.44 * R, c.Y + 0.30 * R);
            var smileFig = new PathFigure(L, new PathSegment[] { new QuadraticBezierSegment(new Point(c.X, c.Y + 0.64 * R), Rt, true) }, false);
            var smile = new PathGeometry(new[]
            {
                smileFig,
                new PathFigure(new Point(L.X - 0.05 * R, L.Y - 0.10 * R), new PathSegment[] { new QuadraticBezierSegment(new Point(L.X - 0.06 * R, L.Y), new Point(L.X + 0.01 * R, L.Y + 0.08 * R), true) }, false),
                new PathFigure(new Point(Rt.X + 0.05 * R, Rt.Y - 0.10 * R), new PathSegment[] { new QuadraticBezierSegment(new Point(Rt.X + 0.06 * R, Rt.Y), new Point(Rt.X - 0.01 * R, Rt.Y + 0.08 * R), true) }, false),
            });
            smile.Freeze();
            var groove = Mix(blue, Colors.Black, 0.58);
            features.Children.Add(new Path { Data = smile, Stroke = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = new TranslateTransform(0, 5), IsHitTestVisible = false, Effect = new BlurEffect { Radius = 1.2 } });
            features.Children.Add(new Path { Data = smile, Stroke = new SolidColorBrush(groove), StrokeThickness = 8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });

            // bolt as the nose
            DrawScrew(features, new Point(c.X, c.Y + 0.02 * R), 19, brass: false);

            _knobFace.MouseEnter += (_, _) => Fade(_knobHover, 1, 120);
            _knobFace.MouseLeave += (_, _) => Fade(_knobHover, 0, 160);
            _knobFace.MouseLeftButtonDown += (_, e) => { OnInputClicked(InputId.KnobPress); e.Handled = true; };

            _arcLeft = DirectionArc(c, R, left: true);
            _arcRight = DirectionArc(c, R, left: false);
            _stage.Children.Add(_arcLeft);
            _stage.Children.Add(_arcRight);
        }

        /// <summary>Ring segment with an arrow head above the knob: left = rotate counter-clockwise, right = clockwise.</summary>
        private Path DirectionArc(Point c, double R, bool left)
        {
            double r0 = R + 24, r1 = R + 52, rm = (r0 + r1) / 2;
            double start = left ? 252 : 288, end = left ? 196 : 344; // degrees, screen coords (0 = right, 90 = down)
            Point P(double r, double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
            var sweepOuter = left ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
            var sweepInner = left ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
            double tip = left ? end - 14 : end + 14;
            var fig = new PathFigure { StartPoint = P(r1, start), IsClosed = true };
            fig.Segments.Add(new ArcSegment(P(r1, end), new Size(r1, r1), 0, false, sweepOuter, true));
            fig.Segments.Add(new LineSegment(P(r1 + 12, end), true));
            fig.Segments.Add(new LineSegment(P(rm, tip), true));
            fig.Segments.Add(new LineSegment(P(r0 - 12, end), true));
            fig.Segments.Add(new LineSegment(P(r0, end), true));
            fig.Segments.Add(new ArcSegment(P(r0, start), new Size(r0, r0), 0, false, sweepInner, true));
            var geo = new PathGeometry(new[] { fig });
            geo.Freeze();
            var path = new Path
            {
                Data = geo, Cursor = Cursors.Hand, StrokeLineJoin = PenLineJoin.Round, StrokeThickness = 2,
                Fill = Res("B.SurfaceHover"), Stroke = Res("B.Border"),
            };
            var id = left ? InputId.KnobLeft : InputId.KnobRight;
            path.MouseEnter += (_, _) => { if (_vm?.SelectedInput != id) path.Fill = Res("B.SurfacePressed"); };
            path.MouseLeave += (_, _) => UpdateKnobVisuals();
            path.MouseLeftButtonDown += (_, e) => { OnInputClicked(id); e.Handled = true; };
            return path;
        }

        // callouts ----------------------------------------------------------------
        private void DrawCallouts(bool dark)
        {
            foreach (var hold in KeyboardArt.Holds)
            {
                var id = (InputId)hold.Key;
                bool top = hold.Key <= 3;
                var co = MakeCallout(id, 236, center: true);
                double y = top ? 6 : StageH - 58;
                co.Root.Measure(new Size(236, 60));
                Place(_stage, co.Root, hold.Center.X - 118, y);
            }
            double x = KeyboardArt.Plate.Right + 30;
            double[] ys = { KnobC.Y - 120, KnobC.Y - 26, KnobC.Y + 68 };
            var knobInputs = new[] { InputId.KnobLeft, InputId.KnobPress, InputId.KnobRight };
            for (int i = 0; i < 3; i++)
            {
                var co = MakeCallout(knobInputs[i], StageW - x - 6, center: false);
                Place(_stage, co.Root, x, ys[i]);
            }
        }

        private Callout MakeCallout(InputId id, double width, bool center)
        {
            var icon = new Path { Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = width - 70 };
            var changed = new Ellipse { Width = 10, Height = 10, Fill = Res("B.Ice"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var error = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Res("B.Danger"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left };
            if (id.IsKnob())
            {
                var dir = new Path
                {
                    Data = (Geometry)Application.Current.Resources[id switch { InputId.KnobLeft => "I.RotateLeft", InputId.KnobRight => "I.RotateRight", _ => "I.Press" }],
                    Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    Stroke = Res("B.TextMuted"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(dir);
            }
            else
            {
                var swatch = new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(MainViewModel.HoldColors[id]), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(swatch);
            }
            row.Children.Add(icon);
            row.Children.Add(text);
            row.Children.Add(changed);
            row.Children.Add(error);
            var root = new Border
            {
                Width = width, MinHeight = 52, CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 8, 16, 8),
                BorderThickness = new Thickness(2), Child = row, Cursor = Cursors.Hand, Background = Brushes.Transparent,
            };
            root.MouseLeftButtonDown += (_, e) => { OnInputClicked(id); e.Handled = true; };
            root.MouseEnter += (_, _) => { if (_vm?.SelectedInput != id) root.Background = Res("B.SurfaceHover"); };
            root.MouseLeave += (_, _) => UpdateSlot(_vm!.Slots.First(s => s.Id == id));
            var co = new Callout { Root = root, Text = text, Icon = icon, ChangedDot = changed, ErrorDot = error };
            _callouts[id] = co;
            return co;
        }

        // =============================================================== state updates
        private void UpdateSlot(InputSlot slot)
        {
            if (_callouts.TryGetValue(slot.Id, out var co))
            {
                co.Text.Text = slot.Label;
                co.Text.Foreground = slot.IsAssigned ? Res("B.Text") : Res("B.TextMuted");
                co.Text.FontStyle = slot.IsAssigned ? FontStyles.Normal : FontStyles.Italic;
                co.Icon.Data = (Geometry)Application.Current.Resources[slot.KindIcon];
                co.Icon.Stroke = slot.IsAssigned ? Res("B.TextSecondary") : Res("B.TextMuted");
                co.ChangedDot.Visibility = slot.IsChanged ? Visibility.Visible : Visibility.Collapsed;
                co.ChangedDot.ToolTip = Localization.Loc.T("Keyboard.ChangedTip");
                co.ErrorDot.Visibility = slot.HasError ? Visibility.Visible : Visibility.Collapsed;
                co.Root.BorderBrush = slot.IsSelected ? Res("B.Accent") : Brushes.Transparent;
                co.Root.Background = slot.IsSelected ? Res("B.AccentSoft") : Brushes.Transparent;
                AutomationProperties_SetName(co.Root, slot.Title + ": " + slot.Label);
            }
            if (_parts.TryGetValue(slot.Id, out var p))
            {
                Fade(p.SelectRing, slot.IsSelected ? 1 : 0, 160);
                Fade(p.SelectGlow, slot.IsSelected ? 0.55 : 0, 220);
            }
            if (slot.Id.IsKnob())
                UpdateKnobVisuals();
        }

        private static void AutomationProperties_SetName(DependencyObject o, string name) =>
            System.Windows.Automation.AutomationProperties.SetName(o, name);

        private void UpdateKnobVisuals()
        {
            if (_vm == null || _arcLeft == null || _arcRight == null || _knobRing == null) return;
            var sel = _vm.SelectedInput;
            _arcLeft.Fill = sel == InputId.KnobLeft ? Res("B.Accent") : Res("B.SurfaceHover");
            _arcLeft.Stroke = sel == InputId.KnobLeft ? Res("B.Ice") : Res("B.Border");
            _arcRight.Fill = sel == InputId.KnobRight ? Res("B.Accent") : Res("B.SurfaceHover");
            _arcRight.Stroke = sel == InputId.KnobRight ? Res("B.Ice") : Res("B.Border");
            Fade(_knobRing, sel == InputId.KnobPress ? 1 : 0, 160);
        }

        private void OnInputClicked(InputId id)
        {
            if (_vm == null) return;
            _vm.SelectedInput = id;
            PressFx(id, physical: false);
            if (_vm.Stage == StageMode.Lighting && !id.IsKnob())
            {
                _litKey = id;
                if (_vm.LightingMode == LightingMode.Reactive)
                    LightReactive(id);
            }
        }

        // =============================================================== effects
        private static void Fade(UIElement e, double to, int ms)
        {
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase() });
        }

        private void PressFx(InputId id, bool physical)
        {
            if (id.IsKnob())
            {
                if (id != InputId.KnobPress)
                    RotateKnob(clockwise: id == InputId.KnobRight);
                var target = id switch { InputId.KnobLeft => (UIElement?)_arcLeft, InputId.KnobRight => _arcRight, _ => _knobFace };
                if (target == null) return;
                var a = new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(physical ? 420 : 220));
                target.BeginAnimation(OpacityProperty, a);
                if (physical && _callouts.TryGetValue(id, out var kc)) FlashCallout(kc);
                return;
            }
            if (!_parts.TryGetValue(id, out var p)) return;
            var st = (ScaleTransform)p.Root.RenderTransform;
            var down = new DoubleAnimation(physical ? 0.93 : 0.96, 1, TimeSpan.FromMilliseconds(physical ? 360 : 240)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, down);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, down);
            if (physical)
            {
                Ripple(p, MainViewModel.HoldColors[id], 1.0);
                if (_callouts.TryGetValue(id, out var co)) FlashCallout(co);
                if (_vm?.Stage == StageMode.Lighting && _vm.LightingMode == LightingMode.Reactive) LightReactive(id);
            }
        }

        private void FlashCallout(Callout co)
        {
            var anim = new ColorAnimation(ResColor("C.Ice"), ResColor("C.AccentSoft"), TimeSpan.FromMilliseconds(600));
            var brush = new SolidColorBrush(ResColor("C.Ice"));
            co.Root.Background = brush;
            anim.Completed += (_, _) => { if (_vm != null) UpdateSlot(_vm.Slots.First(s => _callouts[s.Id] == co)); };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        }

        private void Ripple(HoldParts p, Color color, double strength)
        {
            var ring = new Path { Data = p.Outline, Stroke = new SolidColorBrush(color), StrokeThickness = 6, Opacity = 0.9 * strength, StrokeLineJoin = PenLineJoin.Round };
            var st = new ScaleTransform(1, 1, p.Center.X, p.Center.Y);
            ring.RenderTransform = st;
            p.FxLayer.Children.Add(ring);
            var dur = TimeSpan.FromMilliseconds(620);
            var grow = new DoubleAnimation(1, 1.22, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(0.9 * strength, 0, dur);
            fade.Completed += (_, _) => p.FxLayer.Children.Remove(ring);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(OpacityProperty, fade);
        }

        private void Pulse(InputId id, double strength)
        {
            if (_parts.TryGetValue(id, out var p))
                Ripple(p, ResColor("C.Ice"), strength);
            else if (id.IsKnob())
            {
                var target = id switch { InputId.KnobLeft => (UIElement?)_arcLeft, InputId.KnobRight => _arcRight, _ => _knobFace };
                target?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(260)));
            }
        }

        private void SuccessSweep()
        {
            int i = 0;
            foreach (var id in new[] { InputId.Key1, InputId.Key4, InputId.Key2, InputId.Key5, InputId.Key3, InputId.Key6 })
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70 * i++) };
                var captured = id;
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    if (_parts.TryGetValue(captured, out var p))
                        Ripple(p, MainViewModel.HoldColors[captured], 1.0);
                };
                t.Start();
            }
        }

        // =============================================================== lighting preview
        private static readonly Color[] LedPalette =
        {
            Color.FromRgb(0x36, 0xBF, 0xFF), Color.FromRgb(0x24, 0x4B, 0xFF), Color.FromRgb(0xB2, 0x42, 0xC8),
            Color.FromRgb(0xFF, 0x4F, 0x6E), Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0xFF, 0xB5, 0x47),
        };

        private void UpdateLighting()
        {
            if (_vm == null) return;
            _lightTimer?.Stop();
            bool on = _vm.Stage == StageMode.Lighting;
            foreach (var p in _parts.Values)
                Fade(p.Led, 0, 250);
            if (!on || _vm.LightingMode == LightingMode.Off)
                return;

            _lightTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_vm.LightingMode == LightingMode.Cycle ? 650 : 1800) };
            _lightTimer.Tick += (_, _) => LightTick();
            _lightTimer.Start();
            LightTick();
        }

        private void LightTick()
        {
            if (_vm == null) return;
            if (_vm.LightingMode == LightingMode.Cycle)
            {
                _cycleTick++;
                int k = 0;
                foreach (var kv in _parts)
                {
                    var c = LedPalette[(_cycleTick + k++ * 2) % LedPalette.Length];
                    SetLed(kv.Value, c, 0.85);
                }
            }
            else if (_vm.LightingMode == LightingMode.Reactive)
            {
                // Demo: if nothing was pressed yet, light a random hold now and then.
                var id = _litKey ?? (InputId)_rng.Next(1, 7);
                LightReactive(id);
            }
        }

        private void LightReactive(InputId id)
        {
            foreach (var kv in _parts)
            {
                if (kv.Key == id)
                    SetLed(kv.Value, LedPalette[_rng.Next(LedPalette.Length)], 0.95);
                else
                    Fade(kv.Value.Led, 0, 400);
            }
        }

        private static void SetLed(HoldParts p, Color c, double opacity)
        {
            p.Led.Fill = new RadialGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(255, c.R, c.G, c.B), 0),
                new GradientStop(Color.FromArgb(200, c.R, c.G, c.B), 0.55),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
            });
            Fade(p.Led, opacity, 450);
        }

        // =============================================================== helpers
        private static T Place<T>(T e, double x, double y) where T : UIElement
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            return e;
        }

        private static void Place(Canvas c, UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            c.Children.Add(e);
        }
    }
}
