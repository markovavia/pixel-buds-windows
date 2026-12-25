// Установка без отдельного установщика: программа копирует себя в постоянную папку и сама себя оттуда удаляет.
// Права администратора не нужны: всё происходит в папках и реестре текущего пользователя.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace PixelBuds
{
    public class Setup
    {
        /// Файл, из которого запущена эта копия.
        public static readonly string Me = Assembly.GetExecutingAssembly().Location;
        /// Название для людей, как в свойствах файла.
        public static readonly string Name = FileVersionInfo.GetVersionInfo(Me).FileDescription;
        public static readonly Version Version = Three(Assembly.GetExecutingAssembly().GetName().Version);

        /// Куда программа ставится на самом деле. Проверки создают себе другую, ненастоящую.
        public static readonly Setup Real = new Setup(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PixelBudsPC"),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PixelBudsPC");

        public readonly string Exe;
        readonly string folder, link, key;

        public Setup(string folder, string menu, string key)
        {
            this.folder = folder; this.key = key;
            Exe = Path.Combine(folder, "PixelBuds.exe");
            link = Path.Combine(menu, Name + ".lnk");
        }

        public bool Installed { get { return File.Exists(Exe); } }
        /// Запущена именно установленная копия.
        public bool Here { get { return Same(Me, Exe); } }

        bool Mine(string file) { return Same(file, Exe); }
        static bool Same(string a, string b) { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }

        /// Три первых числа версии: 1.2.0.
        public static Version Three(Version v) { return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)); }
        public static Version Of(string exe) { return Three(new Version(FileVersionInfo.GetVersionInfo(exe).FileVersion)); }

        /// Ставит эту копию: файл, меню «Пуск», список установленных программ.
        public void Install(string from)
        {
            Directory.CreateDirectory(folder);
            // Пишем содержимое, а не копируем файл: иначе вместе с ним перейдёт пометка «скачан из интернета», и Windows спросит о нём ещё раз.
            string fresh = Exe + ".new";
            File.WriteAllBytes(fresh, File.ReadAllBytes(from));
            if (File.Exists(Exe)) File.Replace(fresh, Exe, null); else File.Move(fresh, Exe);
            Shortcut.Save(link, Exe, L.T("Наушники: заряд, режимы шума, настройки", "Earbuds: battery, noise control, settings"));
            Register();
        }

        /// Запись в списке установленных программ. При каждом запуске обновляется: после обновления там должна стоять новая версия.
        public void Register()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(key))
            {
                k.SetValue("DisplayName", Name);
                k.SetValue("DisplayVersion", Of(Exe).ToString());
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("Publisher", Updater.Repo.Split('/')[0]);
                k.SetValue("URLInfoAbout", "https://github.com/" + Updater.Repo);
                k.SetValue("InstallLocation", folder);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024));
                k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
        }

        /// Убирает всё, что создал Install. Работающий файл удалить нельзя, но можно вынести: он уходит во временную папку, её чистит Windows.
        public void Remove()
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            File.Delete(link);
            foreach (string end in new[] { ".new", ".old" }) File.Delete(Exe + end);
            if (File.Exists(Exe))
                if (Here) File.Move(Exe, Path.Combine(Path.GetTempPath(), "PixelBuds-" + Guid.NewGuid().ToString("N") + ".tmp"));
                else File.Delete(Exe);
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }

        // --- Что происходит при запуске ---

        /// Запустили файл не из папки установки, хотя программа установлена. Новее или другой — ставим его вместо прежнего, старее или такой же — открываем установленный.
        /// false — ничего не вышло, пусть эта копия работает как есть.
        public bool TakeOver()
        {
            if (Here || !Installed) return false;
            try
            {
                if (Of(Me) < Of(Exe) || File.ReadAllBytes(Me).SequenceEqual(File.ReadAllBytes(Exe))) { Start(Exe, ""); return true; }
                if (!Quit()) { Log.Write("Замена: прежняя копия не закрылась"); return false; }
                Install(Me);
                Log.Write("Замена: установлена версия " + Version);
                Restart(Exe, "updated");
                return true;
            }
            catch (Exception e) { Log.Write("Замена: " + e.Message); return false; }
        }

        /// --uninstall: вызывает Windows из списка установленных программ.
        public int Uninstall(bool quiet)
        {
            L.Use(new Config(true).Get("lang", ""));
            if (!quiet && Forms.MessageBox.Show(L.T("Удалить программу вместе с настройками и журналом?\n\nСами наушники останутся сопряжены с компьютером.", "Uninstall the app with its settings and log?\n\nYour earbuds stay paired with this PC."),
                Name, Forms.MessageBoxButtons.OKCancel, Forms.MessageBoxIcon.Question) != Forms.DialogResult.OK) return 1;
            if (!Quit()) return 2;
            try
            {
                Autostart.Enabled = false;
                Remove();
                foreach (string f in new[] { "settings.ini", "settings.ini.tmp", "log.txt" }) File.Delete(Path.Combine(Paths.Dir, f));
                if (Directory.Exists(Paths.Dir) && !Directory.EnumerateFileSystemEntries(Paths.Dir).Any()) Directory.Delete(Paths.Dir);
                return 0;
            }
            catch (Exception e)
            {
                Log.Write("Удаление: " + e);
                if (!quiet) Forms.MessageBox.Show(L.T("Не удалось удалить всё. Попробуйте ещё раз.", "Couldn’t remove everything. Try again."), Name);
                return 3;
            }
        }

        public const string Single = "PixelBudsPC";     // имя мьютекса и событий единственной копии

        /// Просит работающую копию закрыться и ждёт. true — работающих копий нет.
        static bool Quit()
        {
            EventWaitHandle bye;
            if (EventWaitHandle.TryOpenExisting(Single + ".quit", out bye)) using (bye) bye.Set();
            Mutex one;
            if (!Mutex.TryOpenExisting(Single, out one)) return true;
            using (one)
            {
                try { if (!one.WaitOne(10000)) return false; } catch (AbandonedMutexException) { }
                one.ReleaseMutex();
            }
            // Мьютекс уже свободен, а программа ещё закрывается: пока она жива, её файл занят, и журнал она может дописать.
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName("PixelBuds"))
                using (p)
                    try { if (p.Id != me && Real.Mine(p.MainModule.FileName) && !p.WaitForExit(5000)) return false; }
                    catch (System.ComponentModel.Win32Exception) { }        // чужая: другого пользователя
                    catch (InvalidOperationException) { }                   // уже закрылась
            return true;
        }

        /// Запускает exe вместо этой копии: он дождётся, пока она закроется. say — о чём сказать пользователю.
        public static void Restart(string exe, string say) { Start(exe, "--after " + Process.GetCurrentProcess().Id + " " + say); }

        /// Ждёт, пока закроется копия, которая нас запустила.
        public static void After(string pid)
        {
            try { using (var p = Process.GetProcessById(int.Parse(pid))) p.WaitForExit(15000); }
            catch (ArgumentException) { }       // уже закрылась
            catch (FormatException) { }
        }

        static void Start(string exe, string line)
        {
#if STORE
            throw new NotSupportedException();      // приложение из магазина ставит и обновляет сама Windows, другие программы оно не запускает
#else
            using (Process.Start(new ProcessStartInfo(exe, line) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) })) { }
#endif
        }
    }

    /// Ярлык в меню «Пуск».
    static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, int flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder line, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string line);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, int reserved);
            void Resolve(IntPtr window, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        public static void Save(string file, string exe, string about)
        {
            var s = (IShellLink)new ShellLink();
            s.SetPath(exe); s.SetDescription(about); s.SetWorkingDirectory(Path.GetDirectoryName(exe));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            ((IPersistFile)s).Save(file, true);
        }

        public static string Target(string file)
        {
            var s = (IShellLink)new ShellLink();
            ((IPersistFile)s).Load(file, 0);
            var b = new StringBuilder(1024);
            s.GetPath(b, b.Capacity, IntPtr.Zero, 0);
            return b.ToString();
        }
    }
}
