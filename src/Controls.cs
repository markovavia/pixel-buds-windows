// Тема Material 3, шкала размеров и собственные элементы управления.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace PixelBuds
{
    /// Размеры Material 3, на которых стоит большое окно. Других чисел в его вёрстке быть не должно: это проверяет самотест.
    public static class Dim
    {
        public const double Wide = 400, Shade = 16;                                 // видимая ширина окна и поле под тень вокруг него
        public const double Seam = 2, Gap = 8, Pad = 16, Section = 24;              // шов между строками, промежуток, поле, отступ раздела
        public const double One = 56, Two = 72, Small = 40, Medium = 56;            // строка без пояснения и с ним, кнопки
        public const double Bar = Pad + Small + Pad;        // шапка: вокруг круглой кнопки те же поля, что по краям окна
        public const double Inner = 4, Soft = 8, Over = 12, Down = 16, Block = 20, Window = 28;     // скругления
        public const double Key = 72;       // левый край текста в строках и заголовка страницы
        public const double Off = 0.38;     // непрозрачность недоступного
    }

    /// Шкала шрифтов Material 3: размер, высота строки, насыщенность.
    public class Typo
    {
        public readonly double Size, Line;
        public readonly bool Strong;
        Typo(double size, double line, bool strong = false) { Size = size; Line = line; Strong = strong; }

        public static readonly Typo Display = new Typo(45, 52), Title = new Typo(22, 28), TitleMedium = new Typo(16, 24, true), TitleSmall = new Typo(14, 20, true),
            Body = new Typo(16, 24), BodyMedium = new Typo(14, 20), BodySmall = new Typo(12, 16), Label = TitleSmall, LabelMedium = new Typo(12, 16, true);
        public static readonly Typo[] All = { Display, Title, TitleMedium, TitleSmall, Body, BodyMedium, BodySmall, LabelMedium };

        /// WPF опускает текст в строке ниже середины. Сдвиг возвращает середину заглавных букв на середину строки, как в Android.
        /// Буквы при этом стоят на целой точке экрана: на дробной WPF рисует их то чётко, то мутно, особенно после прокрутки.
        public Transform Lift(FontFamily f)
        {
            Transform t;
            double dpi = Win.Scale;
            var key = Tuple.Create(this, dpi);
            if (lifts.TryGetValue(key, out t)) return t;
            double caps = new Typeface(f, FontStyles.Normal, Strong ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal).CapsHeight;
            t = new TranslateTransform(0, Math.Round((Line + Size * caps) / 2 * dpi) / dpi - Line * f.Baseline / f.LineSpacing);
            t.Freeze();
            return lifts[key] = t;
        }
        static readonly Dictionary<Tuple<Typo, double>, Transform> lifts = new Dictionary<Tuple<Typo, double>, Transform>();
    }

    public class Skin
    {
        public string Id, Ru, En;
        public double Hue, Chroma;
        public Color Shell;
        public string Name { get { return L.T(Ru, En); } }
        public static readonly Skin[] All = {
            new Skin { Id = "porcelain", Ru = "Фарфор", En = "Porcelain", Hue = 85, Chroma = 0.045, Shell = Color.FromRgb(0xF3, 0xF0, 0xE8) },
            new Skin { Id = "hazel", Ru = "Орех", En = "Hazel", Hue = 150, Chroma = 0.045, Shell = Color.FromRgb(0x6C, 0x74, 0x6B) },
            new Skin { Id = "wintergreen", Ru = "Мята", En = "Wintergreen", Hue = 165, Chroma = 0.085, Shell = Color.FromRgb(0xBC, 0xE0, 0xCD) },
            new Skin { Id = "peony", Ru = "Пион", En = "Peony", Hue = 5, Chroma = 0.13, Shell = Color.FromRgb(0xF4, 0x6A, 0x87) },
            new Skin { Id = "moonstone", Ru = "Лунный", En = "Moonstone", Hue = 262, Chroma = 0.075, Shell = Color.FromRgb(0x75, 0x82, 0xA0) }
        };
        public static Skin Find(string id) { foreach (var s in All) if (s.Id == id) return s; return All[0]; }
    }

    public static class Theme
    {
        public static bool Dark;
        public static Skin Skin = Skin.All[0];
        public static Brush Primary, OnPrimary, PrimaryCont, OnPrimaryCont, SecondaryCont, Surface, Container, ContainerHigh, OnSurface, OnVariant, Outline, Error, Inverse, OnInverse;
        public static readonly FontFamily Font = new FontFamily("Google Sans Flex, Google Sans, Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Display = new FontFamily("Google Sans Flex, Google Sans, Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static bool NoAnim;

        static double Gamma(double v) { v = Math.Max(0, Math.Min(1, v)); return v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055; }

        // OKLCH -> sRGB: одинаковая светлота для любого оттенка.
        static SolidColorBrush C(double l, double c)
        {
            double h = Skin.Hue * Math.PI / 180, a = c * Math.Cos(h), b = c * Math.Sin(h);
            double L = Math.Pow(l + 0.3963377774 * a + 0.2158037573 * b, 3), M = Math.Pow(l - 0.1055613458 * a - 0.0638541728 * b, 3), S = Math.Pow(l - 0.0894841775 * a - 1.2914855480 * b, 3);
            var br = new SolidColorBrush(Color.FromRgb(
                (byte)Math.Round(255 * Gamma(4.0767416621 * L - 3.3077115913 * M + 0.2309699292 * S)),
                (byte)Math.Round(255 * Gamma(-1.2684380046 * L + 2.6097574011 * M - 0.3413193965 * S)),
                (byte)Math.Round(255 * Gamma(-0.0041960863 * L - 0.7034186147 * M + 1.7076147010 * S))));
            br.Freeze();
            return br;
        }

        public static bool SystemDark()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return v is int && (int)v == 0;
        }

        public static void Apply(Skin skin, bool dark)
        {
            Skin = skin; Dark = dark;
            double c = skin.Chroma, n = Math.Min(0.012, c * 0.16);
            if (dark)
            {
                Primary = C(0.85, c); OnPrimary = C(0.28, c * 0.7); PrimaryCont = C(0.42, c * 0.85); OnPrimaryCont = C(0.93, c * 0.4);
                SecondaryCont = C(0.36, c * 0.4); Surface = C(0.19, n); Container = C(0.245, n); ContainerHigh = C(0.30, n * 1.2);
                OnSurface = C(0.93, n * 0.6); OnVariant = C(0.80, n); Outline = C(0.62, n); Inverse = C(0.93, n); OnInverse = C(0.25, n);
                Error = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0xAB));
            }
            else
            {
                Primary = C(0.46, c); OnPrimary = C(0.995, 0); PrimaryCont = C(0.89, c * 0.75); OnPrimaryCont = C(0.29, c * 0.8);
                SecondaryCont = C(0.91, c * 0.35); Surface = C(0.955, n * 0.9); Container = C(0.988, n * 0.4); ContainerHigh = C(0.92, n * 1.2);
                OnSurface = C(0.23, n); OnVariant = C(0.43, n * 1.2); Outline = C(0.58, n * 1.2); Inverse = C(0.30, n); OnInverse = C(0.95, n);
                Error = new SolidColorBrush(Color.FromRgb(0xBA, 0x1A, 0x1A));
            }
            Error.Freeze();
        }

        /// Движение отключено: в тестах или в параметрах Windows.
        public static bool Still { get { return NoAnim || !SystemParameters.ClientAreaAnimation; } }

        /// Появление на экране по Material 3: быстро в начале, мягко в конце.
        public static readonly IEasingFunction Enter = new Bezier(0.05, 0.7, 0.1, 1);

        /// Плавно меняет свойство. force — анимировать и ещё не показанный элемент (переходы между страницами).
        public static void Anim(FrameworkElement e, DependencyProperty p, double to, int ms, bool spring = false, bool force = false)
        {
            if ((double)e.GetAnimationBaseValue(p) == to) return;
            double from = (double)e.GetValue(p);
            e.SetValue(p, to);
            if (Still || !(force || e.IsLoaded)) { e.BeginAnimation(p, null); return; }
            e.BeginAnimation(p, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = spring ? (IEasingFunction)new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    /// Кривая движения, заданная как cubic-bezier.
    class Bezier : EasingFunctionBase
    {
        readonly double x1, y1, x2, y2;
        public Bezier(double x1, double y1, double x2, double y2) { this.x1 = x1; this.y1 = y1; this.x2 = x2; this.y2 = y2; EasingMode = EasingMode.EaseIn; }
        protected override Freezable CreateInstanceCore() { return new Bezier(x1, y1, x2, y2); }
        static double At(double a, double b, double t) { return 3 * (1 - t) * (1 - t) * t * a + 3 * (1 - t) * t * t * b + t * t * t; }
        protected override double EaseInCore(double x)
        {
            if (x <= 0 || x >= 1) return x <= 0 ? 0 : 1;        // ровно, чтобы страница вставала точка в точку
            double lo = 0, hi = 1;
            for (int i = 0; i < 24; i++) { double t = (lo + hi) / 2; if (At(x1, x2, t) < x) lo = t; else hi = t; }
            return At(y1, y2, lo);
        }
    }

    static class Win
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        /// keepFocus — щелчок по окну не отбирает ввод у программы, в которой работает пользователь.
        public static void HideFromAltTab(Window w, bool keepFocus = false)
        {
            w.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | (keepFocus ? 0x08000080 : 0x80));       // WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE
            };
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int i);
        static double scale;
        /// Масштаб экрана: 1 — это 100%.
        public static double Scale
        {
            get
            {
                if (scale == 0) { var dc = GetDC(IntPtr.Zero); scale = GetDeviceCaps(dc, 88) / 96.0; ReleaseDC(IntPtr.Zero, dc); }     // LOGPIXELSX
                return scale;
            }
            internal set { scale = value; }     // только для проверок: как окно выглядит при другом масштабе
        }

        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
        /// Сколько секунд не трогали мышь и клавиатуру.
        public static double IdleSeconds()
        {
            var i = new LastInput { Size = 8 };
            return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 1000.0 : 0;
        }

        /// Идёт игра на весь экран или презентация: поверх них ничего не показываем.
        public static bool Busy() { int s; return SHQueryUserNotificationState(out s) == 0 && (s == 3 || s == 4); }
    }

    public static class Ui
    {
        public static TextBlock Text(string s, double size, Brush b, bool bold = false)
        {
            return new TextBlock { Text = s, FontSize = size, Foreground = b, FontFamily = size >= 20 ? Theme.Display : Theme.Font,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        }
        public static TextBlock Text(string s, Typo t, Brush b)
        {
            var x = Text(s, t.Size, b, t.Strong);
            x.LineHeight = t.Line; x.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            x.RenderTransform = t.Lift(x.FontFamily);
            return x;
        }
        /// Предлог или союз в одну-две буквы не остаётся в конце строки, тире — в начале.
        public static string Glue(string s)
        {
            s = Regex.Replace(s, @"(?<=(?:^|[\s(«])\w{1,2}) ", "\u00A0");
            return s.Replace(" —", "\u00A0—");
        }
        public static TextBlock Centered(string s, Typo t, Brush b)
        {
            var x = Text(s, t, b);
            x.HorizontalAlignment = HorizontalAlignment.Center; x.TextAlignment = TextAlignment.Center;
            return x;
        }
        public static TextBlock Icon(string glyph, double size, Brush b)
        {
            return new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = size, Foreground = b, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        public static void Clickable(Morph e, string name, Action click)
        {
            e.Cursor = Cursors.Hand;
            e.Focusable = true;
            e.FocusVisualStyle = null;      // кольцо фокуса рисует сама плашка
            e.Click = click;
            AutomationProperties.SetName(e, name);
        }

        /// Кнопка с подписью: 40 точек, важная на странице — 56.
        public static Morph Button(string text, bool filled, Action click, bool big = false)
        {
            double h = big ? Dim.Medium : Dim.Small;
            var b = new Morph { Height = h, Rest = h / 2, PressRadius = big ? Dim.Over : Dim.Soft, Padding = new Thickness(big ? Dim.Section : Dim.Pad, 0, big ? Dim.Section : Dim.Pad, 0) };
            var t = Centered(text, big ? Typo.TitleMedium : Typo.Label, null);
            t.TextWrapping = TextWrapping.NoWrap;
            b.Child = t;
            Clickable(b, text, click);
            Paint(b, filled);
            return b;
        }
        /// Залитая кнопка — главное действие, тональная — второстепенное.
        public static void Paint(Morph b, bool filled)
        {
            b.Background = filled ? Theme.Primary : Theme.SecondaryCont;
            b.Ink = ((TextBlock)b.Child).Foreground = filled ? Theme.OnPrimary : Theme.OnSurface;
        }
        public static void Caption(Morph b, string text) { ((TextBlock)b.Child).Text = text; AutomationProperties.SetName(b, text); }

        /// Недоступный элемент бледнеет и не отвечает на мышь.
        public static void Enable(FrameworkElement e, bool on) { e.IsEnabled = on; e.Opacity = on ? 1 : Dim.Off; }

        /// Подсказка для кнопок, на которых нет подписи.
        public static void Tip(FrameworkElement e, string text)
        {
            var f = new FrameworkElementFactory(typeof(Border));
            f.SetValue(Border.BackgroundProperty, Theme.Inverse);
            f.SetValue(Border.CornerRadiusProperty, new CornerRadius(Dim.Inner));
            f.SetValue(Border.PaddingProperty, new Thickness(Dim.Gap, 4, Dim.Gap, 4));
            f.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var t = Text(text, Typo.BodySmall, Theme.OnInverse);
            t.MaxWidth = 240;
            e.ToolTip = new ToolTip { Content = t, HasDropShadow = false, Template = new ControlTemplate(typeof(ToolTip)) { VisualTree = f } };
        }

        /// Прямоугольник с разными углами: левый верхний и дальше по часовой стрелке.
        public static Geometry Round(Rect r, double tl, double tr, double br, double bl)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(r.Left + tl, r.Top), true, true);
                x.LineTo(new Point(r.Right - tr, r.Top), true, false);
                x.ArcTo(new Point(r.Right, r.Top + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
                x.LineTo(new Point(r.Right, r.Bottom - br), true, false);
                x.ArcTo(new Point(r.Right - br, r.Bottom), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
                x.LineTo(new Point(r.Left + bl, r.Bottom), true, false);
                x.ArcTo(new Point(r.Left, r.Bottom - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, true, false);
                x.LineTo(new Point(r.Left, r.Top + tl), true, false);
                x.ArcTo(new Point(r.Left + tl, r.Top), new Size(tl, tl), 0, false, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }
    }

    [Flags] public enum Side { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

    /// Плашка, строка или кнопка. Наведение и нажатие накладывают слой состояния и меняют скругление.
    public class Morph : Border
    {
        public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(Morph), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty LayerProperty = DependencyProperty.Register("Layer", typeof(double), typeof(Morph), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Ink = Theme.OnSurface;     // цвет содержимого, он же цвет слоя состояния
        public double Edge;                     // скругление внешних углов группы
        public double? HoverRadius, PressRadius;
        public bool Inset;                      // кольцо фокуса внутри: у строк, которые стоят вплотную
        public Action Click;                    // вызывают мышь, клавиатура, экранный диктор и тесты
        public Func<bool> Checked;              // задано у переключателей
        public event Action<bool> Pressing = delegate { };
        double rest;
        Side outer;
        bool pressed;
        Halo halo;

        /// Скругление в покое.
        public double Rest { get { return rest; } set { rest = value; Settle(); } }
        /// Стороны, которыми плашка выходит на край своей группы. Угол между двумя такими сторонами скруглён на Edge.
        public Side Outer { get { return outer; } set { if (outer == value) return; outer = value; InvalidateVisual(); } }

        void Settle()
        {
            bool over = Click != null && IsMouseOver;
            Theme.Anim(this, RadiusProperty, pressed && PressRadius != null ? PressRadius.Value : over && HoverRadius != null ? HoverRadius.Value : rest, 200);
            Theme.Anim(this, LayerProperty, pressed ? 0.10 : over ? 0.08 : 0, 120);
        }

        void Press(bool down) { if (pressed == down) return; pressed = down; Settle(); Pressing(down); }

        internal Geometry Shape(double grow)
        {
            var r = new Rect(RenderSize);
            r.Inflate(grow, grow);
            double most = Math.Min(r.Width, r.Height) / 2, near = Math.Max(0, Math.Min((double)GetValue(RadiusProperty) + grow, most)), far = Math.Max(0, Math.Min(Edge + grow, most));
            Func<Side, double> at = s => (outer & s) == s ? far : near;
            return Ui.Round(r, at(Side.Left | Side.Top), at(Side.Top | Side.Right), at(Side.Right | Side.Bottom), at(Side.Bottom | Side.Left));
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (RenderSize.Width < 1 || RenderSize.Height < 1) return;
            var g = Shape(0);
            if (Background != null) dc.DrawGeometry(Background, null, g);
            double k = (double)GetValue(LayerProperty);
            if (k > 0) { dc.PushOpacity(k); dc.DrawGeometry(Ink, null, g); dc.Pop(); }
            if (halo != null) halo.InvalidateVisual();
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return Click == null ? base.OnCreateAutomationPeer() : new MorphPeer(this); }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Settle(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Settle(); }

        // Щелчок засчитывается, только если кнопку мыши нажали и отпустили на этой же плашке.
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (Click == null || e.Handled) return;
            e.Handled = true;
            if (CaptureMouse()) Press(true);
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsMouseCaptured) Press(new Rect(RenderSize).Contains(e.GetPosition(this))); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!IsMouseCaptured) return;
            e.Handled = true;
            bool hit = pressed;
            ReleaseMouseCapture();
            if (hit) Click();
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); Press(false); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Click == null || e.OriginalSource != this || e.Key != Key.Enter && e.Key != Key.Space) return;
            e.Handled = true;
            if (!e.IsRepeat) Click();
        }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            Ring(e.NewFocus == this && InputManager.Current.MostRecentInputDevice is KeyboardDevice);
        }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); Ring(false); }
        public void Ring(bool on)
        {
            if (on == (halo != null)) return;
            var layer = on ? AdornerLayer.GetAdornerLayer(this) : halo.Parent as AdornerLayer;
            if (on && layer != null) layer.Add(halo = new Halo(this));
            if (on) return;
            if (layer != null) layer.Remove(halo);
            halo = null;
        }
    }

    /// Кольцо фокуса: толщина 3, снаружи отступ 2. Лежит слоем выше соседних кнопок.
    /// Поднимать саму кнопку через ZIndex нельзя: Tab обходит элементы в порядке ZIndex и начинает перескакивать.
    class Halo : Adorner
    {
        public Halo(Morph owner) : base(owner) { IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc) { var m = (Morph)AdornedElement; dc.DrawGeometry(null, new Pen(Theme.Primary, 3), m.Shape(m.Inset ? -1.5 : 3.5)); }
    }

    class MorphPeer : FrameworkElementAutomationPeer, IInvokeProvider, IToggleProvider
    {
        readonly Morph m;
        public MorphPeer(Morph owner) : base(owner) { m = owner; }
        protected override AutomationControlType GetAutomationControlTypeCore() { return m.Checked == null ? AutomationControlType.Button : AutomationControlType.CheckBox; }
        public override object GetPattern(PatternInterface p)
        {
            return p == (m.Checked == null ? PatternInterface.Invoke : PatternInterface.Toggle) ? this : base.GetPattern(p);
        }
        public void Invoke() { if (m.IsEnabled) m.Dispatcher.BeginInvoke(m.Click); }
        public void Toggle() { Invoke(); }
        public ToggleState ToggleState { get { return m.Checked() ? ToggleState.On : ToggleState.Off; } }
    }

    /// Строка списка: значок, название, пояснение и что-то справа. Высота 56, с пояснением 72, если оно в две строки — 88.
    public class Row : Morph
    {
        public readonly TextBlock Title, Sub;
        public readonly Grid Box = new Grid();

        public Row(FrameworkElement icon, string title, string sub, FrameworkElement right, Action click = null)
        {
            Background = Theme.Container;
            Padding = new Thickness(Dim.Pad, 12, Dim.Pad, 12);
            MinHeight = sub == null ? Dim.One : Dim.Two;
            Rest = Edge = Dim.Block; HoverRadius = Dim.Over; PressRadius = Dim.Down; Inset = true;
            Box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon == null ? 0 : Dim.Key - 2 * Dim.Pad) });
            Box.ColumnDefinitions.Add(new ColumnDefinition());
            Box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (icon != null) { icon.HorizontalAlignment = HorizontalAlignment.Left; Box.Children.Add(icon); }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Title = Ui.Text(title, Typo.Body, Theme.OnSurface));
            if (sub != null) text.Children.Add(Sub = Ui.Text(sub, Typo.BodyMedium, Theme.OnVariant));
            Grid.SetColumn(text, 1);
            Box.Children.Add(text);
            if (right != null) { right.Margin = new Thickness(Dim.Pad, 0, right.Margin.Right, 0); Grid.SetColumn(right, 2); Box.Children.Add(right); }
            Child = Box;
            if (click == null) return;
            Ui.Clickable(this, title, click);
            if (sub != null) AutomationProperties.SetHelpText(this, sub);
        }

        /// Добавляет под текстом ползунок или кнопки. left — отступ от левого края содержимого.
        public Row Under(FrameworkElement e, double left, double top)
        {
            var s = new StackPanel();
            Child = s;
            Box.MinHeight = Dim.Two - Padding.Top - Padding.Bottom;     // текст на той же высоте, что в соседних строках
            s.Children.Add(Box);
            e.Margin = new Thickness(left, top, 0, 0);
            s.Children.Add(e);
            return this;
        }
    }

    /// Переключатель 52×32: бегунок 16, включённый 24, под нажатием 28.
    public class M3Switch : FrameworkElement
    {
        static readonly DependencyProperty PosProperty = DependencyProperty.Register("Pos", typeof(double), typeof(M3Switch), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty HoldProperty = DependencyProperty.Register("Hold", typeof(double), typeof(M3Switch), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        bool on;
        public M3Switch() { Width = 52; Height = 32; VerticalAlignment = VerticalAlignment.Center; IsHitTestVisible = false; }
        public bool On { get { return on; } set { if (on == value) return; on = value; Theme.Anim(this, PosProperty, on ? 1 : 0, 220, true); } }
        public void Press(bool down) { Theme.Anim(this, HoldProperty, down ? 1 : 0, 120); }
        protected override void OnRender(DrawingContext dc)
        {
            double p = (double)GetValue(PosProperty), q = Math.Max(0, Math.Min(1, p)), r = 8 + 4 * q;
            r += (14 - r) * (double)GetValue(HoldProperty);
            dc.DrawRoundedRectangle(Theme.ContainerHigh, new Pen(Theme.Outline, 2), new Rect(1, 1, 50, 30), 15, 15);
            dc.PushOpacity(q);
            dc.DrawRoundedRectangle(Theme.Primary, null, new Rect(0, 0, 52, 32), 16, 16);
            dc.Pop();
            double x = 16 + 20 * p;
            dc.DrawEllipse(q > 0.5 ? Theme.OnPrimary : Theme.Outline, null, new Point(x, 16), r, r);
            if (q > 0.5) Symbol.Draw(dc, Symbol.Find("check"), Theme.Primary, new Rect(x - 8, 8, 16, 16));
        }
    }

    /// Флажок 18×18 — для списков, где можно отметить несколько вариантов.
    public class M3Check : FrameworkElement
    {
        bool on;
        public M3Check() { Width = Height = 18; VerticalAlignment = VerticalAlignment.Center; IsHitTestVisible = false; }
        public bool On { get { return on; } set { if (on == value) return; on = value; InvalidateVisual(); } }
        protected override void OnRender(DrawingContext dc)
        {
            if (!on) { dc.DrawRoundedRectangle(null, new Pen(Theme.OnVariant, 2), new Rect(1, 1, 16, 16), 1, 1); return; }
            dc.DrawRoundedRectangle(Theme.Primary, null, new Rect(0, 0, 18, 18), 2, 2);
            Symbol.Draw(dc, Symbol.Find("check"), Theme.OnPrimary, new Rect(0, 0, 18, 18));
        }
    }

    /// Ползунок: дорожка 16, ручка 4×44, просвет вокруг неё 6. Из центра — для баланса и эквалайзера.
    public class M3Slider : FrameworkElement
    {
        public const double Grip = 44;
        public double Min, Max, Step = 1;
        public bool Vertical, Centered;
        public event Action<double> Changed = delegate { };
        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(M3Slider), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        double val; bool drag, ring;
        public M3Slider() { Focusable = true; FocusVisualStyle = null; Cursor = Cursors.Hand; }
        /// Значение извне: ручка доезжает до него сама. Пока её ведёт мышь, чужие значения не принимаем.
        public double Value { get { return val; } set { if (drag || val == value) return; val = value; Theme.Anim(this, ShownProperty, value, 250); } }

        double Frac { get { double v = (double)GetValue(ShownProperty); return Max > Min ? (Math.Max(Min, Math.Min(Max, v)) - Min) / (Max - Min) : 0; } }

        protected override void OnRender(DrawingContext dc)
        {
            const double track = 16, end = 8, cut = 2, clear = 8;
            double w = ActualWidth, h = ActualHeight, len = Vertical ? h : w, th = Vertical ? w : h, pos = 2 + Frac * (len - 4), zero = Centered ? len / 2 : 0;
            Func<double, double, double, Rect> box = (a, b, t) => Vertical ? new Rect((th - t) / 2, len - b, t, b - a) : new Rect(a, (th - t) / 2, b - a, t);
            // Отрезок дорожки от a до b: ra и rb — скругления его начала и конца.
            Action<double, double, Brush, double, double> bar = (a, b, br, ra, rb) =>
            {
                if (b - a < 2) return;
                ra = Math.Min(ra, (b - a) / 2); rb = Math.Min(rb, (b - a) / 2);
                dc.DrawGeometry(br, null, Vertical ? Ui.Round(box(a, b, track), rb, rb, ra, ra) : Ui.Round(box(a, b, track), ra, rb, rb, ra));
            };
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            double lo = pos - clear, hi = pos + clear;
            if (!Centered) bar(0, lo, Theme.Primary, end, cut);
            else
            {
                bar(0, Math.Min(lo, zero - 1), Theme.SecondaryCont, end, cut);
                if (pos > zero) bar(zero + 1, lo, Theme.Primary, cut, cut); else bar(hi, zero - 1, Theme.Primary, cut, cut);
            }
            bar(Centered ? Math.Max(hi, zero + 1) : hi, len, Theme.SecondaryCont, cut, end);
            // Точки отмечают края дорожки, пока до них не дошла ручка.
            if (Centered && lo > 2 * end) dc.DrawEllipse(Theme.Primary, null, Vertical ? new Point(th / 2, len - end) : new Point(end, th / 2), 2, 2);
            if (hi < len - 2 * end) dc.DrawEllipse(Theme.Primary, null, Vertical ? new Point(th / 2, end) : new Point(len - end, th / 2), 2, 2);
            double thick = drag ? 1 : 2;
            dc.DrawRoundedRectangle(Theme.Primary, null, box(pos - thick, pos + thick, Math.Min(th, Grip)), thick, thick);
            if (ring) { var r = box(pos - 2, pos + 2, Math.Min(th, Grip)); r.Inflate(3.5, 3.5); dc.DrawRoundedRectangle(null, new Pen(Theme.Primary, 3), r, 5.5, 5.5); }
        }

        void FromMouse(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            double f = Vertical ? 1 - (p.Y - 2) / (ActualHeight - 4) : (p.X - 2) / (ActualWidth - 4);
            Put(Min + Math.Max(0, Math.Min(1, f)) * (Max - Min));
        }
        public void Put(double v)
        {
            v = Math.Max(Min, Math.Min(Max, Math.Round(v / Step) * Step));
            if (Centered && Math.Abs(v) < (Max - Min) * 0.02) v = 0;
            if (v == val) return;
            val = v;
            BeginAnimation(ShownProperty, null); SetValue(ShownProperty, v);
            Changed(v);
        }
        void Hold(bool on) { if (drag == on) return; drag = on; InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Hold(true); CaptureMouse(); FromMouse(e); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) FromMouse(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); Hold(false); e.Handled = true; }
        protected override void OnLostMouseCapture(MouseEventArgs e) { Hold(false); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int d = e.Key == Key.Left || e.Key == Key.Down ? -1 : e.Key == Key.Right || e.Key == Key.Up ? 1 : 0;
            if (d == 0) return;
            Put(val + d * Math.Max(Step, (Max - Min) / 24)); e.Handled = true;
        }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); ring = InputManager.Current.MostRecentInputDevice is KeyboardDevice; InvalidateVisual(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); ring = false; InvalidateVisual(); }
        protected override AutomationPeer OnCreateAutomationPeer() { return new SliderPeer(this); }
    }

    class SliderPeer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        readonly M3Slider s;
        public SliderPeer(M3Slider owner) : base(owner) { s = owner; }
        protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }
        public override object GetPattern(PatternInterface p) { return p == PatternInterface.RangeValue ? this : base.GetPattern(p); }
        public void SetValue(double v) { if (s.IsEnabled) s.Dispatcher.BeginInvoke(new Action(() => s.Put(v))); }
        public double Value { get { return s.Value; } }
        public double Minimum { get { return s.Min; } }
        public double Maximum { get { return s.Max; } }
        public double SmallChange { get { return s.Step; } }
        public double LargeChange { get { return (s.Max - s.Min) / 24; } }
        public bool IsReadOnly { get { return !s.IsEnabled; } }
    }

    /// Рисованные наушники и кейс.
    public class BudsArt : Motion
    {
        public bool LeftDim, RightDim, CaseDim, Places;     // Places — показывать места наушников, пока те в кейсе

        /// Одно устройство в круге с центром c: -1 — левый наушник, 0 — кейс, 1 — правый.
        internal static void Device(DrawingContext dc, int side, Point c, double s, bool dim)
        {
            // У наушника насадка выступает вбок, поэтому центр рисунка не совпадает с центром корпуса.
            if (side == 0) Draw(dc, c.X, c.Y, s, dim, () => { Case(dc); Lit(dc, 5, 0, Colors.White); });
            else Draw(dc, c.X + side * 4 * s, c.Y + 2 * s, s, dim, () => Bud(dc, side > 0));
        }

        static Color Mix(Color a, Color b, double t) { return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t)); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, s = Math.Min(h / 100, w / 330), side = w / 3 / s, sag = 7 * Lid;
            // Наушник поднимается из гнезда и уходит в сторону. y — от середины рисунка.
            Action<bool, double> bud = (right, up) =>
            {
                double t = right ? Right : Left, x = Curve(17, 46, side, t), y = Curve(sag - 13, -55, 0, t);
                Draw(dc, right ? x : -x, y - up, 0.46 + 0.54 * t, right ? RightDim : LeftDim, () => Bud(dc, right));
            };
            dc.PushTransform(new MatrixTransform(s, 0, 0, s, w / 2, h / 2));
            // Пока наушник в кейсе, на его месте остаётся тень: заряд под ней — его.
            foreach (bool right in new[] { false, true })
            {
                double t = right ? Right : Left;
                if (!Places || t >= 1) continue;
                bool r = right;
                dc.PushOpacity(0.16 * (1 - Math.Max(0, t)));
                Draw(dc, right ? side : -side, 0, 1, false, () => Bud(dc, r));
                dc.Pop();
            }
            dc.PushTransform(new TranslateTransform(0, Bob));
            dc.PushOpacity(CaseDim ? 0.35 : 1);
            OpenCase(dc, Lid, Light, Lamp, () => { if (Left < 0.5) bud(false, sag); if (Right < 0.5) bud(true, sag); });
            dc.Pop(); dc.Pop();
            if (Left >= 0.5) bud(false, 0);
            if (Right >= 0.5) bud(true, 0);
            dc.Pop();
        }

        /// Кейс в кольце заряда. Наушник, который достали, поднимается и тает: дальше его видно в своём кольце.
        internal static void Case(DrawingContext dc, Point c, double s, bool dim, double lid, double left, double right, double light, Color lamp, double bob)
        {
            Draw(dc, c.X, c.Y - 2 * s * lid + bob * s, s, dim, () => OpenCase(dc, lid, light, lamp, () =>
            {
                foreach (bool r in new[] { false, true })
                {
                    double t = r ? right : left;
                    bool mirror = r;
                    if (t > 0.6) continue;
                    dc.PushOpacity(1 - Math.Max(0, t) / 0.6);
                    Draw(dc, r ? 17 : -17, -13 - 50 * t, 0.46, false, () => Bud(dc, mirror));
                    dc.Pop();
                }
            }));
        }

        static void Draw(DrawingContext dc, double x, double y, double s, bool dim, Action a)
        {
            dc.PushTransform(new MatrixTransform(s, 0, 0, s, x, y));
            dc.PushOpacity(dim ? 0.35 : 1);
            a();
            dc.Pop(); dc.Pop();
        }

        static Brush Ball(Color c)
        {
            var g = new RadialGradientBrush { GradientOrigin = new Point(0.34, 0.26), Center = new Point(0.45, 0.42), RadiusX = 0.68, RadiusY = 0.68 };
            g.GradientStops.Add(new GradientStop(Mix(c, Colors.White, 0.6), 0));
            g.GradientStops.Add(new GradientStop(c, 0.55));
            g.GradientStops.Add(new GradientStop(Mix(c, Colors.Black, 0.26), 1));
            return g;
        }

        static void Bud(DrawingContext dc, bool mirror)
        {
            if (mirror) dc.PushTransform(new ScaleTransform(-1, 1));
            var shell = Theme.Skin.Shell;
            var rubber = Mix(shell, Color.FromRgb(0x3A, 0x3D, 0x40), 0.42);
            // Амбушюр
            dc.PushTransform(new RotateTransform(28, 24, 20));
            dc.DrawRoundedRectangle(new SolidColorBrush(Mix(shell, Colors.Black, 0.22)), null, new Rect(6, 9, 24, 22), 8, 8);
            dc.DrawRoundedRectangle(Ball(rubber), null, new Rect(20, 1, 19, 38), 9.5, 16);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(150, 20, 20, 22)), null, new Point(37, 20), 2.6, 8);
            dc.Pop();
            // Дужка-фиксатор
            var arc = Geometry.Parse("M -10,-30 C -4,-46 16,-44 18,-27");
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(rubber), 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
            // Корпус и сенсорная площадка
            dc.DrawEllipse(Ball(Mix(shell, Colors.Black, 0.08)), null, new Point(-1, 0), 33, 33);
            dc.DrawEllipse(Ball(shell), null, new Point(-5, -1), 26, 26);
            // Микрофон
            dc.PushTransform(new RotateTransform(-38, -5, -1));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(200, 30, 31, 34)), null, new Rect(-10.5, -30.5, 11, 3.6), 1.8, 1.8);
            dc.Pop();
            if (mirror) dc.Pop();
        }

        static double Curve(double a, double b, double c, double t) { return (1 - t) * (1 - t) * a + 2 * (1 - t) * t * b + t * t * c; }

        static readonly Color shellColor = Color.FromRgb(0xF1, 0xEF, 0xEA);
        static Geometry Frozen(Geometry g) { g.Freeze(); return g; }
        static readonly Geometry body = Frozen(new RectangleGeometry(new Rect(-49, -39, 98, 78), 42, 38));
        // Верх кейса над швом: основание на нулевой линии, высота 29.
        static readonly Geometry lidShape = Frozen(Geometry.Combine(body, new RectangleGeometry(new Rect(-60, -60, 120, 50)), GeometryCombineMode.Intersect, new TranslateTransform(0, 10)));

        /// Кейс с крышкой, откинутой на долю k. Крышка вращается вокруг задней кромки, взгляд чуть сверху.
        static void OpenCase(DrawingContext dc, double k, double light, Color lamp, Action buds)
        {
            if (k <= 0) { Case(dc); Lit(dc, 5, light, lamp); return; }
            const double seam = -10, depth = 20, dome = 29, tilt = 0.18;
            double angle = k * (Math.PI / 2 + tilt) - tilt, half = depth * Math.Sin(angle);
            double cy = seam - depth * Math.Sin(tilt) - half, lip = 3.5 + 3.5 * k;
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(36, 0, 0, 0)), 1);
            var inner = new RadialGradientBrush(Color.FromRgb(0x5B, 0x58, 0x53), Color.FromRgb(0x2C, 0x2B, 0x29)) { Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.2), RadiusX = 0.7, RadiusY = 0.9 };

            dc.PushTransform(new TranslateTransform(0, 7 * k));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)), null, new Point(0, 40), 34, 4);
            // Крышка снаружи, затем её внутренняя сторона
            double top = Math.Sqrt(Math.Pow(dome * Math.Cos(angle), 2) + half * half);
            dc.PushTransform(new MatrixTransform(1, 0, 0, top / dome, 0, cy));
            dc.DrawGeometry(Ball(shellColor), edge, lidShape);
            dc.Pop();
            if (half > 0)
            {
                dc.DrawEllipse(new SolidColorBrush(Mix(shellColor, Colors.White, 0.5)), edge, new Point(0, cy), 47.6, half);
                if (half > 3) dc.DrawEllipse(inner, null, new Point(0, cy), 43.6, half - 3);
            }
            // Гнёзда и наушники в них. Пока крышка не поднялась, её передний край закрывает наушники сверху.
            dc.DrawEllipse(new SolidColorBrush(Mix(shellColor, Colors.Black, 0.1)), null, new Point(0, seam), 47.8, lip + 1.6);
            dc.DrawEllipse(inner, null, new Point(0, seam), 46.4, lip);
            bool covered = angle < 1;
            if (covered) dc.PushClip(new RectangleGeometry(new Rect(-300, cy - half, 600, 400)));
            buds();
            if (covered) dc.Pop();
            // Передняя стенка
            string rim = " C -28," + N(seam + lip * 4 / 3) + " 28," + N(seam + lip * 4 / 3) + " 47.8," + N(seam);
            dc.PushClip(Geometry.Parse("M -60,-10 L -47.8,-10" + rim + " L 60,-10 L 60,60 L -60,60 Z"));
            dc.DrawGeometry(Ball(shellColor), edge, body);
            dc.Pop();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Mix(shellColor, Colors.White, 0.7)), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M -47.8,-10" + rim));
            Lit(dc, 5 + 4 * k, light, lamp);
            dc.Pop();
        }

        /// Индикатор на передней стенке. Погасший — серая точка, горящий — светлое пятно с ореолом.
        static void Lit(DrawingContext dc, double y, double light, Color lamp)
        {
            light = Math.Max(0, Math.Min(1, light));
            var at = new Point(0, y);
            Action<Color, double, double> glow = (c, power, radius) =>
            {
                var b = new RadialGradientBrush();
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * power), c.R, c.G, c.B), 0.25));
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(110 * power), c.R, c.G, c.B), 0.55));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                dc.DrawEllipse(b, null, at, radius, radius);
            };
            // Белый свет на белом кейсе не виден, поэтому вокруг него корпус темнее.
            if (light > 0 && lamp == Colors.White) glow(Color.FromRgb(0x4A, 0x46, 0x40), 0.5 * light, 17);
            if (light > 0) glow(lamp, 0.9 * light, lamp == Colors.White ? 10 : 14);
            dc.DrawEllipse(new SolidColorBrush(Mix(Color.FromRgb(0x9A, 0x96, 0x8E), lamp, light)), null, at, 3.2, 3.2);
        }

        static string N(double v) { return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }

        static void Case(DrawingContext dc)
        {
            var c = shellColor;
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)), null, new Point(0, 40), 34, 4);
            dc.DrawGeometry(Ball(c), new Pen(new SolidColorBrush(Color.FromArgb(36, 0, 0, 0)), 1), body);
            var seam = Geometry.Parse("M -48,-10 C -30,-6.5 30,-6.5 48,-10");
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 95, 92, 86)), 1.6), seam);
        }
    }

    /// Заряд: число, молния и полоска.
    public class Meter : StackPanel
    {
        readonly TextBlock pct, bolt;
        readonly Border fill;
        readonly double full;

        public Meter(double size, double width)
        {
            full = width;
            pct = Ui.Text("—", size, Theme.OnSurface, true);
            bolt = Ui.Icon("\uE945", Math.Round(size * 0.62), Theme.Primary);
            bolt.Margin = new Thickness(4, 2, 0, 0);
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(pct); line.Children.Add(bolt);
            fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            Children.Add(line);
            Children.Add(new Border { Width = width, Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.ContainerHigh, Child = fill, Margin = new Thickness(0, 5, 0, 5) });
        }

        /// level меньше нуля — заряд неизвестен. waiting — вот-вот придёт: вместо прочерка оставляем пустую полоску.
        public void Set(int level, bool charging, bool stale, bool waiting = false)
        {
            bool known = level >= 0;
            pct.Text = known ? level + "%" : "—";
            Theme.Anim(pct, OpacityProperty, !known && waiting ? 0 : stale ? 0.6 : 1, 220);
            bolt.Visibility = known && charging ? Visibility.Visible : Visibility.Collapsed;
            fill.Background = level <= 20 && !charging ? Theme.Error : Theme.Primary;
            fill.Opacity = stale ? 0.5 : 1;
            Theme.Anim(fill, WidthProperty, known ? Math.Max(6, full * level / 100.0) : 0, 420);
        }
    }

    /// Кольцо заряда с рисунком наушника или кейса внутри.
    public class Ring : Motion
    {
        public const double Size = 96;
        const double line = 6, radius = (Size - line) / 2, clear = (line + 4) / radius * 180 / Math.PI;      // между концами дуг просвет в 4 точки
        static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        readonly int side;
        bool charging, faint, low, absent = true;

        /// side: -1 — левый наушник, 0 — кейс, 1 — правый.
        public Ring(int side) { this.side = side; Width = Height = Size; }

        /// level меньше нуля — заряд неизвестен. stale — последний известный, а не нынешний. absent — устройства нет на связи.
        public void Set(int level, bool charging, bool stale, bool absent)
        {
            bool low = level >= 0 && level <= 20 && !charging;
            if (this.charging != charging || faint != stale || this.low != low || this.absent != absent) { this.charging = charging; faint = stale; this.low = low; this.absent = absent; InvalidateVisual(); }
            Theme.Anim(this, LevelProperty, Math.Max(0, level) / 100.0, 500);
        }

        static Point At(double deg) { double a = deg * Math.PI / 180; return new Point(Size / 2 + radius * Math.Sin(a), Size / 2 - radius * Math.Cos(a)); }

        static void Arc(DrawingContext dc, Brush b, double from, double to)
        {
            var pen = new Pen(b, line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (to - from > 359) { dc.DrawEllipse(null, pen, new Point(Size / 2, Size / 2), radius, radius); return; }
            var g = new StreamGeometry();
            using (var x = g.Open()) { x.BeginFigure(At(from), false, false); x.ArcTo(At(to), new Size(radius, radius), 0, to - from > 180, SweepDirection.Clockwise, true, false); }
            dc.DrawGeometry(null, pen, g);
        }

        protected override void OnRender(DrawingContext dc)
        {
            // Молния занимает верх кольца, поэтому при зарядке дуга и дорожка начинаются и кончаются рядом с ней.
            double to = 360 * (double)GetValue(LevelProperty), gate = charging ? 22 : 0;
            if (to <= 0) Arc(dc, Theme.SecondaryCont, gate, 360 - gate);
            else
            {
                double end = 360 - Math.Max(gate, clear);
                if (end - to - clear > 1) Arc(dc, Theme.SecondaryCont, Math.Max(gate, to) + clear, end);
                dc.PushOpacity(faint ? 0.5 : 1);
                Arc(dc, low ? Theme.Error : Theme.Primary, gate, Math.Max(gate + 1, Math.Min(360 - gate, to)));
                dc.Pop();
            }
            var mid = new Point(Size / 2, Size / 2);
            if (side == 0) BudsArt.Case(dc, mid, 0.58, absent, Lid, Left, Right, Light, Lamp, Bob);
            else
            {
                // В кейсе наушник меньше и бледнее, а на пути туда и обратно подпрыгивает.
                double t = side < 0 ? Left : Right;
                dc.PushOpacity(absent ? 1 : 0.55 + 0.45 * Math.Max(0, Math.Min(1, t)));
                BudsArt.Device(dc, side, new Point(mid.X, mid.Y - 9 * Math.Sin(Math.PI * t)), 0.62 * (0.8 + 0.2 * t), absent);
                dc.Pop();
            }
            if (!charging) return;
            var top = new Point(Size / 2, line / 2);
            dc.DrawEllipse(Theme.Primary, null, top, 11, 11);
            Symbol.Draw(dc, Symbol.Find("bolt"), Theme.OnPrimary, new Rect(top.X - 8, top.Y - 8, 16, 16));
        }
    }

    /// Рисунок одного наушника без кольца.
    public class BudView : FrameworkElement
    {
        readonly int side;
        public BudView(int side, double size) { this.side = side; Width = Height = size; HorizontalAlignment = HorizontalAlignment.Center; }
        protected override void OnRender(DrawingContext dc) { BudsArt.Device(dc, side, new Point(ActualWidth / 2, ActualHeight / 2), ActualHeight / 92, false); }
    }

    /// Полоса с долей от нормы: заполненная часть, просвет в 4 точки и дорожка с точкой на конце.
    public class Gauge : FrameworkElement
    {
        static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Gauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        bool over;
        public Gauge() { Height = 8; }
        public void Set(double v) { over = v > 1; InvalidateVisual(); Theme.Anim(this, ValueProperty, Math.Max(0, Math.Min(1, v)), 500); }
        protected override void OnRender(DrawingContext dc)
        {
            double v = (double)GetValue(ValueProperty), w = ActualWidth, x = v > 0 ? Math.Max(8, w * v) : -4;
            if (w - x - 4 >= 8) { dc.DrawRoundedRectangle(Theme.SecondaryCont, null, new Rect(x + 4, 0, w - x - 4, 8), 4, 4); dc.DrawEllipse(Theme.Primary, null, new Point(w - 4, 4), 2, 2); }
            if (v > 0) dc.DrawRoundedRectangle(over ? Theme.Error : Theme.Primary, null, new Rect(0, 0, x, 8), 4, 4);
        }
    }

    /// Значки режимов звука на сетке 24: человек и «волна» вокруг него. Линии толщиной 2, как у остальных значков.
    public class AncIcon : FrameworkElement
    {
        readonly int mode;
        Brush fill;
        const double step = 2 * Math.PI * 9 / 14 / 2;       // 14 точек по кругу радиуса 9; длина в толщинах линии
        static readonly Geometry person = Frozen(Geometry.Parse("F1 M12,7.3 A2.3,2.3 0 1 1 11.99,7.3 Z M7.6,16.5 C7.6,14 9.7,12.8 12,12.8 C14.3,12.8 16.4,14 16.4,16.5 Z"));
        // «Выкл.»: волны нет, поэтому человек крупнее. Справа от черты просвет толщиной в неё саму, как у перечёркнутых значков Google.
        static readonly Geometry crossed = Frozen(Geometry.Combine(Geometry.Combine(person, Geometry.Empty, GeometryCombineMode.Union, new MatrixTransform(1.5, 0, 0, 1.5, -6, -6)),
            new LineGeometry(new Point(0.7, -0.7), new Point(24.7, 23.3)).GetWidenedPathGeometry(new Pen(Brushes.Black, 4)), GeometryCombineMode.Exclude, null));
        static readonly Geometry left = Frozen(Geometry.Parse("M12,3 A9,9 0 0 0 12,21")), right = Frozen(Geometry.Parse("M12,3 A9,9 0 0 1 12,21"));
        static Geometry Frozen(Geometry g) { g.Freeze(); return g; }

        public AncIcon(int mode, Brush b) { this.mode = mode; fill = b; Width = Height = 24; HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center; IsHitTestVisible = false; }
        public Brush Fill { get { return fill; } set { if (fill == value) return; fill = value; InvalidateVisual(); } }

        protected override void OnRender(DrawingContext dc)
        {
            var solid = new Pen(fill, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var dots = new Pen(fill, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashCap = PenLineCap.Round, DashStyle = new DashStyle(new[] { 0, step }, 0) };
            var c = new Point(12, 12);
            dc.DrawGeometry(fill, null, mode == 1 ? crossed : person);
            if (mode == 1) dc.DrawLine(solid, new Point(4, 4), new Point(20, 20));
            else if (mode == 2) dc.DrawEllipse(null, solid, c, 9, 9);
            else if (mode == 3) dc.DrawEllipse(null, dots, c, 9, 9);
            else { dc.DrawGeometry(null, solid, left); dc.DrawGeometry(null, dots, right); }
        }
    }

    /// Прокрутка без обрезанных краёв. Если за кромкой есть продолжение, содержимое у неё растворяется в фоне,
    /// а на поле справа видна тонкая полоса. Полоса лежит поверх и не сдвигает вёрстку.
    public class Scroller : Grid
    {
        const double veil = 48;             // высота затухания
        readonly ScrollViewer view;
        readonly LinearGradientBrush mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
        readonly Bar bar;
        double goal, pos, last;     // куда едем, где сейчас, время прошлого кадра
        bool gliding;

        public Scroller(FrameworkElement content, bool pan = true)
        {
            // Прозрачный фон обязателен: без него слой с маской кончается ровно по плашкам, и WPF удваивает их крайние точки.
            view = new ScrollViewer { Content = content, Focusable = false, Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = pan ? PanningMode.VerticalOnly : PanningMode.None };
            for (int i = 0; i < 6; i++) mask.GradientStops.Add(new GradientStop());
            bar = new Bar(this) { Width = Dim.Pad, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, Dim.Window) };
            Children.Add(view); Children.Add(bar);
            view.ScrollChanged += (s, e) => Sync();
            PreviewMouseWheel += (s, e) => { e.Handled = true; Wheel(e.Delta); };
            // Нижние углы окна скруглены: содержимое не должно за них выходить.
            SizeChanged += (s, e) => view.Clip = new RectangleGeometry(new Rect(0, -Dim.Window, ActualWidth, ActualHeight + Dim.Window), Dim.Window, Dim.Window);
            Unloaded += (s, e) => Stop();
            view.ManipulationBoundaryFeedback += (s, e) => e.Handled = true;       // иначе WPF сдвигает всё окно, когда палец доводит страницу до края
            content.RequestBringIntoView += (s, e) =>
            {
                var t = e.TargetObject as FrameworkElement;
                if (t == null || !t.IsDescendantOf(content)) return;
                e.Handled = true;
                var r = t.TransformToAncestor(content).TransformBounds(new Rect(t.RenderSize));
                double top = r.Top + content.Margin.Top - veil, bottom = r.Bottom + content.Margin.Top + veil;
                if (top < view.VerticalOffset) To(top, true); else if (bottom > view.VerticalOffset + view.ViewportHeight) To(bottom - view.ViewportHeight, true);
            };
        }

        public double Offset { get { return view.VerticalOffset; } }
        public double Most { get { return view.ScrollableHeight; } }
        public double Page { get { return view.ViewportHeight; } }
        /// Насколько плотны затухания сверху и снизу: 0 — продолжения нет.
        public double Above { get; private set; }
        public double Below { get; private set; }

        void Sync()
        {
            if (!gliding) goal = Offset;
            Above = Math.Min(1, Offset / Dim.Section);
            Below = Math.Min(1, (Most - Offset) / veil);
            Fade();
            bar.Visibility = Most > 0.5 ? Visibility.Visible : Visibility.Collapsed;
            bar.InvalidateVisual();
        }

        /// Маска на самом содержимом, а не накладка цвета фона: накладка из-за округления цвета даёт на ровном месте едва заметные полосы.
        void Fade()
        {
            double h = view.ActualHeight;
            if (h < 1 || Above == 0 && Below == 0) { view.OpacityMask = null; return; }
            mask.EndPoint = new Point(0, h);
            Action<int, double, double> stop = (i, y, hidden) => { mask.GradientStops[i].Offset = y / h; mask.GradientStops[i].Color = Color.FromArgb((byte)Math.Round(255 * (1 - hidden)), 0, 0, 0); };
            stop(0, 0, Above); stop(1, Dim.Section / 2, Above * 0.65); stop(2, Dim.Section, 0);
            stop(3, h - veil, 0); stop(4, h - veil / 2, Below * 0.65); stop(5, h, Below);
            view.OpacityMask = mask;
        }

        /// Сразу на место, даже если вёрстка ещё не посчитана.
        public void Jump(double y) { Stop(); goal = y; view.ScrollToVerticalOffset(y); }

        public void To(double y, bool smooth)
        {
            goal = Math.Max(0, Math.Min(Most, y));
            if (!smooth || Theme.Still) { Jump(goal); return; }
            if (gliding) return;
            gliding = true; pos = Offset; last = -1;
            CompositionTarget.Rendering += Glide;
        }

        void Stop() { if (!gliding) return; gliding = false; CompositionTarget.Rendering -= Glide; }

        void Glide(object s, EventArgs e)
        {
            double now = ((RenderingEventArgs)e).RenderingTime.TotalSeconds, dt = last < 0 ? 0.016 : now - last;
            last = now;
            pos += (goal - pos) * (1 - Math.Exp(-dt / 0.06));
            if (Math.Abs(goal - pos) < 0.5) Jump(goal); else view.ScrollToVerticalOffset(pos);
        }

        void Wheel(int delta)
        {
            int lines = SystemParameters.WheelScrollLines;
            double step = lines < 0 ? Page * 0.8 : lines * 32;
            // Колесо идёт щелчками, их сглаживаем. Тачпад присылает мелкие шаги и плавен сам.
            To(goal - delta / 120.0 * step, Math.Abs(delta) >= 120);
        }

        /// PageUp, PageDown, Home, End. false — не наша клавиша или прокручивать нечего.
        public bool Press(Key k)
        {
            if (Most <= 0) return false;
            if (k == Key.PageDown) To(goal + Page - 2 * veil, true);
            else if (k == Key.PageUp) To(goal - Page + 2 * veil, true);
            else if (k == Key.Home) To(0, true);
            else if (k == Key.End) To(Most, true);
            else return false;
            return true;
        }

        class Bar : FrameworkElement
        {
            static readonly DependencyProperty ThickProperty = DependencyProperty.Register("Thick", typeof(double), typeof(Bar), new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));
            readonly Scroller own;
            double grab;
            public Bar(Scroller s) { own = s; }

            double Long { get { return Math.Max(32, ActualHeight * own.Page / (own.Page + own.Most)); } }
            double At { get { return own.Most > 0 ? (ActualHeight - Long) * own.Offset / own.Most : 0; } }

            protected override void OnRender(DrawingContext dc)
            {
                double t = (double)GetValue(ThickProperty);
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
                dc.PushOpacity(0.38 + (t - 4) * 0.08);
                dc.DrawRoundedRectangle(Theme.OnVariant, null, new Rect((ActualWidth - t) / 2, At, t, Long), t / 2, t / 2);
                dc.Pop();
            }
            void Settle() { Theme.Anim(this, ThickProperty, IsMouseOver || IsMouseCaptured ? 8 : 4, 120); }
            protected override void OnMouseEnter(MouseEventArgs e) { Settle(); }
            protected override void OnMouseLeave(MouseEventArgs e) { Settle(); }
            protected override void OnLostMouseCapture(MouseEventArgs e) { Settle(); }
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                e.Handled = true;
                double y = e.GetPosition(this).Y;
                if (y < At) own.Press(Key.PageUp);
                else if (y > At + Long) own.Press(Key.PageDown);
                else { grab = y - At; CaptureMouse(); }
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (IsMouseCaptured) own.To((e.GetPosition(this).Y - grab) / Math.Max(1, ActualHeight - Long) * own.Most, false);
            }
            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; ReleaseMouseCapture(); }
        }
    }
}
