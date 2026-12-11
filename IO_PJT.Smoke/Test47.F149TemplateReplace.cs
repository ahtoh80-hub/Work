using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 47. F149: замена шаблона при импорте — вопрос, ревизия, очистка маппинга =====

        /// <summary>F149: импорт шаблона с уже существующим именем спрашивает о замене; при
        /// замене обновляются версия (сквозная ревизия по ALGO/DATAOUT/DATAIN) и время импорта,
        /// «старый шаблон удаляется полностью» — из маппинга объектов остаются только объекты
        /// с такими же именами; в окне убраны лишние внутренние линии-разделители.</summary>
        private static void Test47_F149TemplateReplace()
        {
            Log("=== Тест 47: F149 — замена шаблона при импорте (ревизия, маппинг, разделители) ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                ReplaceAndRevisionChecks47(app);
                DeclinedReplaceChecks47(app);
                KindSwitchVersionChecks47(app);
                PruneGuardsChecks47(app);
                MasterReplaceChecks47(app);
                UiAndDocChecks47();
            }
            finally { DeleteDb(db); }
        }

        /// <summary>Первый импорт + замена: вопрос, ревизия/время в перечне, очистка маппинга.</summary>
        private static void ReplaceAndRevisionChecks47(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            string first = TempXml47("TPL_F149", DataTemplateXml47("TPL_F149", "OBJ_A", "OBJ_B"));
            try
            {
                Check(vm.ImportDataTemplateFile(first),
                    "F149: новый шаблон импортирован (подтверждение не требуется)");
                var row = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_F149");
                Check(row != null && row.Version == 1,
                    $"F149: в перечне появился шаблон с версией 1 ({row?.Name}/{row?.Version})");
                Check(row != null && row.SavedAt.Length > 0,
                    $"F149: время импорта заполнено — «{row?.SavedAt}»");

                // маппинг: два объекта своего шаблона, легаси-строка и строка чужого шаблона
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeDataOut, "TPL_F149",
                    new[]
                    {
                        new MbTemplateVar { Var = "OBJ_A", IoColumn = "{M_Marka}" },
                        new MbTemplateVar { Var = "OBJ_B", Literal = "1" }
                    });
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeDataOut, "OTHER_TPL",
                    new[] { new MbTemplateVar { Var = "OBJ_A", IoColumn = "ЧУЖОЙ" } });
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeDataOut,
                    new[] { new MbTemplateVar { Var = "LEGACY_OBJ", IoColumn = "СТАРОЕ" } });
                vm = new ScadaModbusBlocksViewModel(app); // перечитываем маппинг в окне

                // второй файл с тем же именем: OBJ_B остаётся, OBJ_A исчезает, OBJ_C новый
                string second = TempXml47("TPL_F149", DataTemplateXml47("TPL_F149", "OBJ_B", "OBJ_C"));
                try
                {
                    string question = "";
                    vm.ConfirmTemplateReplace = q => { question = q; return true; };
                    Check(vm.ImportDataTemplateFile(second), "F149: замена подтверждена — шаблон импортирован");
                    Check(question.Contains("уже есть в перечне") && question.Contains("версия 1"),
                        $"F149: вопрос показывает, что шаблон уже есть и его ревизию ({FirstLine47(question)})");
                    Check(question.Contains("Заменить старый шаблон") && question.Contains("маппинг"),
                        "F149: вопрос спрашивает о замене и объясняет, что будет с маппингом объектов");

                    var replaced = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_F149");
                    Check(replaced != null && replaced.Version == 2,
                        $"F149: ревизия шаблона выросла 1 → 2 ({replaced?.Version})");
                    var fresh = app.ModbusBlocks.LoadDataOutTemplates()
                        .FirstOrDefault(t => t.Name == "TPL_F149");
                    Check(fresh != null && replaced != null && replaced.Version == fresh.Version &&
                          replaced.SavedAt == fresh.SavedAt,
                        $"F149: перечень показывает версию/время из БД ({replaced?.Version}/«{replaced?.SavedAt}»)");
                    Check(replaced != null && replaced.FilePath == "TPL_F149.xml",
                        $"F149: файл-источник замены записан — «{replaced?.FilePath}»");

                    var byKey = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out var legacy);
                    var rows = byKey.TryGetValue("TPL_F149", out var list) ? list : new List<MbTemplateVar>();
                    Check(rows.Count == 1 && rows[0].Var == "OBJ_B",
                        $"F149: в маппинге остался только объект, который есть в новом теле ({string.Join(", ", rows.Select(v => v.Var))})");
                    Check(!rows.Any(v => v.Var == "OBJ_A"),
                        "F149: объект, которого нет в новом шаблоне, из маппинга удалён");
                    Check(vm.DataTemplateVars.Any(r => r.TemplateName == "TPL_F149" && r.Var == "OBJ_C"),
                        "F149: объект нового тела появился в перечне «Объекты data-шаблонов» (нужен маппинг)");
                    var keptB = rows.FirstOrDefault(v => v.Var == "OBJ_B");
                    Check(keptB != null && keptB.Literal == "1",
                        $"F149: у совпавшего объекта сохранено «Начальное значение» («{keptB?.Literal}»)");
                    Check(legacy.Any(v => v.Var == "LEGACY_OBJ"),
                        "F149: легаси-строки маппинга (пустое имя шаблона) не тронуты");
                    Check(byKey.TryGetValue("OTHER_TPL", out var other) && other.Count == 1,
                        "F149: строки чужого шаблона не тронуты");
                    Check(vm.StatusText.Contains("заменён") && vm.StatusText.Contains("Маппинг объектов"),
                        $"F149: статус окна объясняет замену и маппинг ({FirstLine47(vm.StatusText)})");
                }
                finally { TryDelete47(second); }
            }
            finally { TryDelete47(first); }
        }

        /// <summary>Отказ от замены: тело, версия и маппинг шаблона остаются прежними.</summary>
        private static void DeclinedReplaceChecks47(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            string file = TempXml47("TPL_F149", DataTemplateXml47("TPL_F149", "OBJ_X"));
            try
            {
                int asked = 0;
                vm.ConfirmTemplateReplace = _ => { asked++; return false; };
                Check(!vm.ImportDataTemplateFile(file),
                    "F149: отказ («Нет») — импорт возвращает false (в БД ничего не записано)");
                Check(asked == 1, $"F149: вопрос о замене задан один раз ({asked})");
                var row = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_F149");
                Check(row != null && row.Version == 2,
                    $"F149: после отказа ревизия прежняя — {row?.Version}");
                var byKey = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out _);
                var rows = byKey.TryGetValue("TPL_F149", out var list) ? list : new List<MbTemplateVar>();
                Check(rows.Any(v => v.Var == "OBJ_B") && !rows.Any(v => v.Var == "OBJ_X") &&
                      !rows.Any(v => v.Var == "OBJ_A"),
                    "F149: после отказа маппинг объектов не изменился");
                Check(vm.StatusText.Contains("Импорт отменён"),
                    $"F149: статус сообщает об отмене ({FirstLine47(vm.StatusText)})");
            }
            finally { TryDelete47(file); }
        }

        /// <summary>Сквозная ревизия: при смене вида (логика ↔ чтение) версия продолжает расти,
        /// а не начинается с 1 (шаблон переезжает в другую таблицу).</summary>
        private static void KindSwitchVersionChecks47(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            vm.ConfirmTemplateReplace = _ => true;
            string logic1 = TempXml47("TPL_KIND", LogicTemplateXml47("TPL_KIND", "OBJ_A"));
            string read1 = TempXml47("TPL_KIND", DataTemplateXml47("TPL_KIND", "OBJ_A"));
            string logic2 = TempXml47("TPL_KIND", LogicTemplateXml47("TPL_KIND", "OBJ_A", "OBJ_B"));
            try
            {
                Check(vm.ImportDataTemplateFile(logic1), "F149: логический шаблон импортирован");
                var asLogic = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_KIND" && r.IsLogic);
                Check(asLogic != null && asLogic.Version == 1,
                    $"F149: логика — версия 1 ({asLogic?.Kind}/{asLogic?.Version})");

                Check(vm.ImportDataTemplateFile(read1), "F149: шаблон заменён телом чтения");
                var asRead = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_KIND");
                Check(asRead != null && !asRead.IsLogic && asRead.Version == 2,
                    $"F149: после смены вида логика → чтение версия 2, а не 1 ({asRead?.Kind}/{asRead?.Version})");

                Check(vm.ImportDataTemplateFile(logic2), "F149: шаблон снова заменён телом логики");
                var backToLogic = vm.DataTemplates.FirstOrDefault(r => r.Name == "TPL_KIND");
                Check(backToLogic != null && backToLogic.IsLogic && backToLogic.Version == 3,
                    $"F149: чтение → логика — версия 3 ({backToLogic?.Kind}/{backToLogic?.Version})");
            }
            finally { TryDelete47(logic1); TryDelete47(read1); TryDelete47(logic2); }
        }

        /// <summary>Защита маппинга: пустой набор объектов (тело не разобрано) — no-op;
        /// чистка удаляет только исчезнувшие объекты своего шаблона.</summary>
        private static void PruneGuardsChecks47(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            vm.ConfirmTemplateReplace = _ => true;
            string body = TempXml47("TPL_GUARD", LogicTemplateXml47("TPL_GUARD", "OBJ_A"));
            try
            {
                Check(vm.ImportDataTemplateFile(body), "F149: шаблон с защитой маппинга импортирован");
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeLogic, "TPL_GUARD", new[]
                {
                    new MbTemplateVar { Var = "OBJ_A", IoColumn = "{M_Marka}" },
                    new MbTemplateVar { Var = "OBJ_Z", IoColumn = "{M_Kks}" }
                });
                Check(app.ModbusBlocks.PruneTemplateVars(ScadaTemplateStore.ScopeLogic, "TPL_GUARD",
                        new HashSet<string>()) == 0,
                    "F149: пустой набор объектов — маппинг не чистится (no-op)");

                // неразобранное тело (нет ни объектов, ни цепочек): маппинг не теряем
                string broken = "<BufScadaPOUS><Common/></BufScadaPOUS>";
                var allowed = vm.VarsOfTemplateBody(broken, out string parseError);
                Check(allowed.Count == 0,
                    $"F149: у неразобранного тела объектов нет ({allowed.Count}), причина «{FirstLine47(parseError)}»");
                Check(vm.PruneTemplateVarsForBody("TPL_GUARD", broken,
                        ScadaDataOutXmlService.TemplateKind.Logic, out _) == 0,
                    "F149: неразобранное тело не чистит маппинг");
                var rows = app.ModbusBlocks.LoadTemplateVars(ScadaTemplateStore.ScopeLogic, "TPL_GUARD");
                Check(rows.Count == 2,
                    $"F149: при неразобранном теле маппинг сохранён ({rows.Count} строк)");

                int removed = app.ModbusBlocks.PruneTemplateVars(ScadaTemplateStore.ScopeLogic,
                    "TPL_GUARD", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OBJ_A" });
                rows = app.ModbusBlocks.LoadTemplateVars(ScadaTemplateStore.ScopeLogic, "TPL_GUARD");
                Check(removed == 1 && rows.Count == 1 && rows[0].Var == "OBJ_A",
                    $"F149: чистка удаляет только исчезнувшие объекты (удалено {removed}, осталось {rows.Count})");
            }
            finally { TryDelete47(body); }
        }

        /// <summary>Мастер-шаблоны: тот же вопрос о замене, версия растёт; отказ сохраняет тело.</summary>
        private static void MasterReplaceChecks47(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            string file = TempXml47("TPL_F149_MTCP", MasterTemplateXml());
            try
            {
                Check(vm.ImportMasterTemplateFile(file), "F149: мастер-шаблон импортирован из файла");
                var first = app.ModbusBlocks.LoadMasterTemplates()
                    .FirstOrDefault(t => t.Name == "TPL_F149_MTCP");
                Check(first != null && first.Version == 1,
                    $"F149: мастер-шаблон — версия 1 ({first?.Version})");

                string question = "";
                vm = new ScadaModbusBlocksViewModel(app);
                vm.ConfirmTemplateReplace = q => { question = q; return true; };
                Check(vm.ImportMasterTemplateFile(file), "F149: замена мастер-шаблона подтверждена");
                Check(question.Contains("мастер-шаблон") && question.Contains("уже есть в перечне"),
                    $"F149: вопрос для мастер-шаблона называет вид ({FirstLine47(question)})");
                var second = app.ModbusBlocks.LoadMasterTemplates()
                    .FirstOrDefault(t => t.Name == "TPL_F149_MTCP");
                Check(second != null && second.Version == 2,
                    $"F149: ревизия мастер-шаблона 1 → 2 ({second?.Version})");

                vm.ConfirmTemplateReplace = _ => false;
                Check(!vm.ImportMasterTemplateFile(file), "F149: отказ для мастер-шаблона — импорт отменён");
                var third = app.ModbusBlocks.LoadMasterTemplates()
                    .FirstOrDefault(t => t.Name == "TPL_F149_MTCP");
                Check(third != null && third.Version == 2 && third.Body.Length > 0,
                    $"F149: после отказа мастер-шаблон прежний ({third?.Version}, {third?.Body.Length} симв.)");
            }
            finally { TryDelete47(file); }
        }

        // ===== помощники F149 =====

        private static string FirstLine47(string text) =>
            (text ?? "").Split('\n')[0].Trim();

        private static string TempXml47(string name, string body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "iosmoke_f149_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, name + ".xml");
            File.WriteAllText(path, body);
            return path;
        }

        private static void TryDelete47(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                string? dir = Path.GetDirectoryName(path);
                if (dir != null && Directory.Exists(dir) &&
                    !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch { /* файл мог остаться открытым */ }
        }

        /// <summary>Миниатюрный data-шаблон чтения (есть «.DataOut[»): источник + объекты.</summary>
        private static string DataTemplateXml47(string templateName, params string[] objects) =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScadaPOUS><Common/><POUS>" +
            $"<OnePOU ID=\"9601\" NAME=\"{templateName}\" Disc=\"INT\">" +
            "<PARAMS WIDTH=\"600\" HEIGHT=\"300\"/><ISAGraf><Blocks>" +
            "<Block T11ID=\"96001\" GROBJTYPE=\"31\" Info=\"MB.DataOut[0]\">" +
            "<Graphics X=\"40\" Y=\"40\" WIDTH=\"160\" HEIGHT=\"20\"/>" +
            "<Params T11Text=\".DataOut[0]\" CI=\"1\" CO=\"1\" cardId=\"96101\"><IV/></Params></Block>" +
            Objects47(objects, 97000) +
            "</Blocks><Links/></ISAGraf></OnePOU></POUS>" +
            "<ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>";

        /// <summary>Миниатюрный логический шаблон (без «.DataOut[»/«.DataIn[»): два тега и связь
        /// между ними — распознаётся как логика (F119), объекты = имена блоков.</summary>
        private static string LogicTemplateXml47(string templateName, params string[] objects)
        {
            var names = new List<string>(objects);
            while (names.Count < 2) names.Add("DST_TAG" + names.Count);
            var sb = new System.Text.StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScadaPOUS><Common/><POUS>");
            sb.Append($"<OnePOU ID=\"9801\" NAME=\"{templateName}\" Disc=\"LOGIC\">");
            sb.Append("<PARAMS WIDTH=\"600\" HEIGHT=\"300\"/><ISAGraf><Blocks>");
            for (int i = 0; i < names.Count; i++)
                sb.Append($"<Block T11ID=\"{98100 + i}\" GROBJTYPE=\"31\" Info=\"{names[i]}\">" +
                          $"<Graphics X=\"{40 + i * 220}\" Y=\"40\" WIDTH=\"160\" HEIGHT=\"20\"/>" +
                          $"<Params T11Text=\"\" CI=\"1\" CO=\"1\" cardId=\"{98600 + i}\"><IV/></Params></Block>");
            sb.Append("</Blocks><Links>");
            sb.Append("<Link Negative=\"false\" asPointer=\"false\" UserEdit=\"false\" Color=\"0\" " +
                      "GetBitNum=\"-1\" ConvertTo=\"0\">");
            sb.Append("<PointList PL=\"(200,50);(260,50);\"/>");
            sb.Append("<FirstPoint FP=\"98100|False|0|0,0,100,20\"/>");
            sb.Append("<LastPoint LP=\"98101|True||0,0,100,20\"/></Link>");
            sb.Append("</Links></ISAGraf></OnePOU></POUS><ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>");
            return sb.ToString();
        }

        /// <summary>Блоки-объекты (GROBJTYPE 31) с заданными именами.</summary>
        private static string Objects47(string[] objects, int baseId)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < objects.Length; i++)
                sb.Append($"<Block T11ID=\"{baseId + i}\" GROBJTYPE=\"31\" Info=\"{objects[i]}\">" +
                          "<Graphics X=\"400\" Y=\"" + (40 + i * 60) + "\" WIDTH=\"160\" HEIGHT=\"20\"/>" +
                          $"<Params T11Text=\"\" CI=\"1\" CO=\"1\" cardId=\"{baseId + 500 + i}\"><IV/></Params></Block>");
            return sb.ToString();
        }

        /// <summary>Интерфейс (без лишних линий-разделителей) и документация F149.</summary>
        private static void UiAndDocChecks47()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
            int splitters = xaml.Split(new[] { "<GridSplitter" }, StringSplitOptions.None).Length - 1;
            Check(splitters == 1,
                $"F149: в окне остался только разделитель левой/правой панели ({splitters})");
            Check(!xaml.Contains("ResizeDirection=\"Rows\"") && !xaml.Contains("Width=\"4\" VerticalAlignment"),
                "F149: внутренние линии-разделители между таблицами убраны вместе с перетаскиванием");
            Check(xaml.Contains("Width=\"6\"") && xaml.Contains("F149: внутренние сплиттеры"),
                "F149: разделитель панелей сохранён, в разметке отмечена причина удаления");
            Check(xaml.Contains("уже есть — вопрос о замене"),
                "F149: подсказка «Из файла…» говорит о вопросе замены");

            Check(AppInfo.Version == "1.62", $"F149: версия программы 1.62 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F149"), "F149: ТЗ дополнено пунктом F149");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F149"), "F149: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F149"),
                "F149: AI_SPEC описывает замену шаблона");
        }
    }
}
