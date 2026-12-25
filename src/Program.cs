// Точка входа, значок в трее, единственный экземпляр.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace PixelBuds
{
    public static class Program
    {
        static Tray tray;

        [STAThread]
        public static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "", target = args.Length > 1 ? args[1] : "";
            if (target != "")
            {
                int part;
                if (mode == "--selftest") return SelfTest.Run(target, args.Length > 2 && int.TryParse(args[2], out part) ? part : 0);
                if (mode == "--render") return Snapshots.Run(target, args.Length > 2 ? args[2] : "ru");
                if (mode == "--logos") return Snapshots.Logos(target);
                if (mode == "--diag") return Diag.Run(target);
            }
            if (mode == "--uninstall") return Setup.Real.Uninstall(target == "--quiet");
            string say = "";        // что сказать после установки или обновления
            if (mode == "--after") { Setup.After(target); say = args.Length > 2 ? args[2] : ""; }
            else if (mode == "" && !Store.Packaged && Setup.Real.TakeOver()) return 0;
            bool demo = mode == "--demo", quiet = mode == "--tray" || Store.Packaged && Store.AtLogon(), first;      // quiet — запустила Windows, а не человек
            string name = Setup.Single + (demo ? ".demo" : "");
            using (var mutex = new Mutex(true, name, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".show"))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".quit"))
            {
                if (!first) { if (!quiet) show.Set(); return 0; }       // уже запущено — просим открыть окно
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Сбой: " + e.ExceptionObject);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("Ошибка интерфейса: " + e.Exception); e.Handled = true; };
                tray = new Tray(app, new Controller(new Config(!demo), demo), show, quit, !quiet, say);
                app.Run();
                GC.KeepAlive(mutex);
                return 0;
            }
        }
    }

    public class Tray
    {
        readonly Application app;
        readonly Controller ctl;
        readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
        readonly Flyout fly;
        Icon current;
        string drawn = "";
        ConnectCard card;
        readonly Updater updates;       // null — обновляет магазин или это демо
        readonly DispatcherTimer daily = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public Tray(Application a, Controller c, EventWaitHandle show, EventWaitHandle quit, bool open, string say)
        {
            app = a; ctl = c;
            ApplyLook(ctl.Config);
            fly = new Flyout(c) { ShowSample = Sample };
            fly.LookChanged = () => { ApplyLook(ctl.Config); fly.Build(); Update(); };
            SystemEvents.UserPreferenceChanged += (s, e) => Ui(() =>
            {
                if (Theme.SystemDark() != Theme.Dark) { ApplyLook(ctl.Config); fly.Build(); }
                drawn = "";
                Update();
            });

            icon.MouseUp += (s, e) =>
            {
                // Щелчок по значку сначала закрывает окно потерей фокуса — не открываем его снова.
                if (e.Button == Forms.MouseButtons.Left && (DateTime.UtcNow - fly.HiddenAt).TotalMilliseconds > 250) Open("щелчок по значку");
            };
            icon.BalloonTipClicked += (s, e) => Open("щелчок по уведомлению");
            icon.ContextMenuStrip = Menu(ctl, () => Open("меню значка"), Exit);
            Update();
            icon.Visible = true;

            ctl.Changed += () => Ui(Update);
            ctl.Notice += m => Ui(() => icon.ShowBalloonTip(5000, ctl.Name, m, Forms.ToolTipIcon.None));
            ctl.Appeared += () => Ui(() => Card(false));
            ctl.Moved += () => Ui(() => Card(false));
            ctl.Vanished += () => Ui(() => { if (card != null) card.Shut(); });

            new Thread(() =>
            {
                try { while (WaitHandle.WaitAny(new WaitHandle[] { show, quit }) == 0) Ui(() => Open("повторный запуск")); }
                catch (ObjectDisposedException) { return; }
                Ui(Exit);       // нас меняют на другую версию или удаляют
            }) { IsBackground = true }.Start();

            if (!ctl.Demo)
            {
                try
                {
                    // Первый запуск включает автозапуск; дальше только обновляем путь, если папку перенесли.
                    // Магазин разрешает менять параметры Windows только с согласия (правило 10.2.8), поэтому там сначала спрашиваем.
                    if (ctl.Config.FirstRun)
                    {
                        ctl.Config.Set("auto", true);
                        if (Store.Packaged) ctl.Config.Set("login", "ask"); else Autostart.Enabled = true;
                        if (!Store.Packaged && !Setup.Real.Here) ctl.Config.Set("place", "ask");
                    }
                    else if (!Store.Packaged && Autostart.Enabled) Autostart.Enabled = true;
                }
                catch (Exception e) { Log.Write("Автозапуск: " + e.Message); }
            }
            if (!ctl.Demo && !Store.Packaged)
            {
                try
                {
                    System.IO.File.Delete(Setup.Me + ".old");       // прежняя версия после обновления
                    if (Setup.Real.Here) Setup.Real.Register();
                }
                catch (Exception e) { Log.Write("После обновления: " + e.Message); }
                updates = new Updater(ctl.Config) { Apply = Replace };
                updates.News += v => Ui(() => icon.ShowBalloonTip(5000, Setup.Name, L.T("Вышла версия {0}. Обновить программу можно в её окне.", "Version {0} is out. Open the app to update.", v), Forms.ToolTipIcon.None));
                // Не на ходу: сначала наушники. Дальше раз в десять минут смотрим на часы, а в сеть ходим раз в сутки.
                daily.Tick += (s, e) => { daily.Interval = TimeSpan.FromMinutes(10); if (updates.Due(DateTime.UtcNow)) updates.Check(false); };
                daily.Start();
                fly.Attach(updates, Install);
            }
            Log.Write("Запуск" + (ctl.Demo ? " (демо)" : ", версия " + Setup.Version));
            ctl.Start();
            // Большое окно само открывается, только пока наушники не сопряжены: без него их не подключить.
            if (open) app.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (say != "") { Open("после установки"); fly.Snack(say == "updated" ? L.T("Программа обновлена до версии {0}", "Updated to version {0}", Setup.Version) : L.T("Установлено. Программа есть в меню «Пуск»", "Installed. You’ll find the app in the Start menu")); }
                else if (fly.Question != null) Open("первый запуск");
                else if (ctl.Known) Card(true);
                else Open("наушники не сопряжены");
            }));
        }

        void Exit() { icon.Visible = false; ctl.Stop(); app.Shutdown(); }

        /// Ставит эту копию в постоянную папку и уступает ей место. Возвращает false, если не вышло.
        bool Install()
        {
            try { Setup.Real.Install(Setup.Me); Setup.Restart(Setup.Real.Exe, "installed"); }
            catch (Exception e) { Log.Write("Установка: " + e); return false; }
            Log.Write("Установка: готово");
            Exit();
            return true;
        }

        /// Новая версия скачана: меняем файл, запускаем его и закрываемся.
        void Replace(byte[] data, Release to)
        {
            Updater.Swap(Setup.Me, data, to.Version, () => Setup.Restart(Setup.Me, "updated"));
            Ui(Exit);
        }

        void Ui(Action a) { app.Dispatcher.BeginInvoke(a); }

        /// Язык и цвета из настроек.
        static void ApplyLook(Config c) { L.Use(c.Get("lang", "")); Theme.Apply(Skin.Find(c.Get("skin", "porcelain")), Theme.SystemDark()); }

        void Open(string why)
        {
            Log.Write("Большое окно: " + why);
            if (card != null) card.Close();
            fly.ShowFlyout();
        }

        /// Такое же окно с ненастоящими наушниками: как всё работает, видно и без них. Закрыли окно — пример закончился.
        void Sample()
        {
            Log.Write("Пример: открыт, дальше записи о ненастоящих наушниках");
            var cfg = new Config(false);
            foreach (string k in new[] { "lang", "skin" }) cfg.Set(k, ctl.Config.Get(k, ""));
            var c = new Controller(cfg, true);
            var f = new Flyout(c) { Sample = true };
            f.LookChanged = () => { ApplyLook(cfg); f.Build(); };
            f.IsVisibleChanged += (s, e) =>
            {
                if (f.IsVisible) return;
                ApplyLook(ctl.Config); fly.Build();
                Ui(f.Close);
                Task.Run(() => { c.Stop(); Log.Write("Пример: закрыт"); });
            };
            c.Start();
            f.ShowFlyout();
        }

        /// byUser — программу запустили вручную: показываем, что она работает, даже если карточка выключена.
        void Card(bool byUser)
        {
            if (card != null && card.Shutting) card.Close();
            if (card != null && !card.Leaving) { card.Keep(8); return; }
            string no = fly.IsVisible ? "открыто окно" : byUser ? null : !ctl.Config.Get("popup", true) ? "выключена в настройках" : Win.Busy() ? "игра или презентация на весь экран" : null;
            if (no != null) { Log.Write("Карточка не показана: " + no); return; }
            var c = card = new ConnectCard(ctl, () => Open("щелчок по карточке"));
            c.Closed += (s, e) => { if (card == c) card = null; };
            c.Show();
            Log.Write("Карточка показана");
        }

        // --- Меню ---

        public static Forms.ContextMenuStrip Menu(Controller ctl, Action open, Action exit)
        {
            var m = new Forms.ContextMenuStrip { Renderer = new MenuLook(), Font = new Font("Segoe UI", 10f), Padding = new Forms.Padding(0, 6, 0, 6) };
            m.HandleCreated += (s, e) => { int round = 2; DwmSetWindowAttribute(m.Handle, 33, ref round, 4); };
            m.Opening += (s, e) => { Fill(m, ctl, open, exit); e.Cancel = false; };
            return m;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        public static void Fill(Forms.ContextMenuStrip m, Controller ctl, Action open, Action exit)
        {
            m.Items.Clear();
            Action<string, bool, bool, Action> add = (text, enabled, on, click) =>
            {
                var i = new Forms.ToolStripMenuItem(text) { Enabled = enabled, Checked = on, Padding = new Forms.Padding(4, 5, 4, 5) };
                if (click != null) i.Click += (s, e) => click();
                m.Items.Add(i);
            };
            add(L.T("Открыть", "Open"), true, false, open);
            m.Items.Add(new Forms.ToolStripSeparator());
            add(L.T("Режим звука", "Noise control"), false, false, null);
            foreach (int mode in Flyout.AncOrder)
            {
                int x = mode;
                add(Flyout.AncName(mode), ctl.Ready, ctl.Ready && ctl.State.Int(Sid.Anc) == mode, () => ctl.SetAnc(x));
            }
            m.Items.Add(new Forms.ToolStripSeparator());
            if (ctl.Link == Link.Connected) add(L.T("Отключить от ПК", "Disconnect from PC"), true, false, ctl.DisconnectNow);
            else add(L.T("Подключить", "Connect"), ctl.Device != null, false, ctl.ConnectNow);
            add(L.T("Выход", "Exit"), true, false, exit);
        }

        // --- Значок ---

        void Update()
        {
            bool on = ctl.Link == Link.Connected;
            var st = ctl.State;
            int low = on ? st.LowestBud : -1;
            string tip = Tip(ctl);
            icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;       // длиннее Windows не принимает

            object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1);
            bool dark = light is int && (int)light == 0;
            string key = low + ":" + dark;
            if (key == drawn) return;
            drawn = key;
            using (var bmp = Draw(low, dark, Math.Max(16, Forms.SystemInformation.SmallIconSize.Width)))
            {
                var old = current;
                current = Icon.FromHandle(bmp.GetHicon());
                icon.Icon = current;
                if (old != null) { DestroyIcon(old.Handle); old.Dispose(); }
            }
        }

        /// Подсказка значка: заряд и режим, а без связи — что с наушниками.
        public static string Tip(Controller ctl)
        {
            var st = ctl.State;
            if (ctl.Link != Link.Connected || !st.HasRuntime) return ctl.Name + "\n" + Flyout.StatusText(ctl);
            lock (st)
            {
                Func<Cell, string> f = c => c.Level < 0 ? "—" : c.Level + "%";
                return L.T("Л {0} · П {1} · Кейс {2}\nРежим: {3}", "L {0} · R {1} · Case {2}\nMode: {3}", f(st.Left), f(st.Right), f(st.Case), Flyout.AncName(st.Int(Sid.Anc)));
            }
        }

        /// Наушник внутри кольца заряда. Без подключения — бледный.
        public static Bitmap Draw(int level, bool darkBar, int px)
        {
            var b = new Bitmap(px, px);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(px / 32f, px / 32f);
                var fg = darkBar ? Color.White : Color.FromArgb(28, 28, 28);
                var dim = Color.FromArgb(level < 0 ? 120 : 70, fg);
                using (var p = new Pen(dim, 3.4f)) g.DrawEllipse(p, 2.2f, 2.2f, 27.6f, 27.6f);
                if (level >= 0)
                    using (var p = new Pen(level <= 20 ? Color.FromArgb(255, 105, 97) : fg, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(p, 2.2f, 2.2f, 27.6f, 27.6f, -90, Math.Max(8, level * 3.6f));
                using (var br = new SolidBrush(level < 0 ? dim : fg))
                using (var bud = new GraphicsPath { FillMode = FillMode.Winding })
                {
                    bud.AddEllipse(8.5f, 8, 12.5f, 12.5f);
                    using (var tip = new GraphicsPath())
                    using (var t = new Matrix())
                    {
                        tip.AddEllipse(-4.6f, -3.6f, 9.2f, 7.2f);
                        t.Translate(20.2f, 19.6f); t.Rotate(40);
                        tip.Transform(t);
                        bud.AddPath(tip, false);
                    }
                    g.FillPath(br, bud);
                }
            }
            return b;
        }
    }

    /// Меню трея в цветах приложения.
    class MenuLook : Forms.ToolStripProfessionalRenderer
    {
        static Color C(System.Windows.Media.Brush b)
        {
            var c = ((System.Windows.Media.SolidColorBrush)b).Color;
            return Color.FromArgb(c.R, c.G, c.B);
        }

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) { e.Graphics.Clear(C(Theme.Container)); }
        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e) { }
        protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new Rectangle(6, 1, e.Item.Width - 13, e.Item.Height - 3);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new GraphicsPath())
            using (var br = new SolidBrush(C(Theme.SecondaryCont)))
            {
                const int d = 18;
                p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                e.Graphics.FillPath(br, p);
            }
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = C(e.Item.Enabled ? Theme.OnSurface : Theme.Outline);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f, k = r.Height / 16f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(C(Theme.Primary), 2 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                e.Graphics.DrawLines(p, new[] { new PointF(x - 5 * k, y), new PointF(x - 1.5f * k, y + 3.5f * k), new PointF(x + 5 * k, y - 3.5f * k) });
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(C(Theme.ContainerHigh))) e.Graphics.DrawLine(p, 14, e.Item.Height / 2, e.Item.Width - 14, e.Item.Height / 2);
        }
    }
}
