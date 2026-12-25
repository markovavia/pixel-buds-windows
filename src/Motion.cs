// Живой рисунок: крышка, наушники и индикатор кейса двигаются и светятся так же, как настоящие.
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PixelBuds
{
    /// Индикатор кейса. Что означает каждый сигнал, описано в справке Google: https://support.google.com/googlepixelbuds/answer/15437065
    public enum Led { Off, White, WhiteBreath, Orange, OrangeBreath, OrangeBlink }

    /// Что сейчас с кейсом: открыта ли крышка, какие наушники внутри и как горит индикатор.
    public struct Pose
    {
        public bool Lid, LeftIn, RightIn, Known;    // Known — где наушники, известно точно
        public Led Led;
        public bool Brief;                          // посветит и погаснет

        /// lid — открыта ли крышка; null — решить по сигналам кейса.
        public static Pose Of(Controller c, bool? lid = null)
        {
            var p = new Pose();
            lock (c.State)
            {
                var st = c.State;
                bool sure = c.Live && st.HasRuntime;
                // Кейс открыли, а наушники ещё не ответили: они точно внутри.
                p.LeftIn = sure ? st.LeftInCase : c.CaseOpen;
                p.RightIn = sure ? st.RightInCase : c.CaseOpen;
                p.Known = sure || c.CaseOpen || !c.Live;
                p.Lid = lid ?? (c.CaseOpen || (DateTime.UtcNow - c.MovedAt).TotalSeconds < Controller.Lifted);
                p.Led = p.Lid ? Open(st, p) : Shut(st);
                p.Brief = !p.Lid && !(sure && st.Case.Charging && !st.Case.Stale);
            }
            return p;
        }

        static bool Low(BudsState st) { return st.Case.Level >= 0 && st.Case.Level < 20; }

        /// Крышка открыта: индикатор говорит о наушниках.
        static Led Open(BudsState st, Pose p)
        {
            if (!p.LeftIn && !p.RightIn) return Led.Off;
            if (Low(st)) return Led.OrangeBlink;
            Func<bool, Cell, bool> full = (inside, x) => !inside || st.HasRuntime && !x.Charging && x.Level >= 0;
            return full(p.LeftIn, st.Left) && full(p.RightIn, st.Right) ? Led.White : Led.WhiteBreath;
        }

        /// Крышка закрыта: индикатор говорит о самом кейсе.
        public static Led Shut(BudsState st)
        {
            bool fills = st.Case.Charging && st.Case.Level < 100;
            return Low(st) ? fills ? Led.OrangeBreath : Led.Orange : fills ? Led.WhiteBreath : Led.White;
        }
    }

    /// Основа живых рисунков: хранит положение частей и плавно переводит их в новое.
    public class Motion : FrameworkElement
    {
        static DependencyProperty Part(string name, double at) { return DependencyProperty.Register(name, typeof(double), typeof(Motion), new FrameworkPropertyMetadata(at, FrameworkPropertyMetadataOptions.AffectsRender)); }
        public static readonly DependencyProperty LidProperty = Part("Lid", 0), LeftProperty = Part("Left", 1), RightProperty = Part("Right", 1), LightProperty = Part("Light", 0), BobProperty = Part("Bob", 0);

        /// Крышка: 0 — закрыта, 1 — открыта.
        public double Lid { get { return (double)GetValue(LidProperty); } set { SetValue(LidProperty, value); } }
        /// Наушник: 0 — в гнезде, 1 — снаружи.
        public double Left { get { return (double)GetValue(LeftProperty); } set { SetValue(LeftProperty, value); } }
        public double Right { get { return (double)GetValue(RightProperty); } set { SetValue(RightProperty, value); } }
        /// Яркость индикатора.
        public double Light { get { return (double)GetValue(LightProperty); } set { SetValue(LightProperty, value); } }
        /// Насколько кейс просел под вставшим на место наушником.
        protected double Bob { get { return (double)GetValue(BobProperty); } }

        public Pose Pose { get; private set; }
        bool set, dark = true;
        int turn;
        DateTime landing;           // когда наушник встанет в гнездо
        protected Color Lamp { get { return Pose.Led >= Led.Orange ? orange : Colors.White; } }
        static readonly Color orange = Color.FromRgb(0xFF, 0x8F, 0x1F);

        static readonly IEasingFunction takeOut = new Bezier(0.35, 0, 0.1, 1), putIn = new Bezier(0.4, 0, 0.3, 1), shut = new Bezier(0.4, 0, 0.6, 1), spring = new BackEase { Amplitude = 0.3 };

        public Motion() { IsVisibleChanged += (s, e) => { if (IsVisible) Glow(false, 0); else { turn++; dark = true; BeginAnimation(LightProperty, null); } }; }

        /// Показывает новое положение. lively — движением, иначе сразу. late — через сколько миллисекунд поднимать крышку.
        public void Show(Pose p, bool lively, double late = 0)
        {
            var was = Pose;
            bool first = !set;
            if (!p.Known && !first) { p.LeftIn = was.LeftIn; p.RightIn = was.RightIn; }
            set = true;
            Pose = p;
            lively &= !Theme.Still;
            double wait = lively ? Math.Max(0, (landing - DateTime.UtcNow).TotalMilliseconds) : 0;
            bool opens = p.Lid && Lid < 0.5, puts = false;
            if (first || was.Lid != p.Lid)
            {
                if (p.Lid) Go(LidProperty, 1, late, 620, spring, lively); else Go(LidProperty, 0, wait, 420, shut, lively);
            }
            Action<DependencyProperty, bool, bool, double> bud = (part, before, now, after) =>
            {
                if (!first && before == now) return;
                bool moves = lively && (double)GetValue(part) != (now ? 0 : 1);
                if (now) Go(part, 0, after, 640, putIn, lively); else Go(part, 1, (opens ? late + 300 : 0) + after, 760, takeOut, lively);
                if (now && moves) puts = true;
            };
            bud(LeftProperty, was.LeftIn, p.LeftIn, 0);
            bud(RightProperty, was.RightIn, p.RightIn, was.LeftIn != p.LeftIn ? 70 : 0);
            if (puts)
            {
                landing = DateTime.UtcNow.AddMilliseconds(660);
                var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                foreach (var k in new[] { new[] { 0.0, 0 }, new[] { 0.0, 560 }, new[] { 3.0, 650 }, new[] { -0.8, 780 }, new[] { 0.0, 880 } }) a.KeyFrames.Add(new EasingDoubleKeyFrame(k[0], At(k[1]), new SineEase { EasingMode = EasingMode.EaseInOut }));
                BeginAnimation(BobProperty, a);
            }
            if (first || puts || was.Led != p.Led || was.Brief != p.Brief) Glow(puts, lively && opens ? late + 260 : wait);
        }

        static KeyTime At(double ms) { return KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)); }

        void Go(DependencyProperty part, double to, double delay, double ms, IEasingFunction ease, bool lively)
        {
            double from = (double)GetValue(part);
            SetValue(part, to);
            if (!lively || from == to) { BeginAnimation(part, null); return; }
            var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, At(0)));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(from, At(delay)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(to, At(delay + ms), ease));
            BeginAnimation(part, a);
        }

        /// Зажигает индикатор. placed — наушник вставили: сначала короткая вспышка.
        void Glow(bool placed, double delay)
        {
            int mine = ++turn;
            bool on = Pose.Led != Led.Off;
            if (Theme.Still || !IsVisible) { BeginAnimation(LightProperty, null); Light = on && !Pose.Brief ? 1 : 0; dark = true; InvalidateVisual(); return; }
            double from = dark ? 0 : Light;
            dark = false;
            Light = 0;
            Timeline steady = Steady();
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, At(0)));
            double t = delay;
            if (placed)
            {
                t = 620;
                a.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(t - 200)));
                foreach (double v in new[] { 1.0, 0, 1, 0 }) { a.KeyFrames.Add(new LinearDoubleKeyFrame(v, At(t += 60))); a.KeyFrames.Add(new LinearDoubleKeyFrame(v, At(t += 70))); }
            }
            else a.KeyFrames.Add(new LinearDoubleKeyFrame(from, At(t)));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(on ? Pose.Led == Led.WhiteBreath || Pose.Led == Led.OrangeBreath ? Dim : 1 : 0, At(t + 180)));
            if (steady != null) a.Completed += (s, e) => { if (mine == turn) BeginAnimation(LightProperty, (AnimationTimeline)steady); };
            BeginAnimation(LightProperty, a);
            InvalidateVisual();
        }

        const double Dim = 0.1;     // нижняя точка «дыхания»

        /// Повторяющийся рисунок света. null — светит ровно или не светит.
        AnimationTimeline Steady()
        {
            AnimationTimeline a = null;
            if (Pose.Brief && Pose.Led != Led.Off)
            {
                var k = new DoubleAnimationUsingKeyFrames();
                k.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(0))); k.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(2600))); k.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(3200)));
                a = k;
            }
            else if (Pose.Led == Led.WhiteBreath || Pose.Led == Led.OrangeBreath)     // один вдох и выдох — две секунды
                a = new DoubleAnimation(Dim, 1, TimeSpan.FromSeconds(1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            else if (Pose.Led == Led.OrangeBlink)
            {
                var k = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
                foreach (var x in new[] { new[] { 1.0, 0 }, new[] { 1.0, 900 }, new[] { 0.0, 1000 }, new[] { 0.0, 1900 }, new[] { 1.0, 2000 } }) k.KeyFrames.Add(new LinearDoubleKeyFrame(x[0], At(x[1])));
                a = k;
            }
            if (a != null) Timeline.SetDesiredFrameRate(a, 30);     // свету больше не нужно, а процессору легче
            return a;
        }
    }
}
