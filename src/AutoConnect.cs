// Решает, когда подключаться самостоятельно и когда показывать карточку.
// Не обращается ни к Bluetooth, ни к часам, поэтому проверяется тестами.
using System;
using System.Collections.Generic;

namespace PixelBuds
{
    public class AutoConnect
    {
        public bool Enabled = true;
        public bool Near = true;        // только когда наушники рядом
        public int Threshold = -62;     // дБм
        public int Hits;                // сколько подключений подтвердили, что сильный сигнал — от наших наушников
        public bool Exact;              // маяк опознан по адресу

        DateTime started, nextTry, lastStrong, tried, heldUntil;
        bool held, bySignal;
        int failures;

        /// Можно ли верить расстоянию. Пока нельзя — пробуем подключаться и без сигнала,
        /// чтобы автоподключение не молчало, если наушники не шлют маяков.
        public bool Trusted { get { return Exact || Hits >= 3; } }

        public AutoConnect(DateTime now) { Restart(now); }

        /// Запуск программы или выход компьютера из сна.
        public void Restart(DateTime now)
        {
            started = nextTry = now;
            lastStrong = tried = DateTime.MinValue;
            held = bySignal = false;
            failures = 0;
        }

        /// Пользователь отключил наушники сам: не трогаем их, пока не унесут и не принесут снова.
        public void Hold(DateTime now) { held = true; heldUntil = DateTime.MaxValue; lastStrong = now; }

        public void OnDisconnected(DateTime now, bool inCase)
        {
            failures = 0;
            lastStrong = now;
            if (held) return;
            // Причина разрыва неизвестна: могли отключить в параметрах Windows. Сразу не перехватываем.
            if (Near && Trusted) { held = true; heldUntil = now.AddMinutes(10); }
            // Из кейса наушники сразу не дёргаем: они ещё выключаются и могут ответить отказом.
            else nextTry = now.AddSeconds(inCase ? 60 : 300);
        }

        /// Наушники ответили, но не приняли ключ. Повторяем скоро: так видно, сбой это или потерянное сопряжение.
        public void OnRejected(DateTime now) { nextTry = now.AddSeconds(15); }

        /// Возвращает true, если изменилось доверие к сигналу.
        public bool OnConnected(DateTime now, bool manual)
        {
            int old = Hits;
            if (bySignal && (now - tried).TotalSeconds < 20) Hits = Math.Min(5, Hits + 1);
            // Подключили вручную за компьютером, а сильного сигнала не было: значит, по нему судить нельзя.
            else if (manual && Enabled && Near && (now - started).TotalSeconds > 15 && (now - lastStrong).TotalSeconds > 20) Hits = 0;
            held = bySignal = false;
            failures = 0;
            return Hits != old;
        }

        /// Кейс только что закрыли: наушники ещё несколько секунд слышны, но уже выключаются и могут ответить отказом.
        public void Settle(DateTime now) { lastStrong = now; if (nextTry < now.AddSeconds(15)) nextTry = now.AddSeconds(15); }

        /// Кейс открыли заново: прежнее «не трогать» больше не действует.
        public void Release() { held = false; }

        /// Пользователь отключил наушники, и сами мы их пока не подключаем.
        public bool Held { get { return held; } }

        /// Вызывается каждые пару секунд, пока наушники не подключены. true — пора подключаться.
        /// asleep — наушники лежат в закрытом кейсе и не ответят.
        public bool ShouldTry(DateTime now, int? rssi, bool asleep = false)
        {
            bool strong = rssi != null && rssi >= Threshold;
            bool away = (now - lastStrong).TotalSeconds > 60;
            if (strong)
            {
                if (away) { failures = 0; nextTry = now; }      // наушники только что принесли
                lastStrong = now;
            }
            if (!Enabled) return false;
            if (held)
            {
                if (now < heldUntil && !(Near && Trusted && away)) return false;
                held = false;
            }
            if (now < nextTry || asleep) return false;
            if (Near && !strong && (Trusted || (now - started).TotalSeconds < 12)) return false;

            bySignal = Near && strong;
            tried = now;
            // В закрытом кейсе наушники не отвечают, поэтому после неудач пауза растёт.
            // Каждая попытка вслепую на 5 секунд занимает радио, поэтому через десять минут пробуем совсем редко.
            nextTry = now.AddSeconds(bySignal ? Math.Min(300, 25 << Math.Min(failures, 4)) : failures == 0 ? 60 : failures < 5 ? 120 : 600);
            failures++;
            return true;
        }
    }

    /// Рассылка Google Fast Pair (служба FE2C): за версией идут признаки, в заголовке каждого — длина и тип по 4 бита.
    public class FastPairAd
    {
        public bool FromBuds;       // рассылку ведут сами наушники, а не кейс
        public bool? LidOpen;       // крышка кейса

