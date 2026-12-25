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
        public Action SkinChanged = delegate { };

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

        void Queue()
        {
            if (queued) return;
            queued = true;
            Dispatcher.BeginInvoke(new Action(() => { queued = false; Refresh(); }));
        }

        void Refresh() { foreach (var a in refresh.ToArray()) a(); }

        /// Собирает окно заново: при запуске и когда сменились цвета.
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

        void Snack(string text)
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

        static string Above(string p) { return p == "main" ? null : p == "eq" || p == "fit" ? "sound" : "main"; }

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
                case "sound": title = "Звук"; Sound(body); break;
                case "eq": title = "Эквалайзер"; Equalizer(body); break;
                case "touch": title = "Управление"; Touch(body); break;
                case "find": title = "Найти наушники"; FindPage(body); break;
                case "fit": title = "Проверка посадки"; Fit(body); break;
                case "health": title = "Здоровье слуха"; Health(body); break;
                case "link": title = "Подключение к ПК"; LinkPage(body); break;
                case "more": title = "Настройки"; More(body); break;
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
            refresh.Add(() => { name.Text = ctl.Name; state.Text = StatusText(ctl); });
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Dim.Bar, 0, Dim.Bar, 0) };
            s.Children.Add(name); s.Children.Add(state);
            gear = RoundIcon("settings", "Настройки", () => Go("more"));
            gear.HorizontalAlignment = HorizontalAlignment.Right;
            var g = new Grid { Height = Dim.Bar };
            g.Children.Add(s); g.Children.Add(gear);
            return g;
        }

        FrameworkElement PageBar(string title, out Morph back)
        {
            back = RoundIcon("arrow_back", "Назад", () => Back());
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
                case Link.NoRadio: full = "Включить Bluetooth"; brief = "Включить"; return BluetoothSettings;
                case Link.NotPaired: full = "Сопрячь наушники"; brief = "Сопрячь"; return () => Go("link");
                case Link.Connected: return null;
            }
            if (ctl.Link == Link.Connecting || ctl.Arriving) { full = "Подключаюсь…"; return null; }
            if (ctl.KeyLost) { full = "Сопрячь заново"; brief = "Сопрячь"; return () => Go("link"); }
            full = brief = "Подключить";
            return ctl.ConnectNow;
        }

        /// Пока наушники не на связи, страница бесполезна: говорим, почему, и даём кнопку, которая это исправит.
        FrameworkElement Offline(string lost = "Настройки недоступны")
        {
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
                row.Title.Text = ctl.Link == Link.NotPaired ? "Не сопряжены" : StatusText(ctl);
                row.Sub.Text = ctl.Blocked ? "Наушники подключены, но не отвечают" : run == null ? "Обычно это занимает пару секунд" : lost;
            });
            return g;
        }

        // --- Главный экран ---

        public static readonly int[] AncOrder = { 2, 4, 3, 1 };
        public static string AncName(long? m)
        {
            switch (m) { case 1: return "Выкл."; case 2: return "Шумодав"; case 3: return "Прозрачность"; case 4: return "Адаптивный"; default: return "—"; }
        }

        public static string StatusText(Controller c)
        {
            switch (c.Link)
            {
                case Link.NoRadio: return "Bluetooth выключен";
                case Link.NotPaired: return "Не сопряжены с этим ПК";
                case Link.Connecting: return "Подключаюсь…";
                case Link.Disconnected: return c.Arriving ? "Подключаюсь…" : c.KeyLost ? "Сопряжение сбилось" : c.CaseOpen ? "Кейс открыт" : "Не подключены";
            }
            if (!c.Ready) return c.Blocked ? "Настройки недоступны" : "Читаю настройки…";
            return c.State.OtherHostPlays ? "Играет другое устройство" : "Подключены";
        }

        void Main(StackPanel p)
        {
            var g = new Grid();
            for (int i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            Battery(g, 0, -1, "Левый", () => ctl.State.Left, () => ctl.State.LeftInCase);
            Battery(g, 1, 0, "Кейс", () => ctl.State.Case, () => false);
            Battery(g, 2, 1, "Правый", () => ctl.State.Right, () => ctl.State.RightInCase);
            Put(p, g, Dim.Gap);
            Put(p, Offer(), Dim.Section);
            Put(p, Anc(), Dim.Section);
            Put(p, Group(
                Nav("graphic_eq", "Звук", "Эквалайзер, распознавание разговора", "sound"),
                Nav("touch_app", "Управление", "Касания, удержание, жесты головой", "touch"),
                Nav("location_on", "Найти наушники", "Включить громкий сигнал", "find"),
                Nav("hearing", "Здоровье слуха", "Громкость и нагрузка за неделю", "health"),
                Nav("laptop_windows", "Подключение к ПК", "Автоподключение и автозапуск", "link")), Dim.Section);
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
                ring.Set(known ? level : -1, known && charging && !stale, stale, !ctl.Live || side != 0 && ctl.Ready && level < 0);
                pct.Text = !known ? "—" : stale ? "было " + level + "%" : level + "%";
                pct.Foreground = known && !stale ? Theme.OnSurface : Theme.OnVariant;
                cap.Text = known && there && !stale ? name + " в кейсе" : name;
                string say = !known ? "Заряд неизвестен" : stale ? "Последние известные данные." + (side == 0 ? " Кейс сообщает заряд, когда в нём лежит наушник." : "") :
                    charging ? wireless ? "Заряжается без провода" : "Заряжается" : "Не заряжается";
                if (say == tip) return;
                Ui.Tip(s, tip = say);
            });
        }

        /// Действие для нынешнего состояния связи: крупная кнопка, если без него не обойтись, обычная — если оно на выбор. Когда всё в порядке, кнопки нет.
        FrameworkElement Offer()
        {
            Action run = null;
            Action click = () => { if (run != null) run(); };
            Morph need = Ui.Button("", true, click, true), may = Ui.Button("Переключить звук сюда", false, click);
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

        void BluetoothSettings()
        {
            try { System.Diagnostics.Process.Start("ms-settings:bluetooth"); }
            catch (Exception e) { Log.Write("Параметры Bluetooth: " + e.Message); Snack("Включите Bluetooth в параметрах Windows"); }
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
                t.MouseLeftButtonUp += (s, e) => ctl.SetAnc(mode);
                Grid.SetColumn(t, i); Grid.SetRow(t, 1);
                g.Children.Add(t);
                refresh.Add(() => { t.Foreground = on() ? Theme.OnSurface : Theme.OnVariant; t.FontWeight = on() ? FontWeights.SemiBold : FontWeights.Normal; });
            }
            var hint = Ui.Centered("Наденьте наушники, чтобы менять режим", Typo.BodySmall, Theme.OnVariant);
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

        static readonly string[] presetNames = { "Ровный", "Мощный бас", "Лёгкий бас", "Универсальный", "Вокал", "Чёткость" };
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
                Toggle(Sid.Conversation, "forum", "Распознавание разговора", "Пауза, когда вы говорите"),
                Nav("earbuds", "Проверка посадки", "Подходят ли насадки", "fit")));

            p.Children.Add(Label("Эквалайзер и баланс"));
            var eq = Nav("tune", "Эквалайзер", "", "eq");
            refresh.Add(() => { int i = Preset(); eq.Sub.Text = ctl.State.Msg(Sid.Eq) == null ? "Готовые варианты и свой" : i < 0 ? "Своя настройка" : presetNames[i]; });

            var bal = new M3Slider { Centered = true, Min = -100, Max = 100, Height = M3Slider.Grip };
            AutomationProperties.SetName(bal, "Баланс");
            bal.Changed += x => ctl.Set(Sid.Balance, BudsState.BalanceToRaw((int)x));
            var balance = new Row(Lead("balance"), "Баланс", "", null).Under(bal, Dim.Key - 2 * Dim.Pad, 0);
            refresh.Add(() =>
            {
                var raw = ctl.State.Int(Sid.Balance);
                int v = raw == null ? 0 : BudsState.BalanceFromRaw(raw.Value);
                bal.Value = v;
                balance.Sub.Text = v == 0 ? "По центру" : (v < 0 ? "Левый громче на " : "Правый громче на ") + Math.Abs(v) + "%";
                Allow(balance, raw != null);
            });
            p.Children.Add(Group(eq, balance, Toggle(Sid.Mono, "headphones", "Моно", "Одинаковый звук в обоих ушах")));
        }

        void Equalizer(StackPanel p)
        {
            p.Children.Add(Offline());
            var ready = Choice(presetNames, 3, Preset, i => ctl.Set(Sid.Eq, BudsState.EqToRaw(presets[i])));
            p.Children.Add(ready);

            string[] bands = { "Низкий\nбас", "Бас", "Средние", "Высокие", "Верхние\nвысокие" };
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
                    val.Text = x == 0 ? "0" : x.ToString("+0.#;−0.#");
                });
            }
            Put(p, Card(g), Dim.Pad);
            refresh.Add(() => { bool on = ctl.State.Msg(Sid.Eq) != null; Ui.Enable(ready, on); Ui.Enable(g, on); });
            Put(p, Group(Toggle(Sid.VolumeEq, "volume_up", "Компенсация громкости", "Богаче звук на тихой громкости")), Dim.Pad);
            p.Children.Add(Note("Эквалайзер хранится в самих наушниках и действует на всех устройствах. Готовые варианты подобраны для этого приложения и могут отличаться от пресетов Google."));
        }

        // --- Управление ---

        void Touch(StackPanel p)
        {
            p.Children.Add(Offline());
            p.Children.Add(Group(
                Toggle(Sid.GestureEnable, "touch_app", "Сенсорное управление", "Касания и свайпы на наушниках"),
                Toggle(Sid.HeadGestures, "face", "Жесты головой", "Кивнуть — да, покачать — нет", 2, 1),
                Toggle(Sid.TapToMute, "mic_off", "Микрофон касанием", "Выключает его во время звонка")));

            p.Children.Add(Label("Касание и удержание"));
            Func<bool, int> hold = left => ctl.State.Msg(Sid.GestureControl) == null ? -1 : BudsState.HoldAction(ctl.State.Msg(Sid.GestureControl), left) == 6 ? 1 : 0;
            var sides = new List<Morph>();
            foreach (bool x in new[] { true, false })
            {
                bool left = x;
                var pick = Choice(new[] { "Режим звука", "Ассистент" }, 2, () => hold(left), i =>
                {
                    var m = ctl.State.Msg(Sid.GestureControl);
                    if (m == null) return;
                    int act = i == 1 ? 6 : 5;
                    ctl.Set(Sid.GestureControl, BudsState.HoldToRaw(left ? act : BudsState.HoldAction(m, true), left ? BudsState.HoldAction(m, false) : act));
                });
                pick.Width = 248;
                var row = new Row(null, left ? "Левый" : "Правый", null, pick);
                refresh.Add(() => Allow(row, hold(left) >= 0));
                sides.Add(row);
            }
            p.Children.Add(Group(sides.ToArray()));
            var where = Note("Ассистент отвечает на телефоне: в Windows его нет.");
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
                    if (count < 2) { Snack("Нужно хотя бы два режима"); return; }
                    ctl.Set(Sid.AncLoop, BudsState.LoopToRaw(v[1], v[2], v[3], v[4]));
                });
                row.Checked = () => mark.On;
                refresh.Add(() => { var m = ctl.State.Msg(Sid.AncLoop); mark.On = m != null && m.Bool(f); Allow(row, m != null); });
                rows.Add(row);
            }
            var label = Label("Режимы, которые переключает удержание");
            var modes = Group(rows.ToArray());
            p.Children.Add(label); p.Children.Add(modes);
            // Если оба наушника вызывают ассистента, выбирать режимы незачем.
            refresh.Add(() => label.Visibility = modes.Visibility = hold(true) == 1 && hold(false) == 1 ? Visibility.Collapsed : Visibility.Visible);
        }

        // --- Поиск ---

        void FindPage(StackPanel p)
        {
            p.Children.Add(Offline("Сигнал недоступен"));
            var warn = new Row(new Symbol("warning", 24, Theme.OnPrimaryCont), "Снимите наушники", "Сигнал очень громкий", null) { Background = Theme.PrimaryCont };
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
                    ((TextBlock)b.Child).Text = on ? "Остановить" : "Позвонить";
                    Ui.Paint(b, on);
                    row.Sub.Text = on ? "Звонит" : "Молчит";
                    quiet.Visibility = on ? Visibility.Hidden : Visibility.Visible; loud.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                    Allow(row, ctl.Link == Link.Connected);
                });
                return row;
            };
            Put(p, Group(side("Левый", true), side("Правый", false)), Dim.Pad);
            p.Children.Add(Note("Сигнал прекратится, когда вы коснётесь наушника или уйдёте с этой страницы."));
            leave = () => ctl.StopRing();
        }

        // --- Посадка ---

        void Fit(StackPanel p)
        {
            p.Children.Add(Offline("Проверка недоступна"));
            var g = new Grid();
            var result = new TextBlock[2];
            for (int i = 0; i < 2; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var s = new StackPanel();
                s.Children.Add(new BudView(i == 0 ? -1 : 1, 112));
                Put(s, Ui.Centered(i == 0 ? "Левый" : "Правый", Typo.BodySmall, Theme.OnVariant), Dim.Gap);
                s.Children.Add(result[i] = Ui.Centered("Не проверен", Typo.TitleSmall, Theme.OnSurface));
                Grid.SetColumn(s, i); g.Children.Add(s);
            }
            p.Children.Add(Card(g));
            string intro = Ui.Glue("Наденьте оба наушника, сядьте в тихом месте и остановите музыку. Заиграет ровный басовый звук средней громкости, и наушники сами измерят, плотно ли прилегают насадки. Это займёт меньше минуты.");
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
                result[0].Text = result[1].Text = "Проверяю…";
                how.MinHeight = how.ActualHeight;       // текст станет короче, а кнопка под ним не должна прыгать
                Ui.Caption(start, "Остановить"); Ui.Paint(start, false);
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
                    then = x != null && x.Status == 9 ? "Сначала наденьте наушники." : "Проверка не удалась. Попробуйте ещё раз.";
                }
                run = null;
                for (int i = 0; i < 2; i++) if (seals[i] == null) result[i].Text = "Не проверен";
                how.Text = Ui.Glue(then);
                Ui.Caption(start, "Начать проверку"); Ui.Paint(start, true);
                Refresh();
            };
            Action halt = () => { if (run == null) return; run.Cancel(); Ui.Caption(start, "Останавливаю…"); Refresh(); };
            start = Ui.Button("Начать проверку", true, () => { if (run == null) check(); else halt(); }, true);
            refresh.Add(() =>
            {
                Ui.Enable(start, run == null ? ctl.Ready && ctl.Link == Link.Connected : !run.IsCancellationRequested);
                if (run == null) return;
                if (!ctl.Ready) clock.Restart();        // когда связь вернётся, проверка начнётся с начала
                int left = 45 - (int)clock.Elapsed.TotalSeconds / 5 * 5;
                how.Text = Ui.Glue(!ctl.Ready ? "Связь с наушниками прервалась. Когда она вернётся, проверка сама начнётся заново." :
                    left > 0 ? "Сидите спокойно и не закрывайте это окно. Осталось не больше " + left + " секунд." : "Проверка идёт дольше обычного. Не закрывайте это окно.");
            });
            p.Children.Add(start);
            leave = halt;       // без окна звук был бы непонятно откуда
        }

        static string SealName(Seal s)
        {
            switch (s)
            {
                case Seal.Good: return "Сидит плотно";
                case Seal.Loose: return "Сидит неплотно";
                case Seal.Noisy: return "Слишком шумно";
                case Seal.Unworn: return "Не надет";
                case Seal.InCase: return "В кейсе";
                default: return "Нет результата";
            }
        }

        /// Что делать после проверки. Советуем одно, самое важное.
        static string Advice(Seal?[] s)
        {
            return s.Contains(Seal.Unworn) ? "Наушник ответил, что он не в ухе. Наденьте оба наушника и проверьте ещё раз." :
                s.Contains(Seal.Noisy) ? "Измерению помешал шум. Поправьте наушник, остановите музыку, найдите место потише и проверьте ещё раз." :
                s.Contains(Seal.Loose) ? "Поправьте наушник, который сидит неплотно, и проверьте ещё раз. Если не помогло, поставьте насадку другого размера." :
                s.Contains(Seal.Unknown) ? "Измерить не получилось. Поправьте наушник, посидите спокойно и проверьте ещё раз." :
                s.Contains(Seal.InCase) ? "Чтобы проверить и второй наушник, достаньте его из кейса и наденьте." :
                "Насадки подходят: оба наушника прилегают плотно.";
        }

        // --- Слух ---

        void Health(StackPanel p)
        {
            p.Children.Add(Offline("Данные недоступны"));
            var big = Ui.Centered("—", Typo.Display, Theme.OnSurface);
            var bar = new Gauge();
            var s = new StackPanel();
            s.Children.Add(big); s.Children.Add(Ui.Centered("недельной нормы ВОЗ", Typo.BodyMedium, Theme.OnVariant)); Put(s, bar, Dim.Pad);
            var week = Card(s);
            week.Margin = new Thickness(0, 0, 0, Dim.Pad);
            p.Children.Add(week);
            var today = Ui.Text("—", Typo.TitleMedium, Theme.OnSurface); var live = Ui.Text("—", Typo.TitleMedium, Theme.OnSurface);
            p.Children.Add(Group(
                new Row(Lead("calendar_today"), "Сегодня", "Доля дневной нормы", today),
                new Row(Lead("volume_up"), "Сейчас", "Громкость в ухе", live),
                Toggle(Sid.LoudWarning, "notifications", "Предупреждать о громкости", "Если норма за неделю превышена")));
            p.Children.Add(Note("Наушники сами считают звуковую нагрузку со всех устройств. Это ориентир, а не медицинское измерение."));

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
                ctl.LiveDb(v => Dispatcher.BeginInvoke(new Action(() => live.Text = v > 0 ? Math.Round(v) + " дБ" : "Тишина")));
            });
            leave = () => ctl.LiveDb(null);
        }

        // --- Подключение ---

        static readonly int[] rssiSteps = { -50, -62, -74 };
        static readonly string[] rssiHints = { "Кейс у самого компьютера", "Кейс на столе рядом", "Кейс в той же комнате", "Везде, где ловит Bluetooth" };

        void LinkPage(StackPanel p)
        {
            Action run = null;
            var btn = Ui.Button("", true, () => run());
            btn.MinWidth = 112;
            var here = new Row(Lead("laptop_windows"), "Этот компьютер", "", btn);
            p.Children.Add(here);
            refresh.Add(() =>
            {
                bool off = ctl.Link == Link.NoRadio, on = ctl.Link == Link.Connected, wait = ctl.Link == Link.Connecting || !off && !on && ctl.Arriving;
                here.Sub.Text = wait ? "Подключаюсь…" : StatusText(ctl);
                btn.Visibility = off || ctl.Device != null ? Visibility.Visible : Visibility.Collapsed;
                run = off ? BluetoothSettings : on ? (Action)ctl.DisconnectNow : ctl.ConnectNow;
                Ui.Caption(btn, off ? "Включить" : on ? "Отключить" : "Подключить");
                Ui.Paint(btn, !on && !ctl.KeyLost);        // при сбитом сопряжении главная кнопка — «Найти и сопрячь»
                Ui.Enable(btn, !wait);
            });

            var info = Ui.Text("", Typo.BodyMedium, Theme.OnVariant);
            var pair = Ui.Button("Найти и сопрячь", true, () => ctl.Pair(), true);
            var box = new StackPanel();
            box.Children.Add(Ui.Text("Новое сопряжение", Typo.TitleMedium, Theme.OnSurface));
            Put(box, info, 4); Put(box, pair, Dim.Pad);
            var pc = Card(box);
            Put(p, pc, Dim.Pad);
            refresh.Add(() =>
            {
                bool again = ctl.Link == Link.Disconnected && ctl.KeyLost;
                pc.Visibility = ctl.Link == Link.NotPaired || ctl.IsPairing || again ? Visibility.Visible : Visibility.Collapsed;
                info.Text = Ui.Glue(!ctl.IsPairing && ctl.PairError != null ? ctl.PairError :
                    (again ? "Наушники не узнают этот компьютер. Прежнее сопряжение удалится, создадим новое.\n\n" : "") +
                    "Положите оба наушника в кейс и не закрывайте крышку. Держите кнопку на задней стороне кейса 3 секунды, пока индикатор не замигает белым.");
                Ui.Caption(pair, ctl.IsPairing ? "Ищу наушники…" : "Найти и сопрячь");
                Ui.Enable(pair, !ctl.IsPairing);
            });

            p.Children.Add(Label("Автоматически"));
            var auto = AppToggle("bluetooth", "Подключать автоматически", "Когда наушники рядом с ПК", () => ctl.Config.Get("auto", true), v => ctl.Config.Set("auto", v));
            Func<int> step = () => ctl.Config.Get("near", true) ? Array.IndexOf(rssiSteps, ctl.Config.Get("rssi", -62)) : 3;
            var far = Choice(new[] { "Вплотную", "~1 метр", "~3 метра", "Любое" }, 4, step,
                i => { ctl.Config.Set("near", i != 3); if (i != 3) ctl.Config.Set("rssi", rssiSteps[i]); });
            var dist = new Row(Lead("sensors"), "На каком расстоянии", "", null).Under(far, 0, 12);
            refresh.Add(() =>
            {
                int? r = ctl.Scanner.Rssi ?? ctl.Scanner.CaseRssi;
                dist.Visibility = ctl.Config.Get("auto", true) ? Visibility.Visible : Visibility.Collapsed;
                int i = step();
                dist.Sub.Text = ctl.Device == null ? "Заработает после сопряжения" :
                    i == 3 || i >= 0 && ctl.Link == Link.Connected ? rssiHints[i] :
                    r != null ? "Сигнал " + r.ToString().Replace('-', '−') + " дБм: " + (r >= ctl.Config.Get("rssi", -62) ? "достаточно близко" : "далеко") :
                    ctl.Scanner.LidClosed ? "Кейс закрыт и молчит" : "Сигнала наушников не слышно";
            });
            p.Children.Add(Group(auto, dist,
                AppToggle("power_settings_new", "Запускать вместе с Windows", null, () => Autostart.Enabled, v => { if (!ctl.Demo) Autostart.Enabled = v; }),
                AppToggle("picture_in_picture_alt", "Карточка при открытии кейса", "Показывать заряд в углу экрана", () => ctl.Config.Get("popup", true), v => ctl.Config.Set("popup", v))));
            var note = Note("");
            p.Children.Add(note);
            refresh.Add(() =>
            {
                bool lost = ctl.Device != null && ctl.Link != Link.Connected && ctl.Config.Get("near", true) && !ctl.Auto.Trusted && !ctl.Scanner.LidClosed && ctl.Scanner.Rssi == null && ctl.Scanner.CaseRssi == null;
                note.Visibility = dist.Visibility;
                note.Text = Ui.Glue("Расстояние оценивается по силе сигнала, поэтому оно примерное: стены и тело его ослабляют." +
                    (lost ? " Пока сигнала нет, приложение раз в минуту-две пробует подключиться." : ""));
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
                p.Children.Add(Label("Какие наушники ваши"));
                p.Children.Add(Group(list.ToArray()));
                p.Children.Add(Note("Выберите их здесь, если переименовали: по новому имени приложение их не узнаёт."));
            }
        }

        // --- Прочие настройки ---

        void More(StackPanel p)
        {
            p.Children.Add(Offline());
            p.Children.Add(Group(
                Toggle(Sid.InEar, "ear_sound", "Определять ношение", "Пауза, если снять наушник"),
                Toggle(Sid.Multipoint, "devices", "Два устройства сразу", "Например, ПК и телефон"),
                Toggle(Sid.TranslateAnc, "translate", "Шумодав при переводе", "Для живого перевода на телефоне"),
                Toggle(Sid.Bedtime, "bedtime", "Режим сна", "Включается вместе с Pixel Watch")));

            p.Children.Add(Label("Кейс"));
            p.Children.Add(Group(
                Toggle(Sid.CaseSounds, "volume_up", "Звуки кейса", "Зарядка и уровень заряда"),
                Toggle(Sid.ReturnSound, "move_to_inbox", "Звук возврата в кейс", "Когда наушник встал на место")));

            p.Children.Add(Label("Цвет наушников"));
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
                Ui.Clickable(b, sk.Name, () => { ctl.Config.Set("skin", sk.Id); SkinChanged(); });
                b.Checked = () => on;
                Grid.SetColumn(b, i); g.Children.Add(b);
            }
            p.Children.Add(Card(g));

            p.Children.Add(Label("Об устройстве"));
            Func<int, string, Func<string>, Func<string>, Row> about = (side, name, version, serial) =>
            {
                var r = new Row(new BudView(side, 28) { Margin = new Thickness(-2, 0, 0, 0) }, name, "", null);
                refresh.Add(() =>
                {
                    lock (ctl.State)
                    {
                        string v = version(), n = serial();
                        r.Sub.Text = string.IsNullOrEmpty(v) && string.IsNullOrEmpty(n) ? "Данных пока нет" : "Прошивка " + (string.IsNullOrEmpty(v) ? "—" : v) + (string.IsNullOrEmpty(n) ? "" : ", № " + n);
                    }
                });
                return r;
            };
            p.Children.Add(Group(
                Toggle(Sid.AutoOta, "system_update", "Автообновление прошивки", "Обновления ставит телефон"),
                about(-1, "Левый", () => ctl.State.FwLeft, () => ctl.State.SnLeft),
                about(1, "Правый", () => ctl.State.FwRight, () => ctl.State.SnRight),
                about(0, "Кейс", () => ctl.State.FwCase, () => ctl.State.SnCase)));
        }
    }

    /// Содержимое карточки: кейс, два наушника и их заряд.
    public class CardView : Grid
    {
        readonly BudsArt art = new BudsArt { Height = 94, Margin = new Thickness(0, 12, 0, 4), Open = 0 };
        readonly Controller ctl;
        readonly TextBlock name, status;
        readonly Meter left = new Meter(17, 60), box = new Meter(17, 60), right = new Meter(17, 60);
        readonly bool lively;
        bool playing, opened;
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
            Ui.Clickable(x, "Закрыть", close);
            Children.Add(x);
            Refresh();
        }

        public void Play() { playing = true; Refresh(); }

        public void Refresh()
        {
            bool on = ctl.Link == Link.Connected, here = on || ctl.Here || ctl.CaseOpen;
            name.Text = ctl.Name;
            status.Text = on ? "Подключены" : ctl.Link == Link.Disconnected && !here && !ctl.KeyLost ? "Откройте кейс рядом с компьютером" : Flyout.StatusText(ctl);
            // Пока наушников нет, кейс на рисунке закрыт. Появились — крышка открывается, наушники расходятся по сторонам.
            left.Visibility = box.Visibility = right.Visibility = here ? Visibility.Visible : Visibility.Hidden;
            if (!here) return;
            if (!opened && (playing || !lively))
            {
                opened = true;
                since = DateTime.UtcNow;
                if (lively) art.BeginAnimation(BudsArt.OpenProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1050)) { BeginTime = TimeSpan.FromMilliseconds(180) });
                else art.Open = 1;
            }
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

        public ConnectCard(Controller c, Action open)
        {
            ctl = c;
            Title = "Заряд наушников";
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
