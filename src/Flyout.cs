// Большое окно: главный экран и вложенные страницы. Размеры берутся из Dim, шрифты — из Typo.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace PixelBuds
{
    public class Flyout : Window
    {
        readonly Controller ctl;
        readonly Grid root = new Grid { Width = Dim.Wide + 2 * Dim.Shade, VerticalAlignment = VerticalAlignment.Bottom, UseLayoutRounding = true };
        readonly Border back = new Border { Margin = new Thickness(Dim.Shade), CornerRadius = new CornerRadius(Dim.Window), Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Direction = 270 } };
        readonly Grid host = new Grid { Margin = new Thickness(Dim.Shade) };
        readonly Grid snack = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Dim.Shade + Dim.Pad), Opacity = 0, IsHitTestVisible = false };
        readonly DispatcherTimer snackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly DispatcherTimer slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly List<Action> refresh = new List<Action>();
        readonly Dictionary<string, double> offsets = new Dictionary<string, double>();     // где остановилась прокрутка на страницах выше
        readonly Dictionary<string, string> focused = new Dictionary<string, string>();     // и какая строка там была выбрана с клавиатуры
        string page = "main";
        internal StackPanel body;
        internal Scroller scroll;
        double natural;         // высота главного экрана вместе с шапкой
        Action leave;
        bool queued;
        public DateTime HiddenAt;
        public Action LookChanged = delegate { };       // выбрали другой цвет или язык
        public Action ShowSample;       // открыть окно-пример
        public bool Sample;             // это и есть пример: наушники ненастоящие
        Updater updates;                // null — обновляться самим не нужно
        Func<bool> install;             // ставит программу на компьютер

        public Flyout(Controller c)
        {
            ctl = c;
            Title = "Pixel Buds";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // Само окно прозрачное и во всю высоту экрана, а видимая часть прижата к низу: так её высота меняется плавно.
            Width = root.Width; Height = SystemParameters.WorkArea.Height;
            Win.HideFromAltTab(this);
            snackTimer.Tick += (s, e) => { snackTimer.Stop(); Theme.Anim(snack, OpacityProperty, 0, 200); };
            slow.Tick += (s, e) => Refresh();
            ctl.Changed += Queue;
            ctl.Toast += m => Dispatcher.BeginInvoke(new Action(() => Snack(m)));
            Deactivated += (s, e) => HideFlyout();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; if (!Back()) HideFlyout(); }
                else if (e.Key == Key.System && e.SystemKey == Key.Left) e.Handled = Back();
                else if (scroll.Press(e.Key)) e.Handled = true;
            };
            PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.XButton1) e.Handled = Back(); };
            root.Children.Add(back); root.Children.Add(host); root.Children.Add(snack);
            Content = root;
            Build();
        }

        /// Окно узнаёт, как обновлять и устанавливать программу.
        public void Attach(Updater u, Func<bool> put) { updates = u; install = put; u.Changed += Queue; }

        /// Страница с вопросом первого запуска: установить ли программу, а в версии из магазина — включить ли автозапуск. Пока не ответят, она встречает в окне каждый раз.
        public string Question { get { return install != null && ctl.Config.Get("place", "") == "ask" ? "install" : ctl.Config.Get("login", "") == "ask" ? "login" : null; } }

        void Queue()
        {
            if (queued) return;
            queued = true;
            Dispatcher.BeginInvoke(new Action(() => { queued = false; Refresh(); }));
        }

        void Refresh() { foreach (var a in refresh.ToArray()) a(); }

        /// Собирает окно заново: при запуске и когда сменились цвета или язык.
        public void Build()
        {
            back.Background = Theme.Surface;
            ((DropShadowEffect)back.Effect).Opacity = Theme.Dark ? 0.55 : 0.28;
            Go(page);
        }

        public void ShowFlyout()
        {
            var wa = SystemParameters.WorkArea;
            Height = wa.Height; Left = wa.Right - Width; Top = wa.Top;
            page = "main"; scroll = null;
            Go("main");
            if (Question != null) Go(Question);
            Show(); Activate();
            slow.Start();
            if (Theme.Still) return;
            root.Opacity = 0;
            Theme.Anim(root, OpacityProperty, 1, 150, force: true);
            Slide(root, TranslateTransform.YProperty, 40, 350);
        }

        /// Сдвигает элемент на место из смещённого положения.
        static void Slide(UIElement e, DependencyProperty axis, double from, int ms)
        {
            var t = new TranslateTransform();
            e.RenderTransform = t;
            t.BeginAnimation(axis, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Theme.Enter });
        }

        public void HideFlyout()
        {
            if (!IsVisible) return;
            HiddenAt = DateTime.UtcNow;
            slow.Stop();
            Leave();
            Hide();
        }

        void Leave() { var l = leave; leave = null; if (l != null) l(); }

        public void Snack(string text)
        {
            if (!IsVisible) return;
            snack.Children.Clear();
            snack.Children.Add(new Border { Background = Theme.Inverse, CornerRadius = new CornerRadius(Dim.Inner), MinHeight = 48, Padding = new Thickness(Dim.Pad, 14, Dim.Pad, 14), Child = Ui.Text(text, Typo.BodyMedium, Theme.OnInverse) });
            Theme.Anim(snack, OpacityProperty, 1, 150);
            snackTimer.Stop(); snackTimer.Start();
        }

        /// Высота окна: главный экран помещается целиком, если хватает места. Вложенные страницы открываются в тех же границах.
        void Frame(bool smooth)
        {
            if (page == "main") { body.Measure(new Size(Dim.Wide, double.PositiveInfinity)); natural = Dim.Bar + body.DesiredSize.Height; }
            double h = Math.Min(Height, natural + 2 * Dim.Shade);
            if (smooth) { Theme.Anim(root, HeightProperty, h, 250); return; }
            root.BeginAnimation(HeightProperty, null);
            root.Height = h;
        }

        // --- Переходы ---

        string Above(string p) { return p == "main" ? null : p == "eq" || p == "fit" ? "sound" : p == "install" && Question != p ? "more" : "main"; }

        /// На уровень выше. false — уже на главном экране.
        bool Back() { string up = Above(page); if (up != null) Go(up); return up != null; }

        public void Go(string p)
        {
            bool active = IsKeyboardFocusWithin, keys = active && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            string old = page, title = "", mark = active ? AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement) : "";
            bool up = Above(old) == p, forward = !up && p != old && p != "main";
            double offset = scroll == null ? 0 : scroll.Offset;
            if (forward) { offsets[old] = offset; focused[old] = mark; }
            if (up) { offsets.TryGetValue(p, out offset); focused.TryGetValue(p, out mark); }
            Leave();
            page = p;
            refresh.Clear();
            body = new StackPanel { Margin = new Thickness(Dim.Pad, Dim.Gap, Dim.Pad, Dim.Pad), VerticalAlignment = VerticalAlignment.Top };
            switch (p)
            {
                case "sound": title = L.T("Звук", "Sound"); Sound(body); break;
                case "eq": title = L.T("Эквалайзер", "Equalizer"); Equalizer(body); break;
                case "touch": title = L.T("Управление", "Controls"); Touch(body); break;
                case "find": title = L.T("Найти наушники", "Find earbuds"); FindPage(body); break;
                case "fit": title = L.T("Проверка посадки", "Eartip seal check"); Fit(body); break;
                case "health": title = L.T("Здоровье слуха", "Hearing wellness"); Health(body); break;
                case "link": title = L.T("Подключение к ПК", "PC connection"); LinkPage(body); break;
                case "install": title = L.T("Установка", "Installation"); InstallPage(body); break;
                case "login": title = L.T("Автозапуск", "Startup"); LoginPage(body); break;
                case "more": title = L.T("Настройки", "Settings"); More(body); break;
                default: Main(body); break;
            }
            // На странице эквалайзера палец двигает вертикальные ползунки, а не страницу.
            scroll = new Scroller(body, p != "eq");
            Morph first;
            var head = p == "main" ? HomeBar(out first) : PageBar(title, out first);
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(scroll, 1);
            g.Children.Add(head); g.Children.Add(scroll);
            var view = new AdornerDecorator { Child = g };      // кольцо фокуса у кнопок в шапке едет вместе со страницей
            host.Children.Clear();
            host.Children.Add(view);
            Refresh();
            Frame(IsVisible);
            var made = body;
            body.SizeChanged += (s, e) => { if (page == "main" && made == body && e.HeightChanged) Frame(true); };
            if (up || old == p) scroll.Jump(offset);
            if (active) Focus();
            if (keys)
            {
                var to = forward ? first : Find(view, mark) ?? first;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => to.Focus()));
            }
            if (Theme.Still || !(forward || up)) return;
            view.Opacity = 0;
            Theme.Anim(view, OpacityProperty, 1, 200, force: true);
            Slide(view, TranslateTransform.XProperty, forward ? 32 : -32, 300);
        }

        static Morph Find(object o, string name)
        {
            var d = o as DependencyObject;
            if (d == null || string.IsNullOrEmpty(name)) return null;
            var m = d as Morph;
            if (m != null && m.Click != null && AutomationProperties.GetName(m) == name) return m;
            foreach (object x in LogicalTreeHelper.GetChildren(d)) if ((m = Find(x, name)) != null) return m;
            return null;
        }

        // --- Строительные блоки ---

        FrameworkElement HomeBar(out Morph gear)
        {
            var name = Ui.Centered("", Typo.Title, Theme.OnSurface);
            var state = Ui.Centered("", Typo.BodyMedium, Theme.OnVariant);
            foreach (var t in new[] { name, state }) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }
            refresh.Add(() => { name.Text = ctl.Name; state.Text = Sample ? L.T("Пример: наушники не подключены", "Demo: no earbuds connected") : StatusText(ctl); });
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Dim.Bar, 0, Dim.Bar, 0) };
            s.Children.Add(name); s.Children.Add(state);
            gear = RoundIcon("settings", L.T("Настройки", "Settings"), () => Go("more"));
            gear.HorizontalAlignment = HorizontalAlignment.Right;
            var g = new Grid { Height = Dim.Bar };
            g.Children.Add(s); g.Children.Add(gear);
            return g;
        }

        FrameworkElement PageBar(string title, out Morph back)
        {
            back = RoundIcon("arrow_back", L.T("Назад", "Back"), () => Back());
            back.HorizontalAlignment = HorizontalAlignment.Left;
            var t = Ui.Text(title, Typo.Title, Theme.OnSurface);
            t.Margin = new Thickness(Dim.Key, 0, Dim.Pad, 0); t.TextWrapping = TextWrapping.NoWrap;
            var g = new Grid { Height = Dim.Bar };
            g.Children.Add(back); g.Children.Add(t);
            return g;
        }

        static Morph RoundIcon(string icon, string name, Action click)
        {
            var b = new Morph { Width = Dim.Small, Height = Dim.Small, Rest = Dim.Small / 2, PressRadius = Dim.Over, Background = Theme.ContainerHigh, Child = new Symbol(icon, 24, Theme.OnSurface),
                Margin = new Thickness(Dim.Pad, 0, Dim.Pad, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Clickable(b, name, click);
            Ui.Tip(b, name);
            return b;
        }

        static void Put(Panel p, FrameworkElement e, double top) { e.Margin = new Thickness(0, top, 0, 0); p.Children.Add(e); }

        static Morph Card(UIElement child) { return new Morph { Background = Theme.Container, Rest = Dim.Block, Padding = new Thickness(Dim.Pad), Child = child }; }

        static Symbol Lead(string icon) { return new Symbol(icon, 24, Theme.OnVariant); }

        /// Группа строк: внешние углы крупные, внутренние мелкие, между строками шов в две точки. Скрытые строки не в счёт.
        StackPanel Group(params Morph[] rows)
        {
            var s = new StackPanel();
            foreach (var r in rows) { r.Edge = Dim.Block; r.Rest = Dim.Inner; s.Children.Add(r); }
            refresh.Add(() =>
            {
                Morph first = null, last = null;
                foreach (var r in rows) if (r.Visibility == Visibility.Visible) { first = first ?? r; last = r; }
                foreach (var r in rows)
                {
                    r.Outer = Side.Left | Side.Right | (r == first ? Side.Top : 0) | (r == last ? Side.Bottom : 0);
                    r.Margin = new Thickness(0, r == first ? 0 : Dim.Seam, 0, 0);
                }
            });
            return s;
        }

        static TextBlock Label(string s) { var t = Ui.Text(s, Typo.TitleSmall, Theme.Primary); t.Margin = new Thickness(Dim.Gap, Dim.Section, Dim.Gap, Dim.Gap); return t; }
        static TextBlock Note(string s) { var t = Ui.Text(Ui.Glue(s), Typo.BodySmall, Theme.OnVariant); t.Margin = new Thickness(Dim.Gap, 12, Dim.Gap, 0); return t; }

        /// Строка, которая открывает страницу.
        Row Nav(string icon, string title, string sub, string to)
        {
            // Стрелка узкая и стоит посередине своего квадрата: сдвигаем, чтобы её край совпал с краем переключателей.
            return new Row(Lead(icon), title, sub, new Symbol("chevron_right", 24, Theme.OnVariant) { Margin = new Thickness(0, 0, -Dim.Gap, 0) }, () => Go(to));
        }

        /// Переключатель настройки наушников. Если модель или прошивка её не знает — строка скрыта.
        Row Toggle(int id, string icon, string title, string sub, long onValue = 1, long offValue = 0)
        {
            var sw = new M3Switch();
            var row = new Row(Lead(icon), title, sub, sw, () => ctl.Set(id, sw.On ? offValue : onValue));
            row.Checked = () => sw.On; row.Pressing += sw.Press;
            refresh.Add(() =>
            {
                var v = ctl.State.Int(id);
                sw.On = v == onValue;
                row.Visibility = ctl.Ready && v == null ? Visibility.Collapsed : Visibility.Visible;
                Allow(row, v != null);
            });
            return row;
        }

        Row AppToggle(string icon, string title, string sub, Func<bool> get, Action<bool> set)
        {
            var sw = new M3Switch();
            var row = new Row(Lead(icon), title, sub, sw, () => { set(!get()); Refresh(); });
            row.Checked = () => sw.On; row.Pressing += sw.Press;
            refresh.Add(() => sw.On = get());
            return row;
        }

        /// Недоступная строка бледнеет, а её плашка остаётся прежней.
        static void Allow(Row r, bool on) { r.IsEnabled = on; ((UIElement)r.Child).Opacity = on ? 1 : Dim.Off; }

        /// Кнопка связанной группы: выбранная — капсула, у остальных крупно скруглены только внешние углы группы.
        Morph Segment(Grid g, int col, int row, int cols, int rows, double height, UIElement child, Action<Brush> tint, string name, Func<bool> on, Action click)
        {
            var b = new Morph { Child = child, Height = height, Edge = height / 2, Margin = new Thickness(col == 0 ? 0 : 1, row == 0 ? 0 : 1, col == cols - 1 ? 0 : 1, row == rows - 1 ? 0 : 1),
                Outer = (col == 0 ? Side.Left : 0) | (row == 0 ? Side.Top : 0) | (col == cols - 1 ? Side.Right : 0) | (row == rows - 1 ? Side.Bottom : 0) };
            Grid.SetColumn(b, col); Grid.SetRow(b, row);
            g.Children.Add(b);
            Ui.Clickable(b, name, click);
            b.Checked = on;
            refresh.Add(() =>
            {
                bool yes = on();
                b.Background = yes ? Theme.Primary : Theme.SecondaryCont;
                tint(b.Ink = yes ? Theme.OnPrimary : Theme.OnSurface);
                b.PressRadius = yes ? height / 2 : Dim.Inner;
                b.Rest = yes ? height / 2 : Dim.Soft;
            });
            return b;
        }

        /// Связанные кнопки, из которых выбрана одна.
        Grid Choice(string[] names, int cols, Func<int> get, Action<int> set)
        {
            var g = new Grid();
            int rows = (names.Length + cols - 1) / cols;
            for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var t = Ui.Centered(names[i], Typo.Label, Theme.OnSurface);
                t.TextWrapping = TextWrapping.NoWrap;
                Segment(g, i % cols, i / cols, cols, rows, Dim.Small, t, x => t.Foreground = x, names[i], () => get() == n, () => { set(n); Refresh(); });
            }
            return g;
        }

        /// Что сделать, чтобы наушники заработали, и как это назвать: на большой кнопке и на маленькой. null — ничего: всё в порядке или уже подключаемся.
        Action Remedy(out string full, out string brief)
        {
            full = brief = null;
            switch (ctl.Link)
            {
                case Link.NoRadio: full = L.T("Включить Bluetooth", "Turn on Bluetooth"); brief = L.T("Включить", "Turn on"); return BluetoothSettings;
                case Link.NotPaired: full = L.T("Сопрячь наушники", "Pair earbuds"); brief = L.T("Сопрячь", "Pair"); return () => Go("link");
                case Link.Connected: return null;
            }
            if (ctl.Link == Link.Connecting || ctl.Arriving) { full = L.T("Подключаюсь…", "Connecting…"); return null; }
            if (ctl.KeyLost) { full = L.T("Сопрячь заново", "Pair again"); brief = L.T("Сопрячь", "Pair"); return () => Go("link"); }
            full = brief = L.T("Подключить", "Connect");
            return ctl.ConnectNow;
        }

        /// Пока наушники не на связи, страница бесполезна: говорим, почему, и даём кнопку, которая это исправит.
        FrameworkElement Offline(string lost = null)
        {
            lost = lost ?? L.T("Настройки недоступны", "Settings unavailable");
            Action run = null;
            var btn = Ui.Button("", true, () => { if (run != null) run(); });
            var row = new Row(Lead("bluetooth_disabled"), "", "", btn);
            var g = Group(row);
            g.Margin = new Thickness(0, 0, 0, Dim.Pad);
            refresh.Add(() =>
            {
                string full, brief;
                run = Remedy(out full, out brief);
                g.Visibility = ctl.Ready ? Visibility.Collapsed : Visibility.Visible;
                btn.Visibility = run == null ? Visibility.Collapsed : Visibility.Visible;
                if (run != null) Ui.Caption(btn, brief);
                row.Title.Text = ctl.Link == Link.NotPaired ? L.T("Не сопряжены", "Not paired") : StatusText(ctl);
                row.Sub.Text = ctl.Blocked ? L.T("Наушники подключены, но не отвечают", "Connected, but the earbuds don’t respond") :
                    run == null ? L.T("Обычно это занимает пару секунд", "This usually takes a few seconds") : lost;
            });
            return g;
        }

        // --- Главный экран ---

        public static readonly int[] AncOrder = { 2, 4, 3, 1 };
        public static string AncName(long? m)
        {
            switch (m)
            {
                case 1: return L.T("Выкл.", "Off");
                case 2: return L.T("Шумодав", "Noise cancellation");
                case 3: return L.T("Прозрачность", "Transparency");
                case 4: return L.T("Адаптивный", "Adaptive");
                default: return "—";
            }
        }

        public static string StatusText(Controller c)
        {
            switch (c.Link)
            {
                case Link.NoRadio: return L.T("Bluetooth выключен", "Bluetooth is off");
                case Link.NotPaired: return L.T("Не сопряжены с этим ПК", "Not paired with this PC");
                case Link.Connecting: return L.T("Подключаюсь…", "Connecting…");
                case Link.Disconnected: return c.Arriving ? L.T("Подключаюсь…", "Connecting…") : c.KeyLost ? L.T("Сопряжение сбилось", "Pairing lost") :
                    c.CaseOpen ? L.T("Кейс открыт", "Case open") : L.T("Не подключены", "Not connected");
            }
            if (!c.Ready) return c.Blocked ? L.T("Настройки недоступны", "Settings unavailable") : L.T("Читаю настройки…", "Loading settings…");
            return c.State.OtherHostPlays ? L.T("Играет другое устройство", "Another device is playing") : L.T("Подключены", "Connected");
        }

        static string LeftName { get { return L.T("Левый", "Left"); } }
        static string RightName { get { return L.T("Правый", "Right"); } }
        static string CaseName { get { return L.T("Кейс", "Case"); } }

        void Main(StackPanel p)
        {
            var g = new Grid();
            for (int i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            Battery(g, 0, -1, LeftName, () => ctl.State.Left, () => ctl.State.LeftInCase);
            Battery(g, 1, 0, CaseName, () => ctl.State.Case, () => false);
            Battery(g, 2, 1, RightName, () => ctl.State.Right, () => ctl.State.RightInCase);
            Put(p, g, Dim.Gap);
            if (updates != null)
            {
                var row = UpdateRow();
                Put(p, row, Dim.Pad);
                refresh.Add(() => row.Visibility = updates.Found != null ? Visibility.Visible : Visibility.Collapsed);
            }
            Put(p, Offer(), Dim.Section);
            Put(p, Anc(), Dim.Section);
            Put(p, Group(
                Nav("graphic_eq", L.T("Звук", "Sound"), L.T("Эквалайзер, распознавание разговора", "Equalizer, conversation detection"), "sound"),
                Nav("touch_app", L.T("Управление", "Controls"), L.T("Касания, удержание, жесты головой", "Taps, press and hold, head gestures"), "touch"),
                Nav("location_on", L.T("Найти наушники", "Find earbuds"), L.T("Включить громкий сигнал", "Play a loud sound"), "find"),
                Nav("hearing", L.T("Здоровье слуха", "Hearing wellness"), L.T("Громкость и нагрузка за неделю", "Volume and weekly exposure"), "health"),
                Nav("laptop_windows", L.T("Подключение к ПК", "PC connection"), L.T("Автоподключение и автозапуск", "Auto-connect and startup"), "link")), Dim.Section);
        }

        /// Кольцо заряда с числом и подписью.
        void Battery(Grid g, int col, int side, string name, Func<Cell> cell, Func<bool> inCase)
        {
            var ring = new Ring(side) { HorizontalAlignment = HorizontalAlignment.Center };
            var pct = Ui.Centered("—", Typo.TitleMedium, Theme.OnSurface);
            var cap = Ui.Centered(name, Typo.BodySmall, Theme.OnVariant);
            var s = new StackPanel { Background = Brushes.Transparent };
            s.Children.Add(ring); Put(s, pct, Dim.Gap); s.Children.Add(cap);
            Grid.SetColumn(s, col);
            g.Children.Add(s);
            string tip = null;
            refresh.Add(() =>
            {
                int level; bool there, charging, wireless, stale;
                lock (ctl.State) { var c = cell(); level = c.Level; charging = c.Charging; wireless = c.Wireless; stale = c.Stale; there = inCase(); }
                bool known = level >= 0 && ctl.Live;
                ring.Show(Pose.Of(ctl), true);
                ring.Set(known ? level : -1, known && charging && !stale, stale, !ctl.Live || side != 0 && ctl.Ready && level < 0);
                pct.Text = !known ? "—" : stale ? L.T("было {0}%", "was {0}%", level) : level + "%";
                pct.Foreground = known && !stale ? Theme.OnSurface : Theme.OnVariant;
                cap.Text = known && there && !stale ? L.T("{0} в кейсе", "{0}, in case", name) : name;
                string say = !known ? L.T("Заряд неизвестен", "Battery level unknown") :
                    stale ? L.T("Последние известные данные.", "Last known level.") + (side == 0 ? L.T(" Кейс сообщает заряд, когда в нём лежит наушник.", " The case reports its level while an earbud is inside.") : "") :
                    !charging ? L.T("Не заряжается", "Not charging") : wireless ? L.T("Заряжается без провода", "Charging wirelessly") : L.T("Заряжается", "Charging");
                if (say == tip) return;
                Ui.Tip(s, tip = say);
            });
        }

        /// Действие для нынешнего состояния связи: крупная кнопка, если без него не обойтись, обычная — если оно на выбор. Когда всё в порядке, кнопки нет.
        FrameworkElement Offer()
        {
            Action run = null;
            Action click = () => { if (run != null) run(); };
            Morph need = Ui.Button("", true, click, true), may = Ui.Button(L.T("Переключить звук сюда", "Switch audio to this PC"), false, click);
            may.HorizontalAlignment = HorizontalAlignment.Center;
            var g = new Grid();
            g.Children.Add(need); g.Children.Add(may);
            refresh.Add(() =>
            {
                string text, brief;
                run = Remedy(out text, out brief);
                bool wait = run == null, other = text == null && ctl.Ready && ctl.State.OtherHostPlays;
                if (other) run = ctl.TakeAudio;
                g.Visibility = text != null || other ? Visibility.Visible : Visibility.Collapsed;
                need.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
                may.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
                if (text != null) Ui.Caption(need, text);
                Ui.Enable(need, !wait);
            });
            return g;
        }

        void BluetoothSettings() { WindowsSettings("bluetooth", L.T("Включите Bluetooth в параметрах Windows", "Turn on Bluetooth in Windows Settings")); }

        /// Открывает страницу параметров Windows. hint — что сделать, если она не открылась.
        void WindowsSettings(string page, string hint)
        {
            Action<string> fail = why => { Log.Write("Параметры Windows, " + page + ": " + why); Dispatcher.BeginInvoke(new Action(() => Snack(hint))); };
            try
            {
                var ask = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:" + page));
                ask.Completed = (a, s) => { if (s != Windows.Foundation.AsyncStatus.Completed || !a.GetResults()) fail("не открылись, " + s); };
            }
            catch (Exception e) { fail(e.Message); }
        }

        FrameworkElement Anc()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < 4; i++)
            {
                int mode = AncOrder[i];
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var ic = new AncIcon(mode, Theme.OnSurface);
                var t = Ui.Centered(AncName(mode), Typo.BodySmall, Theme.OnVariant);
                Func<bool> on = () => ctl.State.Int(Sid.Anc) == mode;
                Segment(g, i, 0, 4, 1, Dim.Medium, ic, x => ic.Fill = x, AncName(mode), on, () => ctl.SetAnc(mode));
                // Подпись тоже нажимается, как в приложении на телефоне.
                t.Padding = new Thickness(0, Dim.Gap, 0, 0); t.Background = Brushes.Transparent; t.HorizontalAlignment = HorizontalAlignment.Stretch; t.Cursor = Cursors.Hand;
                t.VerticalAlignment = VerticalAlignment.Stretch;        // подпись в две строки не сдвигает соседние вниз
                t.MouseLeftButtonUp += (s, e) => ctl.SetAnc(mode);
                Grid.SetColumn(t, i); Grid.SetRow(t, 1);
                g.Children.Add(t);
                refresh.Add(() => { t.Foreground = on() ? Theme.OnSurface : Theme.OnVariant; t.FontWeight = on() ? FontWeights.SemiBold : FontWeights.Normal; });
            }
            var hint = Ui.Centered(L.T("Наденьте наушники, чтобы менять режим", "Put your earbuds in to change the mode"), Typo.BodySmall, Theme.OnVariant);
            hint.Margin = new Thickness(0, Dim.Gap, 0, 0);
            var all = new StackPanel();
            all.Children.Add(g); all.Children.Add(hint);
            refresh.Add(() =>
            {
                hint.Visibility = ctl.Ready && ctl.State.Int(Sid.Anc) == 0 ? Visibility.Visible : Visibility.Collapsed;
                Ui.Enable(g, ctl.Ready);
            });
            return all;
        }

        // --- Звук ---

        static string[] PresetNames
        {
            get { return new[] { L.T("Ровный", "Flat"), L.T("Мощный бас", "Heavy bass"), L.T("Лёгкий бас", "Light bass"), L.T("Универсальный", "Balanced"), L.T("Вокал", "Vocal boost"), L.T("Чёткость", "Clarity") }; }
        }
        static readonly float[][] presets = {
            new float[] { 0, 0, 0, 0, 0 }, new float[] { 5, 3.5f, 0, 0, 0.5f }, new float[] { -4, -2, 0, 0, 0 },
            new float[] { 1.5f, 0.5f, -0.5f, 1, 1.5f }, new float[] { -2, -1, 3, 2, 0 }, new float[] { -1, -1, 1, 3, 3.5f } };

        /// Какой готовый вариант сейчас включён. -1 — своя настройка.
        int Preset()
        {
            var m = ctl.State.Msg(Sid.Eq);
            if (m == null) return -1;
            var cur = BudsState.EqFromMsg(m);
            for (int i = 0; i < presets.Length; i++)
            {
                bool same = true;
                for (int k = 0; k < 5; k++) same &= Math.Abs(cur[k] - presets[i][k]) <= 0.05;
                if (same) return i;
            }
            return -1;
        }

        void Sound(StackPanel p)
        {
            p.Children.Add(Offline());
            p.Children.Add(Group(
                Toggle(Sid.Conversation, "forum", L.T("Распознавание разговора", "Conversation detection"), L.T("Пауза, когда вы говорите", "Pauses when you start talking")),
                Nav("earbuds", L.T("Проверка посадки", "Eartip seal check"), L.T("Подходят ли насадки", "See if your eartips fit"), "fit")));

            p.Children.Add(Label(L.T("Эквалайзер и баланс", "EQ and balance")));
            var eq = Nav("tune", L.T("Эквалайзер", "Equalizer"), "", "eq");
            refresh.Add(() => { int i = Preset(); eq.Sub.Text = ctl.State.Msg(Sid.Eq) == null ? L.T("Готовые варианты и свой", "Presets and your own") : i < 0 ? L.T("Своя настройка", "Custom") : PresetNames[i]; });

            var bal = new M3Slider { Centered = true, Min = -100, Max = 100, Height = M3Slider.Grip };
            AutomationProperties.SetName(bal, L.T("Баланс", "Balance"));
            bal.Changed += x => ctl.Set(Sid.Balance, BudsState.BalanceToRaw((int)x));
            var balance = new Row(Lead("balance"), L.T("Баланс", "Balance"), "", null).Under(bal, Dim.Key - 2 * Dim.Pad, 0);
            refresh.Add(() =>
            {
                var raw = ctl.State.Int(Sid.Balance);
                int v = raw == null ? 0 : BudsState.BalanceFromRaw(raw.Value);
                bal.Value = v;
                balance.Sub.Text = v == 0 ? L.T("По центру", "Centered") : v < 0 ? L.T("Левый громче на {0}%", "Left is {0}% louder", -v) : L.T("Правый громче на {0}%", "Right is {0}% louder", v);
                Allow(balance, raw != null);
            });
            p.Children.Add(Group(eq, balance, Toggle(Sid.Mono, "headphones", L.T("Моно", "Mono audio"), L.T("Одинаковый звук в обоих ушах", "Same sound in both ears"))));
        }

        void Equalizer(StackPanel p)
        {
            p.Children.Add(Offline());
            var ready = Choice(PresetNames, 3, Preset, i => ctl.Set(Sid.Eq, BudsState.EqToRaw(presets[i])));
            p.Children.Add(ready);

            string[] bands = { L.T("Низкий\nбас", "Low\nbass"), L.T("Бас", "Bass"), L.T("Средние", "Mid"), L.T("Высокие", "Treble"), L.T("Верхние\nвысокие", "Upper\ntreble") };
            var g = new Grid();
            var sl = new M3Slider[5];
            for (int i = 0; i < 5; i++)
            {
                int n = i;
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var val = Ui.Centered("0", Typo.Label, Theme.OnSurface);
                var cap = Ui.Centered(bands[i], Typo.BodySmall, Theme.OnVariant);
                sl[i] = new M3Slider { Vertical = true, Centered = true, Min = -6, Max = 6, Step = 0.5, Height = 200, Width = M3Slider.Grip };
                AutomationProperties.SetName(sl[i], bands[i].Replace("\n", " "));
                sl[i].Changed += x =>
                {
                    var a = new float[5];
                    for (int k = 0; k < 5; k++) a[k] = (float)sl[k].Value;
                    ctl.Set(Sid.Eq, BudsState.EqToRaw(a));
                };
                var s = new StackPanel();
                s.Children.Add(val); Put(s, sl[i], Dim.Gap); Put(s, cap, Dim.Gap);
                Grid.SetColumn(s, i); g.Children.Add(s);
                refresh.Add(() =>
                {
                    float x = BudsState.EqFromMsg(ctl.State.Msg(Sid.Eq))[n];
                    sl[n].Value = x;
                    val.Text = x == 0 ? "0" : x.ToString("+0.#;−0.#", L.Culture);
                });
            }
            Put(p, Card(g), Dim.Pad);
            refresh.Add(() => { bool on = ctl.State.Msg(Sid.Eq) != null; Ui.Enable(ready, on); Ui.Enable(g, on); });
            Put(p, Group(Toggle(Sid.VolumeEq, "volume_up", L.T("Компенсация громкости", "Volume EQ"), L.T("Богаче звук на тихой громкости", "Fuller sound at low volume"))), Dim.Pad);
            p.Children.Add(Note(L.T("Эквалайзер хранится в самих наушниках и действует на всех устройствах. Готовые варианты подобраны для этого приложения и могут отличаться от пресетов Google.",
                "The equalizer is stored in the earbuds and works with every device. These presets were made for this app and may differ from Google’s.")));
        }

        // --- Управление ---

        void Touch(StackPanel p)
        {
            p.Children.Add(Offline());
            p.Children.Add(Group(
                Toggle(Sid.GestureEnable, "touch_app", L.T("Сенсорное управление", "Touch controls"), L.T("Касания и свайпы на наушниках", "Taps and swipes on the earbuds")),
                Toggle(Sid.HeadGestures, "face", L.T("Жесты головой", "Head gestures"), L.T("Кивнуть — да, покачать — нет", "Nod for yes, shake for no"), 2, 1),
                Toggle(Sid.TapToMute, "mic_off", L.T("Микрофон касанием", "Tap to mute"), L.T("Выключает его во время звонка", "Mutes your mic during a call"))));

            p.Children.Add(Label(L.T("Касание и удержание", "Press and hold")));
            Func<bool, int> hold = left => ctl.State.Msg(Sid.GestureControl) == null ? -1 : BudsState.HoldAction(ctl.State.Msg(Sid.GestureControl), left) == 6 ? 1 : 0;
            var sides = new List<Morph>();
            foreach (bool x in new[] { true, false })
            {
                bool left = x;
                var pick = Choice(new[] { L.T("Режим звука", "Noise control"), L.T("Ассистент", "Assistant") }, 2, () => hold(left), i =>
                {
                    var m = ctl.State.Msg(Sid.GestureControl);
                    if (m == null) return;
                    int act = i == 1 ? 6 : 5;
                    ctl.Set(Sid.GestureControl, BudsState.HoldToRaw(left ? act : BudsState.HoldAction(m, true), left ? BudsState.HoldAction(m, false) : act));
                });
                pick.Width = 248;
                var row = new Row(null, left ? LeftName : RightName, null, pick);
                refresh.Add(() => Allow(row, hold(left) >= 0));
                sides.Add(row);
            }
            p.Children.Add(Group(sides.ToArray()));
            var where = Note(L.T("Ассистент отвечает на телефоне: в Windows его нет.", "The assistant answers on your phone: it isn’t available in Windows."));
            refresh.Add(() => where.Visibility = hold(true) == 1 || hold(false) == 1 ? Visibility.Visible : Visibility.Collapsed);
            p.Children.Add(where);

            var rows = new List<Morph>();
            foreach (var x in new[] { new { F = 1, M = 2 }, new { F = 4, M = 4 }, new { F = 3, M = 3 }, new { F = 2, M = 1 } })
            {
                int f = x.F;
                var mark = new M3Check();
                var row = new Row(new AncIcon(x.M, Theme.OnVariant), AncName(x.M), null, mark, () =>
                {
                    var m = ctl.State.Msg(Sid.AncLoop);
                    if (m == null) return;
                    var v = new bool[5]; int count = 0;
                    for (int k = 1; k <= 4; k++) { v[k] = m.Bool(k) ^ (k == f); if (v[k]) count++; }
                    if (count < 2) { Snack(L.T("Нужно хотя бы два режима", "Keep at least two modes")); return; }
                    ctl.Set(Sid.AncLoop, BudsState.LoopToRaw(v[1], v[2], v[3], v[4]));
                });
                row.Checked = () => mark.On;
                refresh.Add(() => { var m = ctl.State.Msg(Sid.AncLoop); mark.On = m != null && m.Bool(f); Allow(row, m != null); });
                rows.Add(row);
            }
            var label = Label(L.T("Режимы, которые переключает удержание", "Modes switched by press and hold"));
            var modes = Group(rows.ToArray());
            p.Children.Add(label); p.Children.Add(modes);
            // Если оба наушника вызывают ассистента, выбирать режимы незачем.
            refresh.Add(() => label.Visibility = modes.Visibility = hold(true) == 1 && hold(false) == 1 ? Visibility.Collapsed : Visibility.Visible);
        }

        // --- Поиск ---

        void FindPage(StackPanel p)
        {
            p.Children.Add(Offline(L.T("Сигнал недоступен", "Ringing unavailable")));
            var warn = new Row(new Symbol("warning", 24, Theme.OnPrimaryCont), L.T("Снимите наушники", "Take your earbuds out"), L.T("Сигнал очень громкий", "The sound is very loud"), null) { Background = Theme.PrimaryCont };
            warn.Title.Foreground = warn.Sub.Foreground = Theme.OnPrimaryCont;
            p.Children.Add(warn);

            Func<string, bool, Row> side = (name, left) =>
            {
                var b = Ui.Button("", false, () =>
                {
                    bool l = ctl.RingLeft, r = ctl.RingRight;
                    if (left) l = !l; else r = !r;
                    ctl.Ring(l, r);
                });
                b.Width = 128;
                AutomationProperties.SetName(b, name);
                Symbol quiet = Lead("notifications"), loud = new Symbol("notifications_active", 24, Theme.Primary);
                var icon = new Grid { Width = 24, Height = 24 };
                icon.Children.Add(quiet); icon.Children.Add(loud);
                var row = new Row(icon, name, "", b);
                refresh.Add(() =>
                {
                    bool on = left ? ctl.RingLeft : ctl.RingRight;
                    ((TextBlock)b.Child).Text = on ? L.T("Остановить", "Stop") : L.T("Позвонить", "Ring");
                    Ui.Paint(b, on);
                    row.Sub.Text = on ? L.T("Звонит", "Ringing") : L.T("Молчит", "Silent");
                    quiet.Visibility = on ? Visibility.Hidden : Visibility.Visible; loud.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                    Allow(row, ctl.Link == Link.Connected);
                });
                return row;
            };
            Put(p, Group(side(LeftName, true), side(RightName, false)), Dim.Pad);
            p.Children.Add(Note(L.T("Сигнал прекратится, когда вы коснётесь наушника или уйдёте с этой страницы.", "The sound stops when you touch the earbud or leave this page.")));
            leave = () => ctl.StopRing();
        }

        // --- Посадка ---

        void Fit(StackPanel p)
        {
            p.Children.Add(Offline(L.T("Проверка недоступна", "Check unavailable")));
            string untested = L.T("Не проверен", "Not checked"), begin = L.T("Начать проверку", "Start check");
            var g = new Grid();
            var result = new TextBlock[2];
            for (int i = 0; i < 2; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var s = new StackPanel();
                s.Children.Add(new BudView(i == 0 ? -1 : 1, 112));
                Put(s, Ui.Centered(i == 0 ? LeftName : RightName, Typo.BodySmall, Theme.OnVariant), Dim.Gap);
                s.Children.Add(result[i] = Ui.Centered(untested, Typo.TitleSmall, Theme.OnSurface));
                Grid.SetColumn(s, i); g.Children.Add(s);
            }
            p.Children.Add(Card(g));
            string intro = Ui.Glue(L.T("Наденьте оба наушника, сядьте в тихом месте и остановите музыку. Заиграет ровный басовый звук средней громкости, и наушники сами измерят, плотно ли прилегают насадки. Это займёт меньше минуты.",
                "Put both earbuds in, sit somewhere quiet, and stop your music. A steady bass sound will play at medium volume while the earbuds measure how well the eartips seal. It takes less than a minute."));
            var how = Ui.Text(intro, Typo.BodyMedium, Theme.OnVariant);
            how.Margin = new Thickness(Dim.Gap, Dim.Pad, Dim.Gap, Dim.Section);
            p.Children.Add(how);

            CancellationTokenSource run = null;
            var clock = new System.Diagnostics.Stopwatch();
            Morph start = null;
            Action check = async () =>
            {
                var seals = new Seal?[2];
                run = new CancellationTokenSource();
                result[0].Text = result[1].Text = L.T("Проверяю…", "Checking…");
                how.MinHeight = how.ActualHeight;       // текст станет короче, а кнопка под ним не должна прыгать
                Ui.Caption(start, L.T("Остановить", "Stop")); Ui.Paint(start, false);
                clock.Restart();
                Refresh();
                string then = intro;
                try
                {
                    await ctl.FitTest((left, seal) =>
                    {
                        int i = left ? 0 : 1;
                        seals[i] = seal;
                        Dispatcher.BeginInvoke(new Action(() => result[i].Text = SealName(seal)));
                    }, run.Token);
                    then = Advice(seals);
                }
                catch (OperationCanceledException) { }
                catch (FitException e) { then = e.Message; }
                catch (Exception e)
                {
                    Log.Write("Проверка посадки: " + e.Message);
                    var x = e as RpcException;
                    then = x != null && x.Status == 9 ? L.T("Сначала наденьте наушники.", "Put your earbuds in first.") : L.T("Проверка не удалась. Попробуйте ещё раз.", "The check didn’t work. Try again.");
                }
                run = null;
                for (int i = 0; i < 2; i++) if (seals[i] == null) result[i].Text = untested;
                how.Text = Ui.Glue(then);
                Ui.Caption(start, begin); Ui.Paint(start, true);
                Refresh();
            };
            Action halt = () => { if (run == null) return; run.Cancel(); Ui.Caption(start, L.T("Останавливаю…", "Stopping…")); Refresh(); };
            start = Ui.Button(begin, true, () => { if (run == null) check(); else halt(); }, true);
            refresh.Add(() =>
            {
                Ui.Enable(start, run == null ? ctl.Ready && ctl.Link == Link.Connected : !run.IsCancellationRequested);
                if (run == null) return;
                if (!ctl.Ready) clock.Restart();        // когда связь вернётся, проверка начнётся с начала
                int left = 45 - (int)clock.Elapsed.TotalSeconds / 5 * 5;
                how.Text = Ui.Glue(!ctl.Ready ? L.T("Связь с наушниками прервалась. Когда она вернётся, проверка сама начнётся заново.", "Lost the connection to the earbuds. The check will start over when it’s back.") :
                    left > 0 ? L.T("Сидите спокойно и не закрывайте это окно. Осталось не больше {0} секунд.", "Sit still and keep this window open. No more than {0} seconds left.", left) :
                    L.T("Проверка идёт дольше обычного. Не закрывайте это окно.", "This is taking longer than usual. Keep this window open."));
            });
            p.Children.Add(start);
            leave = halt;       // без окна звук был бы непонятно откуда
        }

        static string SealName(Seal s)
        {
            switch (s)
            {
                case Seal.Good: return L.T("Сидит плотно", "Good seal");
                case Seal.Loose: return L.T("Сидит неплотно", "Loose seal");
                case Seal.Noisy: return L.T("Слишком шумно", "Too noisy");
                case Seal.Unworn: return L.T("Не надет", "Not in ear");
                case Seal.InCase: return L.T("В кейсе", "In the case");
                default: return L.T("Нет результата", "No result");
            }
        }

        /// Что делать после проверки. Советуем одно, самое важное.
        static string Advice(Seal?[] s)
        {
            return s.Contains(Seal.Unworn) ? L.T("Наушник ответил, что он не в ухе. Наденьте оба наушника и проверьте ещё раз.", "An earbud says it isn’t in your ear. Put both earbuds in and check again.") :
                s.Contains(Seal.Noisy) ? L.T("Измерению помешал шум. Поправьте наушник, остановите музыку, найдите место потише и проверьте ещё раз.",
                    "Noise got in the way. Adjust the earbud, stop your music, find a quieter place, and check again.") :
                s.Contains(Seal.Loose) ? L.T("Поправьте наушник, который сидит неплотно, и проверьте ещё раз. Если не помогло, поставьте насадку другого размера.",
                    "Adjust the loose earbud and check again. If that doesn’t help, try a different eartip size.") :
                s.Contains(Seal.Unknown) ? L.T("Измерить не получилось. Поправьте наушник, посидите спокойно и проверьте ещё раз.", "Couldn’t get a measurement. Adjust the earbud, sit still, and check again.") :
                s.Contains(Seal.InCase) ? L.T("Чтобы проверить и второй наушник, достаньте его из кейса и наденьте.", "To check the other earbud too, take it out of the case and put it in.") :
                L.T("Насадки подходят: оба наушника прилегают плотно.", "Your eartips fit: both earbuds have a good seal.");
        }

        // --- Слух ---

        void Health(StackPanel p)
        {
            p.Children.Add(Offline(L.T("Данные недоступны", "Data unavailable")));
            var big = Ui.Centered("—", Typo.Display, Theme.OnSurface);
            var bar = new Gauge();
            var s = new StackPanel();
            s.Children.Add(big); s.Children.Add(Ui.Centered(L.T("недельной нормы ВОЗ", "of the WHO weekly limit"), Typo.BodyMedium, Theme.OnVariant)); Put(s, bar, Dim.Pad);
            var week = Card(s);
            week.Margin = new Thickness(0, 0, 0, Dim.Pad);
            p.Children.Add(week);
            var today = Ui.Text("—", Typo.TitleMedium, Theme.OnSurface); var live = Ui.Text("—", Typo.TitleMedium, Theme.OnSurface);
            p.Children.Add(Group(
                new Row(Lead("calendar_today"), L.T("Сегодня", "Today"), L.T("Доля дневной нормы", "Share of the daily limit"), today),
                new Row(Lead("volume_up"), L.T("Сейчас", "Right now"), L.T("Громкость в ухе", "Loudness in your ear"), live),
                Toggle(Sid.LoudWarning, "notifications", L.T("Предупреждать о громкости", "Volume notifications"), L.T("Если норма за неделю превышена", "When you pass the weekly limit"))));
            p.Children.Add(Note(L.T("Наушники сами считают звуковую нагрузку со всех устройств. Это ориентир, а не медицинское измерение.",
                "The earbuds add up sound exposure from all your devices. Treat it as a guide, not a medical measurement.")));

            Action load = async () =>
            {
                var x = await ctl.ReadExposure();
                if (x == null) return;
                big.Text = Math.Round(x.Week * 100) + "%";
                today.Text = Math.Round(x.Today * 100) + "%";
                bar.Set(x.Week);
            };
            bool asked = false;
            refresh.Add(() =>
            {
                week.Visibility = ctl.Ready ? Visibility.Visible : Visibility.Collapsed;
                if (ctl.Ready == asked) return;
                asked = ctl.Ready;
                if (!asked) { today.Text = live.Text = "—"; return; }
                // Связь появилась, может быть уже при открытой странице: запрашиваем данные и следим за громкостью.
                load();
                ctl.LiveDb(v => Dispatcher.BeginInvoke(new Action(() => live.Text = v > 0 ? L.T("{0} дБ", "{0} dB", Math.Round(v)) : L.T("Тишина", "Silence"))));
            });
            leave = () => ctl.LiveDb(null);
        }

        // --- Подключение ---

        static readonly int[] rssiSteps = { -50, -62, -74 };
        static string RssiHint(int step)
        {
            switch (step)
            {
                case 0: return L.T("Кейс у самого компьютера", "Case right by the PC");
                case 1: return L.T("Кейс на столе рядом", "Case on the desk nearby");
                case 2: return L.T("Кейс в той же комнате", "Case in the same room");
                default: return L.T("Везде, где ловит Bluetooth", "Anywhere in Bluetooth range");
            }
        }

        void LinkPage(StackPanel p)
        {
            Action run = null;
            var btn = Ui.Button("", true, () => run());
            btn.MinWidth = 112;
            var here = new Row(Lead("laptop_windows"), L.T("Этот компьютер", "This PC"), "", btn);
            p.Children.Add(here);
            refresh.Add(() =>
            {
                bool off = ctl.Link == Link.NoRadio, on = ctl.Link == Link.Connected, wait = ctl.Link == Link.Connecting || !off && !on && ctl.Arriving;
                here.Sub.Text = wait ? L.T("Подключаюсь…", "Connecting…") : StatusText(ctl);
                btn.Visibility = off || ctl.Device != null ? Visibility.Visible : Visibility.Collapsed;
                run = off ? BluetoothSettings : on ? (Action)ctl.DisconnectNow : ctl.ConnectNow;
                Ui.Caption(btn, off ? L.T("Включить", "Turn on") : on ? L.T("Отключить", "Disconnect") : L.T("Подключить", "Connect"));
                Ui.Paint(btn, !on && !ctl.KeyLost);        // при сбитом сопряжении главная кнопка — «Найти и сопрячь»
                Ui.Enable(btn, !wait);
            });

            var info = Ui.Text("", Typo.BodyMedium, Theme.OnVariant);
            string seek = L.T("Найти и сопрячь", "Find and pair");
            var pair = Ui.Button(seek, true, () => ctl.Pair(), true);
            var box = new StackPanel();
            box.Children.Add(Ui.Text(L.T("Новое сопряжение", "New pairing"), Typo.TitleMedium, Theme.OnSurface));
            Put(box, info, 4); Put(box, pair, Dim.Pad);
            var pc = Card(box);
            Put(p, pc, Dim.Pad);
            refresh.Add(() =>
            {
                bool again = ctl.Link == Link.Disconnected && ctl.KeyLost;
                pc.Visibility = ctl.Link == Link.NotPaired || ctl.IsPairing || again ? Visibility.Visible : Visibility.Collapsed;
                info.Text = Ui.Glue(!ctl.IsPairing && ctl.PairError != null ? ctl.PairError() :
                    (again ? L.T("Наушники не узнают этот компьютер. Прежнее сопряжение удалится, создадим новое.\n\n", "The earbuds don’t recognize this PC. The old pairing will be removed and a new one created.\n\n") : "") +
                    L.T("Положите оба наушника в кейс и не закрывайте крышку. Держите кнопку на задней стороне кейса 3 секунды, пока индикатор не замигает белым.",
                        "Put both earbuds in the case and leave the lid open. Press and hold the button on the back of the case for 3 seconds, until the light pulses white."));
                Ui.Caption(pair, ctl.IsPairing ? L.T("Ищу наушники…", "Looking for earbuds…") : seek);
                Ui.Enable(pair, !ctl.IsPairing);
            });

            var sample = Nav("earbuds", L.T("Посмотреть пример", "See a demo"), L.T("Как всё работает с наушниками", "How it works with earbuds"), null);
            sample.Click = () => ShowSample();
            Put(p, sample, Dim.Pad);
            refresh.Add(() => sample.Visibility = ShowSample != null && ctl.Device == null ? Visibility.Visible : Visibility.Collapsed);

            p.Children.Add(Label(L.T("Автоматически", "Automatic")));
            var auto = AppToggle("bluetooth", L.T("Подключать автоматически", "Connect automatically"), L.T("Когда наушники рядом с ПК", "When the earbuds are near the PC"), () => ctl.Config.Get("auto", true), v => ctl.Config.Set("auto", v));
            Func<int> step = () => ctl.Config.Get("near", true) ? Array.IndexOf(rssiSteps, ctl.Config.Get("rssi", -62)) : 3;
            var far = Choice(new[] { L.T("Вплотную", "Up close"), L.T("~1 метр", "~1 meter"), L.T("~3 метра", "~3 meters"), L.T("Любое", "Any") }, 4, step,
                i => { ctl.Config.Set("near", i != 3); if (i != 3) ctl.Config.Set("rssi", rssiSteps[i]); });
            var dist = new Row(Lead("sensors"), L.T("На каком расстоянии", "Connection distance"), "", null).Under(far, 0, 12);
            refresh.Add(() =>
            {
                int? r = ctl.Scanner.Rssi ?? ctl.Scanner.CaseRssi;
                dist.Visibility = ctl.Config.Get("auto", true) ? Visibility.Visible : Visibility.Collapsed;
                int i = step();
                string level = r.ToString().Replace('-', '−');
                dist.Sub.Text = ctl.Device == null ? L.T("Заработает после сопряжения", "Works once the earbuds are paired") :
                    i == 3 || i >= 0 && ctl.Link == Link.Connected ? RssiHint(i) :
                    r >= ctl.Config.Get("rssi", -62) ? L.T("Сигнал {0} дБм: достаточно близко", "Signal {0} dBm: close enough", level) :
                    r != null ? L.T("Сигнал {0} дБм: далеко", "Signal {0} dBm: too far", level) :
                    ctl.Scanner.LidClosed ? L.T("Кейс закрыт и молчит", "The case is closed and silent") : L.T("Сигнала наушников не слышно", "No signal from the earbuds");
            });
            bool login = ctl.Demo || Autostart.Enabled;
            p.Children.Add(Group(auto, dist,
                AppToggle("power_settings_new", L.T("Запускать вместе с Windows", "Start with Windows"), null, () => login, v =>
                {
                    if (ctl.Demo) { login = v; return; }
                    Autostart.Enabled = v;
                    login = Autostart.Enabled;
                    if (v && !login) WindowsSettings("startupapps", L.T("Включите автозапуск в параметрах Windows", "Turn on startup in Windows Settings"));
                }),
                AppToggle("picture_in_picture_alt", L.T("Карточка при открытии кейса", "Card when the case opens"), L.T("Показывать заряд в углу экрана", "Shows battery in the corner"), () => ctl.Config.Get("popup", true), v => ctl.Config.Set("popup", v))));
            var note = Note("");
            p.Children.Add(note);
            refresh.Add(() =>
            {
                bool lost = ctl.Device != null && ctl.Link != Link.Connected && ctl.Config.Get("near", true) && !ctl.Auto.Trusted && !ctl.Scanner.LidClosed && ctl.Scanner.Rssi == null && ctl.Scanner.CaseRssi == null;
                note.Visibility = dist.Visibility;
                note.Text = Ui.Glue(L.T("Расстояние оценивается по силе сигнала, поэтому оно примерное: стены и тело его ослабляют.", "Distance is estimated from signal strength, so it’s approximate: walls and your body weaken the signal.") +
                    (lost ? L.T(" Пока сигнала нет, приложение раз в минуту-две пробует подключиться.", " While there’s no signal, the app tries to connect every minute or two.") : ""));
            });

            var list = new List<Morph>();
            if (!ctl.Demo)
                foreach (var d in Bt.Devices())
                {
                    if (!d.Paired || !(d.IsAudio || d.LooksLikeBuds)) continue;
                    var dev = d;
                    var mark = new Symbol("check", 24, Theme.Primary);
                    var row = new Row(Lead("headphones"), d.Name, null, mark, () => { ctl.Config.Set("device", dev.Address.ToString("X12")); Refresh(); });
                    refresh.Add(() => mark.Visibility = ctl.Device != null && ctl.Device.Address == dev.Address ? Visibility.Visible : Visibility.Hidden);
                    list.Add(row);
                }
            if (list.Count > 1 || list.Count == 1 && ctl.Device == null)
            {
                p.Children.Add(Label(L.T("Какие наушники ваши", "Which earbuds are yours")));
                p.Children.Add(Group(list.ToArray()));
                p.Children.Add(Note(L.T("Выберите их здесь, если переименовали: по новому имени приложение их не узнаёт.", "If you renamed your earbuds, choose them here: the app can’t recognize them by a new name.")));
            }
        }

        // --- Прочие настройки ---

        void More(StackPanel p)
        {
            p.Children.Add(Offline());
            p.Children.Add(Group(
                Toggle(Sid.InEar, "ear_sound", L.T("Определять ношение", "In-ear detection"), L.T("Пауза, если снять наушник", "Pauses when you remove an earbud")),
                Toggle(Sid.Multipoint, "devices", L.T("Два устройства сразу", "Multipoint"), L.T("Например, ПК и телефон", "Two devices at once")),
                Toggle(Sid.TranslateAnc, "translate", L.T("Шумодав при переводе", "ANC during translation"), L.T("Для живого перевода на телефоне", "For live translation on a phone")),
                Toggle(Sid.Bedtime, "bedtime", L.T("Режим сна", "Bedtime mode"), L.T("Включается вместе с Pixel Watch", "Turns on with your Pixel Watch"))));

            p.Children.Add(Label(CaseName));
            p.Children.Add(Group(
                Toggle(Sid.CaseSounds, "volume_up", L.T("Звуки кейса", "Case sounds"), L.T("Зарядка и уровень заряда", "Charging and battery level")),
                Toggle(Sid.ReturnSound, "move_to_inbox", L.T("Звук возврата в кейс", "Return-to-case sound"), L.T("Когда наушник встал на место", "When an earbud is in place"))));

            p.Children.Add(Label(L.T("Цвет наушников", "Earbud color")));
            var g = new Grid();
            for (int i = 0; i < Skin.All.Length; i++)
            {
                var sk = Skin.All[i];
                bool on = sk == Theme.Skin;
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var dot = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(sk.Shell), BorderBrush = Theme.Outline, BorderThickness = new Thickness(1) };
                var ring = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(2), BorderBrush = on ? Theme.Primary : Brushes.Transparent, Child = dot };
                var s = new StackPanel();
                s.Children.Add(ring);
                Put(s, Ui.Centered(sk.Name, on ? Typo.LabelMedium : Typo.BodySmall, on ? Theme.OnSurface : Theme.OnVariant), 4);
                var b = new Morph { Child = s, Background = Brushes.Transparent, Rest = Dim.Over, Padding = new Thickness(0, 4, 0, 4) };
                Ui.Clickable(b, sk.Name, () => { ctl.Config.Set("skin", sk.Id); LookChanged(); });
                b.Checked = () => on;
                Grid.SetColumn(b, i); g.Children.Add(b);
            }
            p.Children.Add(Card(g));

            // Названия языков не переводятся: свой должен найти и тот, кто не понимает нынешнего.
            string[] langs = { "", "ru", "en" };
            p.Children.Add(Label(L.T("Язык", "Language")));
            p.Children.Add(Choice(new[] { L.T("Как в Windows", "System default"), "Русский", "English" }, 3, () => Array.IndexOf(langs, ctl.Config.Get("lang", "")), i => { ctl.Config.Set("lang", langs[i]); LookChanged(); }));

            if (!Sample) About(p);

            p.Children.Add(Label(L.T("Об устройстве", "About")));
            Func<int, string, Func<string>, Func<string>, Row> about = (side, name, version, serial) =>
            {
                var r = new Row(new BudView(side, 28) { Margin = new Thickness(-2, 0, 0, 0) }, name, "", null);
                refresh.Add(() =>
                {
                    lock (ctl.State)
                    {
                        string v = version(), n = serial();
                        r.Sub.Text = string.IsNullOrEmpty(v) && string.IsNullOrEmpty(n) ? L.T("Данных пока нет", "No data yet") :
                            L.T("Прошивка {0}", "Firmware {0}", string.IsNullOrEmpty(v) ? "—" : v) + (string.IsNullOrEmpty(n) ? "" : L.T(", № {0}", ", S/N {0}", n));
                    }
                });
                return r;
            };
            p.Children.Add(Group(
                Toggle(Sid.AutoOta, "system_update", L.T("Автообновление прошивки", "Automatic firmware updates"), L.T("Обновления ставит телефон", "Installed by your phone")),
                about(-1, LeftName, () => ctl.State.FwLeft, () => ctl.State.SnLeft),
                about(1, RightName, () => ctl.State.FwRight, () => ctl.State.SnRight),
                about(0, CaseName, () => ctl.State.FwCase, () => ctl.State.SnCase)));
        }

        // --- Сама программа ---

        /// Версия программы, обновление и установка.
        void About(StackPanel p)
        {
            p.Children.Add(Label(L.T("Приложение", "App")));
            if (updates == null) { p.Children.Add(new Row(Lead("system_update"), L.T("Версия {0}", "Version {0}", Setup.Version), Store.Packaged ? L.T("Обновляет Microsoft Store", "Updated by Microsoft Store") : null, null)); return; }
            var rows = new List<Morph> { UpdateRow(), AppToggle("notifications", L.T("Искать обновления", "Look for updates"), L.T("Раз в сутки, на GitHub", "Once a day, on GitHub"), () => updates.Auto, v => updates.Auto = v) };
            if (!Setup.Real.Here) rows.Add(Nav("laptop_windows", L.T("Установить на компьютер", "Install on this PC"), L.T("Сейчас запущен отдельный файл", "Running as a standalone file"), "install"));
            p.Children.Add(Group(rows.ToArray()));
        }

        /// Какая версия стоит, есть ли новее, и кнопка: проверить или обновить.
        Row UpdateRow()
        {
            var btn = Ui.Button("", true, () => { if (updates.State == Upd.Available) updates.Install(); else updates.Check(true); });
            btn.MinWidth = 112;
            var row = new Row(Lead("system_update"), "", "", btn);
            refresh.Add(() =>
            {
                var s = updates.State;
                bool have = updates.Found != null;
                row.Title.Text = L.T("Версия {0}", "Version {0}", have ? updates.Found.Version : Setup.Version);
                row.Sub.Text = updates.Error != null ? updates.Error() : s == Upd.Checking ? L.T("Проверяю…", "Checking…") : s == Upd.Installing ? L.T("Обновляю…", "Updating…") :
                    have ? L.T("Можно обновить", "Ready to install") : s == Upd.Latest ? L.T("Новее пока нет", "You’re up to date") : Checked(updates.Last);
                Ui.Caption(btn, have ? L.T("Обновить", "Update") : L.T("Проверить", "Check"));
                Ui.Paint(btn, have);
                Ui.Enable(btn, s != Upd.Checking && s != Upd.Installing);
            });
            return row;
        }

        static string Checked(DateTime? at)
        {
            if (at == null) return L.T("Ещё не проверяли", "Not checked yet");
            var t = at.Value.ToLocalTime();
            int days = (DateTime.Today - t.Date).Days;
            return days <= 0 ? L.T("Проверено сегодня", "Checked today") : days == 1 ? L.T("Проверено вчера", "Checked yesterday") : L.T("Проверено {0}", "Checked {0}", t.ToString("M", L.Culture));
        }

        void InstallPage(StackPanel p)
        {
            var box = new StackPanel();
            box.Children.Add(Ui.Text(L.T("Установить на этот компьютер?", "Install on this PC?"), Typo.TitleMedium, Theme.OnSurface));
            Put(box, Ui.Text(Ui.Glue(L.T("Программа скопирует себя в постоянную папку и появится в меню «Пуск» и в списке установленных программ, откуда её можно удалить. Скачанный файл больше не понадобится.",
                "The app will copy itself to a permanent folder and appear in the Start menu and in your list of installed apps, where you can uninstall it. You won’t need the downloaded file anymore.")), Typo.BodyMedium, Theme.OnVariant), 4);
            Put(box, Ui.Button(L.T("Установить", "Install"), true, () => { if (!install()) Snack(L.T("Не удалось установить", "Couldn’t install the app")); }, true), Dim.Pad);
            bool ask = Question == "install";
            if (ask) Put(box, Ui.Button(L.T("Не устанавливать", "Don’t install"), false, () => { ctl.Config.Set("place", "here"); Go("main"); }, true), Dim.Gap);
            p.Children.Add(Card(box));
            if (ask) p.Children.Add(Note(L.T("Без установки программа работает так же, только не удаляйте и не переносите её файл. Установить можно и потом, в настройках.",
                "The app works the same without installing, as long as you keep its file where it is. You can install it later in Settings.")));
        }

        void LoginPage(StackPanel p)
        {
            Action<bool> answer = yes =>
            {
                ctl.Config.Set("login", "told");
                if (yes) Autostart.Enabled = true;
                Go("main");
                if (yes && !Autostart.Enabled) WindowsSettings("startupapps", L.T("Включите автозапуск в параметрах Windows", "Turn on startup in Windows Settings"));
            };
            var box = new StackPanel();
            box.Children.Add(Ui.Text(L.T("Запускать вместе с Windows?", "Start with Windows?"), Typo.TitleMedium, Theme.OnSurface));
            Put(box, Ui.Text(Ui.Glue(L.T("Приложение будет ждать в трее и заметит, когда вы откроете кейс. Без автозапуска его придётся каждый раз открывать самим.",
                "The app will wait in the tray and notice when you open the case. Otherwise, you’ll need to open it yourself each time.")), Typo.BodyMedium, Theme.OnVariant), 4);
            Put(box, Ui.Button(L.T("Включить автозапуск", "Turn on startup"), true, () => answer(true), true), Dim.Pad);
            Put(box, Ui.Button(L.T("Не сейчас", "Not now"), false, () => answer(false), true), Dim.Gap);
            p.Children.Add(Card(box));
            p.Children.Add(Note(L.T("Изменить это можно в любой момент на странице «Подключение к ПК».", "You can change this anytime on the PC connection page.")));
        }
    }

    /// Содержимое карточки: кейс, два наушника и их заряд.
    public class CardView : Grid
    {
        readonly BudsArt art = new BudsArt { Height = 94, Margin = new Thickness(0, 12, 0, 4) };
        readonly Controller ctl;
        readonly TextBlock name, status;
        readonly Meter left = new Meter(17, 60), box = new Meter(17, 60), right = new Meter(17, 60);
        readonly bool lively;
        bool playing, opened, shut;
        DateTime since;
        public bool Fresh { get; private set; }     // свежий заряд уже показан

        /// lively — кейс открывается движением, после вызова Play. Иначе сразу нарисован открытым.
        public CardView(Controller c, Action close, bool lively = false)
        {
            ctl = c;
            this.lively = lively;
            Background = Brushes.Transparent;
            // Тень рисует отдельная подложка, чтобы не пересчитывать её на каждом кадре движения.
            Children.Add(new Border { Margin = new Thickness(14), CornerRadius = new CornerRadius(28), Background = Theme.Container,
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Direction = 270, Opacity = Theme.Dark ? 0.55 : 0.28 } });

            name = Ui.Text("", 16, Theme.OnSurface, true);
            name.TextAlignment = TextAlignment.Center; name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(26, 0, 26, 0);
            status = Ui.Text("", 12.5, Theme.OnVariant);
            status.TextAlignment = TextAlignment.Center; status.Margin = new Thickness(0, 2, 0, 0);
            var g = new Grid();
            var cells = new[] { left, box, right };
            for (int i = 0; i < 3; i++) { g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(cells[i], i); g.Children.Add(cells[i]); }
            var s = new StackPanel { Margin = new Thickness(32, 30, 32, 24) };
            s.Children.Add(name); s.Children.Add(status); s.Children.Add(art); s.Children.Add(g);
            Children.Add(s);

            var x = new Morph { Width = 28, Height = 28, Rest = 14, Background = Theme.ContainerHigh, Ink = Theme.OnVariant, Child = Ui.Icon("\uE711", 10, Theme.OnVariant),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 26, 26, 0) };
            Ui.Clickable(x, L.T("Закрыть", "Close"), close);
            Children.Add(x);
            Refresh();
        }

        bool told;
        /// Наушники на связи, но ещё не сказали, где они: раз кейс не слышно, значит, их уже достали.
        Pose First(Pose p) { if (!told) { told = true; if (!p.Known) { p.LeftIn = p.RightIn = false; p.Known = true; } } return p; }

        public void Play() { playing = true; Refresh(); }

        /// Кейс закрыли: опускаем крышку. Возвращает false, если закрывать нечего — наушники не в кейсе.
        public bool Shut()
        {
            var p = art.Pose;
            if (!opened || !p.LeftIn && !p.RightIn) return false;
            shut = true;
            status.Text = L.T("Кейс закрыт", "Case closed");
            p.Lid = false; p.Known = true; p.Brief = true;
            lock (ctl.State) p.Led = Pose.Shut(ctl.State);
            art.Show(p, lively);
            return true;
        }

        public void Refresh()
        {
            if (shut) return;
            bool on = ctl.Link == Link.Connected, here = on || ctl.Here || ctl.CaseOpen;
            name.Text = ctl.Name;
            status.Text = on ? L.T("Подключены", "Connected") : ctl.Link == Link.Disconnected && !here && !ctl.KeyLost ? L.T("Откройте кейс рядом с компьютером", "Open the case near your PC") : Flyout.StatusText(ctl);
            // Пока наушников нет, кейс на рисунке закрыт. Появились — крышка открывается, и дальше рисунок повторяет то, что происходит на самом деле.
            left.Visibility = box.Visibility = right.Visibility = here ? Visibility.Visible : Visibility.Hidden;
            if (!opened) art.Show(new Pose { LeftIn = true, RightIn = true, Known = true }, false);
            if (!here) return;
            bool now = !opened && (playing || !lively);
            if (now)
            {
                opened = true;
                since = DateTime.UtcNow;
            }
            if (opened) { art.Places = true; art.Show(First(Pose.Of(ctl, true)), lively, now ? 330 : 0); }     // сначала карточка выедет
            bool l, r;
            lock (ctl.State)
            {
                var st = ctl.State;
                // Пока ждём свежий заряд, прежний не показываем: в кейсе наушники заряжаются, и он уже неверен.
                bool waiting = !st.HasRuntime && ctl.Reading && (!opened || (DateTime.UtcNow - since).TotalSeconds < 8);
                l = waiting || st.Left.Level >= 0; r = waiting || st.Right.Level >= 0;
                left.Set(waiting ? -1 : st.Left.Level, st.Left.Charging, st.Left.Stale, waiting);
                right.Set(waiting ? -1 : st.Right.Level, st.Right.Charging, st.Right.Stale, waiting);
                box.Set(waiting ? -1 : st.Case.Level, st.Case.Charging, st.Case.Stale, waiting);
                Fresh = st.HasRuntime;
            }
            if (art.LeftDim == l || art.RightDim == r) { art.LeftDim = !l; art.RightDim = !r; art.InvalidateVisual(); }
        }
    }

    /// Маленькая карточка справа внизу: появляется, когда рядом открыли кейс, и уходит, когда его закрыли.
    public class ConnectCard : Window
    {
        readonly Controller ctl;
        readonly CardView view;
        readonly TranslateTransform shift = new TranslateTransform();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        DateTime until;
        bool queued, told;
        public bool Leaving { get; private set; }
        public bool Shutting { get; private set; }      // кейс закрыли, карточка досматривает это и уходит

        public ConnectCard(Controller c, Action open)
        {
            ctl = c;
            Title = L.T("Заряд наушников", "Earbud battery");
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false;
            ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.Manual;
            Cursor = Cursors.Hand;
            Win.HideFromAltTab(this, true);
            view = new CardView(c, Leave, !Theme.Still) { RenderTransform = shift };
            Content = view;
            Width = 360;
            view.Measure(new Size(Width, double.PositiveInfinity));
            Height = Math.Ceiling(view.DesiredSize.Height);
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width; Top = wa.Bottom - Height;

            MouseLeftButtonUp += (s, e) => { Close(); open(); };
            timer.Tick += (s, e) => { if (IsMouseOver) Keep(3); else if (ctl.Arriving) Keep(1.5); else if (DateTime.UtcNow >= until) Leave(); };
            ctl.Changed += Queue;
            Closed += (s, e) => { timer.Stop(); ctl.Changed -= Queue; };
            Keep(8);
            timer.Start();
            if (Theme.Still) return;
            // Карточка выезжает из-за панели задач, следом открывается кейс.
            view.Opacity = 0;
            Loaded += (s, e) =>
            {
                view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
                shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Height * 0.55, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new QuarticEase() });
                view.Play();
            };
        }

        void Queue()
        {
            if (queued) return;
            queued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                queued = false;
                view.Refresh();
                if (view.Fresh && !told) { told = true; Keep(5); }     // заряд мог прийти к самому концу показа
            }));
        }

        /// Показывать ещё не меньше стольких секунд.
        public void Keep(double seconds) { var t = DateTime.UtcNow.AddSeconds(seconds); if (t > until) until = t; }

        /// Кейс закрыли или связь пропала. Если наушники внутри, сначала показываем, как опускается крышка.
        public void Shut()
        {
            if (Leaving || Shutting) return;
            if (!view.Shut()) { Leave(); return; }
            Shutting = true;
            timer.Stop();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
            t.Tick += (s, e) => { t.Stop(); Leave(); };
            t.Start();
        }

        public void Leave()
        {
            if (Leaving) return;
            Leaving = true;
            timer.Stop();
            if (Theme.Still) { Close(); return; }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170));
            a.Completed += (s, e) => Close();
            view.BeginAnimation(OpacityProperty, a);
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(36, TimeSpan.FromMilliseconds(170)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        }
    }
}
