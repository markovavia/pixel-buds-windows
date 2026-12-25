// Версия из Microsoft Store. Установлена пакетом: Windows сама хранит её данные, обновляет её и ведает автозапуском. Собирается с ключом STORE, без выхода в интернет.
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace PixelBuds
{
    public static class Store
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        /// Программа установлена пакетом, а не запущена обычным файлом.
        public static readonly bool Packaged = IsPackaged();
        static bool IsPackaged() { int n = 0; return GetCurrentPackageFullName(ref n, null) != 15700; }

        /// Папка для настроек и журнала. Удаляется вместе с приложением.
        public static string Folder() { return ApplicationData.Current.LocalFolder.Path; }

        /// Программу запустила сама Windows при входе в систему. Спрашивать можно один раз, второй ответ будет пустым.
        public static bool AtLogon()
        {
            var a = AppInstance.GetActivatedEventArgs();
            return a != null && a.Kind == ActivationKind.StartupTask;
        }

        // Ждём ответа Windows в другом потоке: в потоке окна он мог бы не дойти.
        static StartupTask Login() { return Task.Run(() => Pairing.Wait(StartupTask.GetAsync("Autostart"), 5)).Result; }

        /// Если автозапуск выключили в параметрах Windows, включить его можно только там же.
        public static bool Autostart
        {
            get { var s = Login().State; return s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy; }
            set
            {
                var t = Login();
                if (value) Task.Run(() => Pairing.Wait(t.RequestEnableAsync(), 5)).Wait(); else t.Disable();
            }
        }
    }
}
