using System;
using System.IO;
using System.Linq;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 50. F153: руководство пользователя в HTML + кнопка Help =====

        /// <summary>F153: в поставке появилось руководство пользователя в HTML
        /// (<c>IO_PJT\Help\manual.html</c>, копируется рядом с exe), а в главном окне — кнопка
        /// «❓ Help» и пункт меню «Справка → Руководство пользователя (HTML)…»: файл открывается
        /// в браузере по умолчанию через <c>HelpService.Open</c> (WebView2/IE не нужны).
        /// Проверяются: наличие и содержимое мануала, копирование в выходную папку, поиск файла
        /// (в т.ч. из bin), ошибка при отсутствии файла, разметка окна/меню, связка слоёв,
        /// версия и документация.</summary>
        private static void Test50_F153HtmlManual()
        {
            Log("=== Тест 50: F153 — руководство пользователя в HTML и кнопка Help ===");
            ManualContentChecks50();
            ManualPathChecks50();
            UiChecks50();
            DocChecks50();
        }

        /// <summary>F153: файл руководства существует и содержит полноценный HTML-мануал.</summary>
        private static void ManualContentChecks50()
        {
            string path = ManualRepoPath50();
            Check(path.Length > 0, $"F153: файл руководства IO_PJT\\Help\\manual.html найден ({path})");
            if (path.Length == 0) return;
            string html = File.ReadAllText(path);
            Check(html.Length > 20000, $"F153: руководство не «заглушка» — {html.Length} символов");
            Check(html.StartsWith("<!DOCTYPE html>", StringComparison.OrdinalIgnoreCase) &&
                  html.Contains("<html lang=\"ru\">") && html.Contains("<title>") &&
                  html.TrimEnd().EndsWith("</html>", StringComparison.OrdinalIgnoreCase),
                "F153: руководство — корректный HTML-документ (doctype, lang=ru, title, закрытие)");
            Check(html.Contains("<style>") && html.Contains("@media print") &&
                  html.Contains("id=\"toc\"") && html.Contains("href=\"#toc\""),
                "F153: у мануала есть оформление, оглавление и ссылки «к содержанию»");

            int sections = CountOf50(html, "<h2 id=");
            Check(sections >= 15, $"F153: в руководстве {sections} разделов (оглавление на 15 пунктов)");
            Check(html.Contains("#import-iollist") && html.Contains("#import-modbus") &&
                  html.Contains("#audit") && html.Contains("#archive") && html.Contains("#scada") &&
                  html.Contains("#preview") && html.Contains("#errors"),
                "F153: оглавление ссылается на все ключевые разделы (импорт, аудит, архив, SCADA, предпросмотр)");

            string[] topics =
            {
                "Импорт IO LIST из Excel", "MODBUS_MAP", "IO_LIST_DEL", "Аудит по полям",
                "Генерация блоков Modbus", "Typno", "Сохранить настройки", "По шаблону",
                "Предпросмотр POU", "✋ Рука", "колесо мыши", "Технологические объекты"
            };
            var missing = topics.Where(t => !html.Contains(t, StringComparison.OrdinalIgnoreCase)).ToList();
            Check(missing.Count == 0,
                "F153: руководство описывает все основные функции" +
                (missing.Count > 0 ? $"; нет: {string.Join(", ", missing)}" : ""));
            Check(html.Contains(AppInfo.Version),
                $"F153: версия {AppInfo.Version} указана в руководстве");
        }

        /// <summary>F153: путь к файлу ищется от каталога программы и вверх по дереву (запуск из bin).</summary>
        private static void ManualPathChecks50()
        {
            Check(HelpService.ManualFolder == "Help" && HelpService.ManualFileName == "manual.html",
                "F153: HelpService знает имя файла руководства (Help\\manual.html)");

            string repoPath = ManualRepoPath50();
            if (repoPath.Length > 0)
            {
                string appDir = Path.GetDirectoryName(Path.GetDirectoryName(repoPath))!;
                Check(HelpService.Exists(appDir),
                    $"F153: HelpService находит руководство рядом с программой ({appDir})");
                string resolved = HelpService.ResolveManualPath(appDir);
                Check(string.Equals(Path.GetFullPath(resolved), Path.GetFullPath(repoPath),
                        StringComparison.OrdinalIgnoreCase),
                    $"F153: путь руководства разрешён корректно ({resolved})");
            }

            // копирование в выходную папку сборки (Content + PreserveNewest)
            string outDir = Path.Combine(AppContext.BaseDirectory);
            string repoOut = ManualRepoPath50().Length > 0
                ? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ManualRepoPath50()))!,
                               "bin", "Debug", "net8.0-windows")
                : "";
            bool copied = File.Exists(Path.Combine(outDir, "Help", "manual.html")) ||
                          (repoOut.Length > 0 && File.Exists(Path.Combine(repoOut, "Help", "manual.html")));
            Check(copied, "F153: manual.html копируется в выходную папку (рядом с exe)");

            string missingDir = Path.Combine(Path.GetTempPath(), "io_help_missing_" + Guid.NewGuid().ToString("N"));
            Check(!HelpService.Exists(missingDir),
                "F153: в каталоге без файла руководство не считается найденным");
            bool opened = HelpService.Open(missingDir, out string? error);
            Check(!opened && !string.IsNullOrWhiteSpace(error) && error!.Contains("не найден"),
                $"F153: при отсутствии файла возвращается понятная ошибка — «{error}»");
        }

        /// <summary>F153: кнопка «❓ Help», пункт меню и связка «окно → HelpService → файл».</summary>
        private static void UiChecks50()
        {
            string main = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
            Check(main.Contains("Content=\"❓ Help\"") && main.Contains("Click=\"HtmlHelp_Click\""),
                "F153: в главном окне есть кнопка «❓ Help» с обработчиком");
            Check(main.Contains("Руководство пользователя (HTML)") &&
                  main.Contains("Help\\manual.html"),
                "F153: пункт меню «Справка → Руководство пользователя (HTML)…» описывает файл");
            Check(main.Contains("Руководство пользователя (кратко)"),
                "F153: краткая справка внутри программы осталась отдельным пунктом меню");

            string mainCs = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml.cs");
            Check(mainCs.Contains("void HtmlHelp_Click") &&
                  mainCs.Contains("HelpService.Open(null, out string? error)") &&
                  mainCs.Contains("Не удалось открыть руководство пользователя"),
                "F153: обработчик кнопки открывает файл и сообщает об ошибке, если его нет");

            string help = ReadRepoFile(@"IO_PJT\Views\HelpWindow.xaml");
            Check(help.Contains("OpenHtmlHelp_Click") && help.Contains("полное руководство (HTML)"),
                "F153: из краткой справки можно открыть полное руководство в браузере");
            string helpCs = ReadRepoFile(@"IO_PJT\Views\HelpWindow.xaml.cs");
            Check(helpCs.Contains("HelpService.Open"),
                "F153: окно краткой справки использует тот же HelpService");

            string svc = ReadRepoFile(@"IO_PJT\Services\HelpService.cs");
            Check(svc.Contains("UseShellExecute = true") && svc.Contains("ResolveManualPath") &&
                  svc.Contains("ManualFileName"),
                "F153: файл открывается через оболочку Windows (браузер по умолчанию)");

            string csproj = ReadRepoFile(@"IO_PJT\IO_PJT.csproj");
            Check(csproj.Contains("Help\\manual.html") && csproj.Contains("PreserveNewest"),
                "F153: manual.html включён в проект с копированием рядом с exe");
        }

        /// <summary>F153: версия и документация.</summary>
        private static void DocChecks50()
        {
            Check(AppInfo.Version == "1.64", $"F153: версия программы 1.64 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F153"), "F153: ТЗ дополнено пунктом F153");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F153"), "F153: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F153"),
                "F153: AI_SPEC описывает руководство в HTML и кнопку Help");
        }

        /// <summary>F153: путь к руководству в репозитории (запуск из корня или из bin).</summary>
        private static string ManualRepoPath50()
        {
            foreach (string candidate in new[] { @"IO_PJT\Help\manual.html", @"..\IO_PJT\Help\manual.html" })
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            return "";
        }

        /// <summary>F153: число вхождений подстроки (без Regex).</summary>
        private static int CountOf50(string text, string value)
        {
            int count = 0, i = 0;
            while ((i = text.IndexOf(value, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += value.Length;
            }
            return count;
        }
    }
}
