// Язык приложения: русский или английский.
using System;
using System.Globalization;

namespace PixelBuds
{
    /// Оба текста стоят рядом, там, где их показывают, поэтому забыть перевод нельзя.
    /// Журнал ведётся только по-русски: он нужен для разбора ошибок.
    public static class L
    {
        static readonly bool windowsEnglish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru";

        public static bool English { get; private set; }

        /// "ru" или "en". Пусто — как в Windows: русский на русской, английский на любой другой.
        public static void Use(string id) { English = id == "en" || id != "ru" && windowsEnglish; }

        static L() { Use(""); }

        /// Текст на выбранном языке. В нём {0}, {1} и так далее заменяются на args.
        public static string T(string ru, string en, params object[] args)
        {
            string s = English ? en : ru;
            return args.Length == 0 ? s : string.Format(Culture, s, args);
        }

        /// Как писать числа: 1,5 по-русски и 1.5 по-английски.
        public static CultureInfo Culture { get { return English ? english : russian; } }
        static readonly CultureInfo russian = CultureInfo.GetCultureInfo("ru-RU"), english = CultureInfo.GetCultureInfo("en-US");
    }
}
