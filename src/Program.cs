// Точка входа, значок в трее, единственный экземпляр.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Pixel Buds для ПК")]
[assembly: AssemblyProduct("Pixel Buds для ПК")]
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
                if (mode == "--render") return Snapshots.Run(target);
                if (mode == "--diag") return Diag.Run(target);
            }
            bool demo = mode == "--demo", first;
            string name = demo ? "PixelBudsPC.demo" : "PixelBudsPC";
            using (var mutex = new Mutex(true, name, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".show"))
            {
                if (!first) { show.Set(); return 0; }       // уже запущено — просим открыть окно
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Сбой: " + e.ExceptionObject);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("Ошибка интерфейса: " + e.Exception); e.Handled = true; };
                tray = new Tray(app, new Controller(new Config(!demo), demo), show, mode != "--tray");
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

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public Tray(Application a, Controller c, EventWaitHandle show, bool open)
        {
            app = a; ctl = c;
            ApplySkin();
            fly = new Flyout(c);
            fly.SkinChanged = () => { ApplySkin(); fly.Build(); };
            SystemEvents.UserPreferenceChanged += (s, e) => Ui(() =>
            {
                if (Theme.SystemDark() != Theme.Dark) { ApplySkin(); fly.Build(); }
                drawn = "";
                Update();
            });

            icon.MouseUp += (s, e) =>
            {
                // Щелчок по значку сначала закрывает окно потерей фокуса — не открываем его снова.
                if (e.Button == Forms.MouseButtons.Left && (DateTime.UtcNow - fly.HiddenAt).TotalMilliseconds > 250) Open("щелчок по значку");
            };
            icon.BalloonTipClicked += (s, e) => Open("щелчок по уведомлению");
            icon.ContextMenuStrip = Menu(ctl, () => Open("меню значка"), () => { icon.Visible = false; ctl.Stop(); app.Shutdown(); });
            Update();
            icon.Visible = true;

            ctl.Changed += () => Ui(Update);
            ctl.Notice += m => Ui(() => icon.ShowBalloonTip(5000, ctl.Name, m, Forms.ToolTipIcon.None));
            ctl.Appeared += () => Ui(() => Card(false));
            ctl.Vanished += () => Ui(() => { if (card != null) card.Leave(); });

            new Thread(() => { try { while (show.WaitOne()) Ui(() => Open("повторный запуск")); } catch (ObjectDisposedException) { } }) { IsBackground = true }.Start();

            if (!ctl.Demo)
            {
                try
                {
                    // Первый запуск включает автозапуск; дальше только обновляем путь, если папку перенесли.
                    if (ctl.Config.FirstRun) { Autostart.Enabled = true; ctl.Config.Set("auto", true); }
                    else if (Autostart.Enabled) Autostart.Enabled = true;
                }
                catch (Exception e) { Log.Write("Автозапуск: " + e.Message); }
            }
            Log.Write("Запуск" + (ctl.Demo ? " (демо)" : ""));
            ctl.Start();
            // Большое окно само открывается, только пока наушники не сопряжены: без него их не подключить.
            if (open) app.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (ctl.Known) Card(true); else Open("наушники не сопряжены"); }));
        }

        void Ui(Action a) { app.Dispatcher.BeginInvoke(a); }

        void ApplySkin() { Theme.Apply(Skin.Find(ctl.Config.Get("skin", "porcelain")), Theme.SystemDark()); }

        void Open(string why)
        {
            Log.Write("Большое окно: " + why);
            if (card != null) card.Close();
            fly.ShowFlyout();
        }

        /// byUser — программу запустили вручную: показываем, что она работает, даже если карточка выключена.
        void Card(bool byUser)
        {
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
            add("Открыть", true, false, open);
            m.Items.Add(new Forms.ToolStripSeparator());
            add("Режим звука", false, false, null);
            foreach (int mode in Flyout.AncOrder)
            {
                int x = mode;
                add(Flyout.AncName(mode), ctl.Ready, ctl.Ready && ctl.State.Int(Sid.Anc) == mode, () => ctl.SetAnc(x));
            }
            m.Items.Add(new Forms.ToolStripSeparator());
            if (ctl.Link == Link.Connected) add("Отключить от ПК", true, false, ctl.DisconnectNow);
            else add("Подключить", ctl.Device != null, false, ctl.ConnectNow);
            add("Выход", true, false, exit);
        }

        // --- Значок ---

        void Update()
        {
            bool on = ctl.Link == Link.Connected;
            var st = ctl.State;
            int low = on ? st.LowestBud : -1;
            string tip = ctl.Name + "\n" + Flyout.StatusText(ctl);
            if (on && st.HasRuntime)
                lock (st)
                {
                    Func<Cell, string> f = c => c.Level < 0 ? "—" : c.Level + "%";
                    tip = "Л " + f(st.Left) + " · П " + f(st.Right) + " · Кейс " + f(st.Case) + "\nРежим: " + Flyout.AncName(st.Int(Sid.Anc));
                }
            icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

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