        /// data — данные службы без её номера.
        public static FastPairAd Parse(byte[] data)
        {
            var r = new FastPairAd();
            if (data.Length < 4 || data[0] >> 4 != 1) return r;     // режим сопряжения: только номер модели
            for (int i = 1; i < data.Length; i += 1 + (data[i] >> 4))
            {
                // Кейс Pixel Buds Pro 2 помечает рассылку: 0x19 — крышка открыта, 0x1A — закрыта.
                // В описании Google этого нет, проверено записью эфира при открытии и закрытии.
                if (data[i] == 0x19 || data[i] == 0x1A) { r.LidOpen = data[i] == 0x19; break; }
                if ((data[i] & 15) == 6) r.FromBuds = true;     // о своих подключениях сообщают только наушники
            }
            if (r.FromBuds) r.LidOpen = null;
            return r;
        }
    }

    /// Следит за крышками кейсов вокруг. Открытый кейс слышно каждую секунду-две, закрытый через несколько минут замолкает.
    public class LidWatch
    {
        class Seen { public bool Open; public DateTime At, Near; }
        readonly Dictionary<ulong, Seen> cases = new Dictionary<ulong, Seen>();
        DateTime since, quiet;
        bool guessed;

        /// Приём включили или выключили: что было с крышками в перерыве, неизвестно.
        public void Reset(DateTime now) { since = now; }

        /// Рядом открыт кейс.
        public bool Open(DateTime now)
        {
            foreach (var c in cases.Values) if (c.Open && c.Near >= since && (now - c.Near).TotalSeconds < 90) return true;
            return false;
        }

        /// Кейс рядом закрыли и с тех пор не открывали.
        public bool Closed(DateTime now)
        {
            if (Open(now)) return false;
            foreach (var c in cases.Values) if (!c.Open && c.At >= since && (now - c.At).TotalHours < 12) return true;
            return false;
        }

        /// Сигнал кейса; near — он рядом с ПК. Возвращает true, если крышку только что открыли.
        public bool Hear(DateTime now, ulong address, bool open, bool near)
        {
            Seen s;
            bool known = cases.TryGetValue(address, out s), still = false;
            if (!known && !near) return false;      // чужой кейс вдалеке
            if (!open) { guessed = false; quiet = DateTime.MinValue; }
            else if (now < quiet) return false;
            foreach (var c in cases)
            {
                // Адрес кейса время от времени меняется, поэтому открытый кейс с новым адресом — тот же самый.
                if (!c.Value.Open || known && c.Key != address) continue;
                // Закрытие мы бы услышали, если слушали без перерыва. А если перерыв был, открытый кейс отозвался бы сразу.
                if (c.Value.At >= since ? (now - c.Value.At).TotalMinutes < 30 : (now - since).TotalMinutes < 2) still = true;
            }
            if (!known)
            {
                if (cases.Count > 50) cases.Clear();
                cases[address] = s = new Seen();
            }
            if (near || !open) s.Open = open;
            if (near) s.Near = now;
            s.At = now;
            return open && near && !still;
        }

        /// Связь пропала, когда наушники лежали в кейсе: значит, его закрыли. Пару секунд ещё могут приходить старые сигналы.
        public void Shut(DateTime now)
        {
            if (guessed) return;    // прошлую догадку ничто не подтвердило: наушники мог забрать телефон при открытой крышке
            foreach (var c in cases.Values) if (c.Open) { c.Open = false; c.At = now; guessed = true; quiet = now.AddSeconds(3); }
        }
    }

    /// Решает, когда показать карточку: рядом открыли кейс или достали наушники, и они сами вызвали знакомый компьютер.
    public class Presence
    {
        public bool Here { get; private set; }      // наушники на связи с этим ПК, даже если звук ещё не подключён
        public bool Arriving { get; private set; }  // пришли сами и прямо сейчас подключают звук
        public bool Lid { get; private set; }       // рядом открыт кейс
        bool shown, sounded, doubt, called, fromCase = true;
        DateTime gone = DateTime.MinValue, since;

        /// radio — есть связь, audio — подключён звук, ours — связь вызвало приложение, inCase — наушники лежали в кейсе,
        /// lid — рядом открыт кейс, opened — его открыли только что. Возвращает true, когда пора показать карточку.
        public bool Update(DateTime now, bool radio, bool audio, bool ours, bool inCase, bool lid = false, bool opened = false)
        {
            Lid = lid;
            if (!radio && !audio)
            {
                if (Here) { gone = now; fromCase = inCase; doubt = !sounded; }
                Here = Arriving = sounded = false;
                if (!lid) shown = false;
            }
            // Одна карточка на встречу: когда из открытого кейса достанут наушники, второй не будет.
            if (opened && !audio) { shown = true; return true; }
            if (!radio && !audio) return false;
            if (!Here) { Here = true; since = now; called = !ours; }
            sounded |= audio;
            Arriving = called && !sounded && (now - since).TotalSeconds < 8;
            // Ждать звука больше секунды незачем, если наушники вызвали ПК сами. Но если связь начало приложение
            // или в прошлый раз звук так и не подключился, дожидаемся его, иначе карточка мелькала бы впустую.
            if (shown || !audio && (ours || doubt)) return false;
            shown = true;
            // Кейс открыли снова — показываем каждый раз. На краю зоны приёма связь мигает — молчим полминуты.
            return fromCase || (now - gone).TotalSeconds > 30;
        }
    }
}
