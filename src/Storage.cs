// Файлы и реестр: журнал, параметры приложения, автозапуск.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace PixelBuds
{
    public static class Paths
    {
        public static readonly string Dir = Environment.GetEnvironmentVariable("PIXELBUDS_DATA") ??
            (Store.Packaged ? Store.Folder() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelBudsPC"));
    }

    public static class Log
    {
        static readonly object gate = new object();
        static readonly string file = Path.Combine(Paths.Dir, "log.txt");

        public static void Write(string s)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    File.AppendAllText(file, DateTime.Now.ToString("dd.MM HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// Параметры приложения: простой файл «ключ=значение».
    public class Config
    {
        readonly Dictionary<string, string> d = new Dictionary<string, string>();
        readonly string file = Path.Combine(Paths.Dir, "settings.ini");
        readonly bool persist;
        public readonly bool FirstRun;

        /// persist = false — для демо и тестов: настоящие настройки не читаются и не меняются.
        public Config(bool persist)
        {
            this.persist = persist;
            if (!persist) return;
            FirstRun = !File.Exists(file);
            if (FirstRun) return;
            foreach (string l in File.ReadAllLines(file, Encoding.UTF8))
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1);
            }
        }

        public string Get(string k, string def) { lock (d) { string v; return d.TryGetValue(k, out v) ? v : def; } }
        public int Get(string k, int def) { int r; return int.TryParse(Get(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : def; }
        public bool Get(string k, bool def) { return Get(k, def ? 1 : 0) != 0; }

        public void Set(string k, object v)
        {
            lock (d)
            {
                d[k] = v is bool ? ((bool)v ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture);
                if (!persist) return;
                try
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var sb = new StringBuilder();
                    foreach (var p in d) sb.AppendLine(p.Key + "=" + p.Value);
                    // Через временный файл, чтобы сбой питания не оставил половину настроек.
                    File.WriteAllText(file + ".tmp", sb.ToString(), Encoding.UTF8);
                    if (File.Exists(file)) File.Replace(file + ".tmp", file, null); else File.Move(file + ".tmp", file);
                }
                catch (IOException e) { Log.Write("Не удалось сохранить настройки: " + e.Message); }
                catch (UnauthorizedAccessException e) { Log.Write("Не удалось сохранить настройки: " + e.Message); }
            }
        }
    }

    public static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "PixelBudsPC";
        // Сюда Диспетчер задач записывает отключённые пользователем программы.
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --tray"; } }

        public static bool Enabled
        {
            get
            {
                if (Store.Packaged) return Store.Autostart;
                using (var k = Registry.CurrentUser.OpenSubKey(Key)) if (k == null || k.GetValue(Name) == null) return false;
                using (var a = Registry.CurrentUser.OpenSubKey(Approved))
                {
                    var b = a == null ? null : a.GetValue(Name) as byte[];
                    return b == null || b.Length == 0 || (b[0] & 1) == 0;
                }
            }
            set
            {
                if (Store.Packaged) { Store.Autostart = value; return; }
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
                using (var a = Registry.CurrentUser.OpenSubKey(Approved, true))
                    if (a != null) a.DeleteValue(Name, false);
            }
        }
    }
}
