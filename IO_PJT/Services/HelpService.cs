using System;
using System.Diagnostics;
using System.IO;

namespace IO_PJT.Services
{
    /// <summary>F153: руководство пользователя в HTML. Файл лежит рядом с программой
    /// (<c>Help\manual.html</c>) и копируется при сборке; кнопка «Help» открывает его
    /// в браузере по умолчанию (<c>Process.Start</c> с <c>UseShellExecute</c>), поэтому
    /// WebView2/IE и внешние просмотрщики не нужны. Только чтение — данные не меняются.</summary>
    public static class HelpService
    {
        /// <summary>F153: папка руководства рядом с исполняемым файлом.</summary>
        public const string ManualFolder = "Help";

        /// <summary>F153: имя файла руководства.</summary>
        public const string ManualFileName = "manual.html";

        /// <summary>F153: сколько уровней вверх ищется папка руководства — запуск из
        /// bin\Debug\net8.0-windows (Visual Studio) находит файл в корне проекта.</summary>
        private const int MaxParentLevels = 6;

        /// <summary>F153: полный путь к руководству для каталога программы (null — каталог exe):
        /// сначала <c>&lt;каталог&gt;\Help\manual.html</c>, затем вверх по дереву (запуск из
        /// bins), иначе — ожидаемый путь рядом с exe (для сообщения об ошибке).</summary>
        public static string ResolveManualPath(string? baseDirectory = null)
        {
            string start = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppContext.BaseDirectory
                : baseDirectory!;
            string expected = "";
            try
            {
                var dir = new DirectoryInfo(start);
                for (int level = 0; level <= MaxParentLevels && dir != null; level++)
                {
                    string candidate = Path.Combine(dir.FullName, ManualFolder, ManualFileName);
                    if (expected.Length == 0) expected = candidate;
                    if (File.Exists(candidate)) return candidate;
                    dir = dir.Parent;
                }
            }
            catch (Exception)
            {
                // некорректный путь — вернём ожидаемый путь рядом с каталогом программы
            }
            return expected.Length > 0
                ? expected
                : Path.Combine(start, ManualFolder, ManualFileName);
        }

        /// <summary>F153: руководство найдено (кнопка «Help» становится активной).</summary>
        public static bool Exists(string? baseDirectory = null)
        {
            try
            {
                string path = ResolveManualPath(baseDirectory);
                return path.Length > 0 && File.Exists(path);
            }
            catch (Exception) { return false; }
        }

        /// <summary>F153: открыть руководство в браузере по умолчанию. Возвращает true при
        /// успехе; при ошибке заполняет <paramref name="error"/> понятным текстом (файл не
        /// найден / нет обработчика HTML / нет прав) — окно показывает его в статусе.</summary>
        public static bool Open(string? baseDirectory, out string? error)
        {
            error = null;
            string path = ResolveManualPath(baseDirectory);
            if (!File.Exists(path))
            {
                error = $"файл руководства не найден: {path}";
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = $"не удалось открыть руководство ({path}): {ex.Message}";
                return false;
            }
        }

        /// <summary>F153: открыть руководство (без out-параметра) — для обработчиков кнопок.</summary>
        public static bool Open(string? baseDirectory = null) => Open(baseDirectory, out _);

        /// <summary>F153: заголовок окна/пункта меню — версия программы в подписи.</summary>
        public static string MenuHeader => $"Руководство пользователя (HTML) — версия {AppInfo.Version}";
    }
}
