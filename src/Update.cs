// Обновление версии с GitHub. Раз в сутки программа смотрит, какой выпуск последний, а ставит его только по кнопке.
// Версию из Microsoft Store обновляет магазин: она в интернет не выходит.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PixelBuds
{
    public enum Upd { Idle, Checking, Latest, Available, Installing }

    /// Выпуск на GitHub: номер, адрес файла и его SHA-256.
    public class Release
    {
        public Version Version;
        public string Url, Sha;

        /// Разбирает ответ GitHub. null — в выпуске нет нашего файла, и предлагать нечего.
        public static Release Parse(string json)
        {
            var d = new JavaScriptSerializer { MaxJsonLength = 4 << 20 }.DeserializeObject(json) as Dictionary<string, object>;
            Version v;
            if (d == null || !d.ContainsKey("tag_name") || !Version.TryParse(Convert.ToString(d["tag_name"]).TrimStart('v'), out v)) return null;
            var files = d.ContainsKey("assets") ? d["assets"] as object[] : null;
            if (files == null) return null;
            foreach (var a in files.OfType<Dictionary<string, object>>())
            {
                object name, url, digest;
                if (!a.TryGetValue("name", out name) || (name as string) != "PixelBuds.exe") continue;
                a.TryGetValue("browser_download_url", out url); a.TryGetValue("digest", out digest);
                string sha = digest as string ?? "";
                if (!(url is string) || !sha.StartsWith("sha256:")) return null;       // без контрольной суммы файл не проверить
                return new Release { Version = Setup.Three(v), Url = (string)url, Sha = sha.Substring(7).ToLowerInvariant() };
            }
            return null;
        }
    }

    public class Updater
    {
        public const string Repo = "markovavia/pixel-buds-windows";

        readonly Config cfg;
        readonly Func<string, byte[]> get;
        readonly Version mine;
        DateTime retry;

        public Upd State { get; private set; }
        public Release Found { get; private set; }
        public Func<string> Error { get; private set; }     // текст на том языке, который выбран сейчас
        public event Action Changed = delegate { };
        /// Нашли новую версию сами, без кнопки, и ещё не говорили о ней.
        public event Action<Version> News = delegate { };
        /// Новый файл на месте: пора запустить его и закрыться.
        public Action<byte[], Release> Apply = delegate { };

        public Updater(Config cfg, Func<string, byte[]> get = null, Version mine = null) { this.cfg = cfg; this.get = get ?? Get; this.mine = mine ?? Setup.Version; }

        public bool Auto { get { return cfg.Get("update", true); } set { cfg.Set("update", value); } }

        /// Когда проверяли в последний раз. null — ещё ни разу.
        public DateTime? Last
        {
            get
            {
                long t;
                return long.TryParse(cfg.Get("updateAt", ""), out t) && t > 0 && t < DateTime.MaxValue.Ticks ? new DateTime(t, DateTimeKind.Utc) : (DateTime?)null;
            }
        }

        /// Пора проверить самим. Если часы перевели назад, прошлая проверка окажется в будущем: тогда тоже пора.
        public bool Due(DateTime now)
        {
            if (!Auto || State == Upd.Checking || State == Upd.Installing || now < retry) return false;
            var last = Last;
            return last == null || now - last.Value >= TimeSpan.FromDays(1) || last.Value > now;
        }

        public Task Check(bool byUser)
        {
            if (State == Upd.Checking || State == Upd.Installing) return Task.FromResult(0);
            var before = State;
            Set(Upd.Checking, null);
            return Task.Run(() =>
            {
                try
                {
                    var r = Ask();
                    cfg.Set("updateAt", DateTime.UtcNow.Ticks);
                    bool newer = r != null && r.Version > mine;
                    Found = newer ? r : null;
                    Log.Write("Обновления: " + (newer ? "есть версия " + r.Version : "новых версий нет"));
                    Set(newer ? Upd.Available : Upd.Latest, null);
                    if (!newer || byUser || cfg.Get("updateTold", "") == r.Version.ToString()) return;
                    cfg.Set("updateTold", r.Version);
                    News(r.Version);
                }
                catch (Exception e)
                {
                    Log.Write("Обновления: " + e.Message);
                    retry = DateTime.UtcNow.AddHours(1);
                    Set(before == Upd.Available ? before : Upd.Idle, byUser ? () => L.T("Не удалось проверить. Есть ли интернет?", "Couldn’t check. Are you online?") : (Func<string>)null);
                }
            });
        }

        Release Ask()
        {
            try { return Release.Parse(Encoding.UTF8.GetString(get(Source))); }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;      // выпусков ещё не было
                throw;
            }
        }

        public Task Install()
        {
            if (State != Upd.Available) return Task.FromResult(0);
            Set(Upd.Installing, null);
            return Task.Run(() =>
            {
                try
                {
                    var b = get(Found.Url);
                    string sha;
                    using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
                    if (sha != Found.Sha) throw new InvalidDataException("контрольная сумма не совпала");
                    Log.Write("Обновления: ставлю версию " + Found.Version);
                    Apply(b, Found);
                }
                catch (UnauthorizedAccessException e) { Failed(e, () => L.T("В папку программы нельзя записать", "Can’t write to the app’s folder")); }
                catch (Exception e) { Failed(e, () => L.T("Не удалось обновить. Попробуйте ещё раз", "Couldn’t update. Try again")); }
            });
        }

        void Failed(Exception e, Func<string> say) { Log.Write("Обновления: " + e.Message); Set(Upd.Available, say); }

        void Set(Upd s, Func<string> error) { State = s; Error = error; Changed(); }

        /// Ставит новый файл на место старого. Работающий файл переименовать можно, поэтому закрываться заранее не нужно. run запускает новый; если не вышло, возвращается прежний.
        public static void Swap(string exe, byte[] data, Version expect, Action run)
        {
            string fresh = exe + ".new", old = exe + ".old";
            File.WriteAllBytes(fresh, data);
            try
            {
                if (Setup.Of(fresh) != expect) throw new InvalidDataException("в файле другая версия");
                File.Delete(old);
                File.Move(exe, old);
            }
            catch { File.Delete(fresh); throw; }
            try { File.Move(fresh, exe); run(); }
            catch { File.Delete(exe); File.Move(old, exe); File.Delete(fresh); throw; }
        }

        // --- Сеть ---

        /// Где узнавать о выпусках. Проверки подставляют свой адрес, но только на этом же компьютере.
        static string Source
        {
            get
            {
                Uri u;
                string test = Environment.GetEnvironmentVariable("PIXELBUDS_UPDATES");
                return test != null && Uri.TryCreate(test, UriKind.Absolute, out u) && u.IsLoopback ? test : "https://api.github.com/repos/" + Repo + "/releases/latest";
            }
        }

        const int Most = 64 << 20;      // больше наш файл быть не может

        static byte[] Get(string url)
        {
#if STORE
            throw new NotSupportedException();
#else
            var u = new Uri(url);
            if (!u.IsLoopback && (u.Scheme != "https" || u.Host != "api.github.com" && u.Host != "github.com")) throw new InvalidDataException("чужой адрес: " + u.Host);
            var q = (HttpWebRequest)WebRequest.Create(u);
            q.UserAgent = "PixelBuds/" + Setup.Version;     // без этого GitHub не отвечает
            q.Accept = u.Host == "github.com" ? "*/*" : "application/vnd.github+json";
            q.Timeout = q.ReadWriteTimeout = 20000;
            using (var r = q.GetResponse())
            {
                if (r.ResponseUri.Scheme != "https" && !r.ResponseUri.IsLoopback) throw new InvalidDataException("ответ не по https");
                using (var s = r.GetResponseStream())
                using (var m = new MemoryStream())
                {
                    var part = new byte[65536];
                    for (int n; (n = s.Read(part, 0, part.Length)) > 0; ) { m.Write(part, 0, n); if (m.Length > Most) throw new InvalidDataException("файл слишком большой"); }
                    return m.ToArray();
                }
            }
#endif
        }
    }
}
