using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 40. F142: библиотека типов SCADA (структура схем) + перечень тех.объектов =====

        /// <summary>F142: «Генерация технологических объектов на POU» — окно открывает библиотеку
        /// типов SCADA (<c>.xml</c>, SCADATA_VER 29) и перечень тех.объектов (<c>.xlsx</c>, лист
        /// <c>TEHOBJ</c>) и показывает СТРУКТУРУ схемы: типы → шаблоны (TEMPLATES) → примитивы
        /// (CONTENTS/grprim — структурный XML, а не «плотная строка») → связи [FP]/[LP]/[PL].
        /// Проверяется: разбор PARAMS, сборка BufScadaPOUS для окна предпросмотра POU, разбор
        /// реальной библиотеки (эталонные счётчики спецификации v29), чтение TEHOBJ после экспорта
        /// F12, элементы интерфейса и документация.</summary>
        private static void Test40_F142ScadaLibrary()
        {
            Log("=== Тест 40: F142 — библиотека типов SCADA и структура схем ===");
            ParamsChecks40();
            SyntheticTemplateChecks40();
            RealLibraryChecks40();
            TechObjectFileChecks40();
            UiAndDocChecks40();
        }

        /// <summary>F142: PARAMS примитива — ключи с исходным регистром, многострочный [TEXT],
        /// [Order]/[COMMENT] (регистр как в источнике), [HINT] без «=».</summary>
        private static void ParamsChecks40()
        {
            var p = ScadaSchemeParams.Parse("[TEXT]=<2:3172;0;ШКАЛА>\n[FONTID]=50\n[USERFONT]=8;Arial;0;16777215;\n" +
                                            "[HINT]=\n[DELTAST]=");
            Check(p.Get("TEXT") == "<2:3172;0;ШКАЛА>" && p.GetInt("FONTID") == 50 && p.GetInt("DELTAST") == 0,
                "F142: PARAMS разобран — [TEXT], [FONTID], [DELTAST] (пустое значение = 0)");
            Check(p.Count == 5 && p.Items[0].Key == "TEXT",
                $"F142: ключи PARAMS в порядке источника ({p.Summary})");

            var conn = ScadaSchemeParams.Parse("[PL]=(150,160);(178,160);\n[HINT]=\n" +
                                               "[FP]=1258835|False|Stat|0,0,0,0\n[LP]=1258836|True|CNoSig|0,0");
            Check(conn.Get("FP") == "1258835|False|Stat|0,0,0,0" && conn.Get("LP") == "1258836|True|CNoSig|0,0",
                "F142: концы соединения [FP]/[LP] читаются строкой «ID|флаг|порт|a,b,c,d»");
            Check(conn.GetInt("FP") == 0 && conn.Get("PL").StartsWith("(150,160)", StringComparison.Ordinal),
                "F142: [PL] сохранена как есть (точки разбирает разбор соединения)");

            var multi = ScadaSchemeParams.Parse("[TEXT]=первая строка\nвторая строка\n[CI]=3");
            Check(multi.Get("TEXT") == "первая строка\nвторая строка" && multi.GetInt("CI") == 3,
                "F142: многострочное значение [TEXT] не теряется (продолжение строки)");

            var order = ScadaSchemeParams.Parse("[Order]=11\n[COMMENT]=False\n[VMODE]=0");
            Check(order.GetInt("Order") == 11 && !order.GetBool("COMMENT") && order.GetInt("VMODE") == 0,
                "F142: [Order]/[COMMENT]/[VMODE] читаются без учёта регистра ключа");
            Check(ScadaSchemeParams.Parse("").Count == 0 && ScadaSchemeParams.Empty.Count == 0,
                "F142: пустая строка PARAMS — пустой набор ключей");
        }
        /// <summary>F142: сборка BufScadaPOUS из шаблона библиотеки — блоки/связи/подписи читаются
        /// существующим разборщиком предпросмотра POU (F128/F136), т.е. схема рисуется без второго
        /// рендерера.</summary>
        private static void SyntheticTemplateChecks40()
        {
            var template = new ScadaLibraryTemplate { Id = 900, Name = "Тест", OwnerTypeName = "AVR", IsDefault = true };
            AddPrim(template, 1, "37", "[TEXT]=AVR_1\n[CI]=2\n[CO]=1", typeName: "AVR_v1", lib: "TACSfbl", card: 77);
            AddPrim(template, 2, "34", "[TEXT]=2\n[CI]=0\n[CO]=1");
            AddPrim(template, 3, "1", "[TEXT]=Подпись\n[USERFONT]=8;Arial;0;0;");
            AddPrim(template, 4, "20", "[PL]=(10,10);(40,10);\n[FP]=1|False|Result|0,0,0,0\n[LP]=2|True|IN|0,0");
            AddPrim(template, 5, "20", "[PL]=(10,10);\n[FP]=1|False|Result|0,0,0,0\n[LP]=999|True|IN|0,0");
            AddPrim(template, 6, "21", "[PL]=(10,10);\n[FP]=1|False|Result|0,0,0,0\n[LP]=0|True|IN|0,0");
            AddPrim(template, 7, "20", "[PL]=(1,2);");

            // связи считаются по GROBJTYPE 20/21, концы разбираются из [FP]/[LP]
            var ids = new HashSet<long>(template.Primitives.Select(p => p.Id));
            Check(template.Primitives.Count == 7, "F142: примитивы шаблона собраны (7)");
            Check(template.Primitives.Count(p => p.IsConnection) == 4,
                "F142: соединения определяются по GROBJTYPE 20/21 (4)");
            Check(template.Primitives.First(p => p.Id == 1).IsFunctional &&
                  template.Primitives.First(p => p.Id == 1).TargetText == "TACSfbl.AVR_v1",
                "F142: вызов ФБ (37) — функциональный блок с подписью «библиотека.тип»");

            string xml = ScadaLibraryService.BuildPouXml(template);
            Check(xml.Contains("<BufScadaPOUS>") && xml.Contains("T11ID=\"1\"") && xml.Contains("FP=\"1|False|Result|0,0,0,0\""),
                "F142: схема собрана в BufScadaPOUS (блоки + связи с исходными ID концов)");
            var doc = TemplatePouLayout.BuildPages(xml);
            Check(doc.Error.Length == 0 && doc.Pages.Count == 1,
                $"F142: собранная схема разбирается окном предпросмотра POU (ошибка: «{doc.Error}»)");
            var page = doc.Pages.FirstOrDefault();
            Check(page != null && page.Blocks.Count == 2,
                $"F142: в предпросмотре 2 блока (вызов ФБ + константа), соединения — связи — {page?.Blocks.Count}");
            Check(page != null && page.Links.Count == 4 && page.Prims.Count == 1,
                $"F142: связи (4) и подпись (1) дошли до предпросмотра — {page?.Links.Count}/{page?.Prims.Count}");
            var avr = page?.Blocks.FirstOrDefault(b => b.T11Id == "1");
            Check(avr != null && avr.Ci == 2 && avr.Co == 1 && avr.Info == "TACSfbl.AVR_v1" && avr.CardId == "77",
                "F142: параметры блока (CI/CO/CardId/Info) перенесены в предпросмотр");
        }
        /// <summary>F142: примитив синтетического шаблона (PARAMS разбирается как в разборщике).</summary>
        private static void AddPrim(ScadaLibraryTemplate template, long id, string groBjType, string parameters,
            string typeName = "", string lib = "", long card = 0)
        {
            template.Primitives.Add(new ScadaSchemePrimitive
            {
                Id = id,
                GroBjType = groBjType,
                PageId = template.Id,
                X = 10, Y = 10, W = 40, H = 20,
                Params = parameters,
                Values = ScadaSchemeParams.Parse(parameters),
                CardId = card,
                TypeName = typeName,
                LibName = lib
            });
        }
        /// <summary>F142: разбор реальной библиотеки (<c>Work\_Генерация POU по таблице техн.объектов\Библиотека.xml</c>).
        /// Счётчики сверяются с эталоном спецификации v29 (Каталог-зависимостей.json); при другом
        /// файле проверяются инварианты формата.</summary>
        private static void RealLibraryChecks40()
        {
            string dir = Path.Combine("Work", "_Генерация POU по таблице техн.объектов");
            if (!Directory.Exists(dir)) dir = Path.Combine("..", dir);
            string file = Path.Combine(dir, "Библиотека.xml");
            if (!File.Exists(file))
            {
                // 44 МБ экспорт в репозиторий не входит: проверки реального файла необязательны
                Log("F142: Библиотека.xml не найдена — проверки реального экспорта пропущены " +
                    "(синтетические проверки формата выполнены выше)");
                return;
            }

            var catalog = new ScadaLibraryService().Load(file, computeHash: false);
            Check(catalog.FormatVersion == "29",
                $"F142: версия формата библиотеки — {catalog.FormatVersion}");
            Check(catalog.SectionText.Length > 0 && catalog.Groups.Count > 0,
                $"F142: группы типов прочитаны — {catalog.Groups.Count}, секция «{catalog.SectionText}»");
            Check(catalog.Types.Count > 0 && catalog.Templates.Count > 0,
                $"F142: типы и шаблоны прочитаны — {catalog.Types.Count} типов, {catalog.Templates.Count} шаблонов");
            Check(catalog.PrimitiveCount > 0,
                $"F142: примитивы CONTENTS прочитаны — {catalog.PrimitiveCount}");

            // схема реального шаблона доходит до окна предпросмотра POU
            var ad = catalog.FindTypeByName("AD");
            Check(ad != null && ad.Templates.Count > 0,
                $"F142: тип «AD» найден ({ad?.Templates.Count} шаблонов)");
            var template = ad?.DefaultTemplate;
            Check(template != null && template.Primitives.Count > 0,
                $"F142: шаблон типа «AD» не пуст — {template?.Primitives.Count} примитивов");
            var fb = template?.Primitives.FirstOrDefault(p => p.GroBjType == "37");
            Check(fb != null && fb.TypeName.Length > 0 && fb.LibName.Length > 0,
                $"F142: вызов ФБ в схеме — {fb?.LibName}.{fb?.TypeName}, CARDID={fb?.CardId}");
            Check(template != null && template.Edges.Count > 0 && template.Edges.Any(e => e.IsResolved),
                $"F142: связи шаблона с разрешёнными концами — {template?.Edges.Count(e => e.IsResolved)} из {template?.Edges.Count}");
            Check(template != null && template.Edges.All(e =>
                    e.From.Status == ScadaEdgeStatus.Resolved || e.From.Status == ScadaEdgeStatus.Empty ||
                    e.From.Status == ScadaEdgeStatus.Zero || e.From.Status == ScadaEdgeStatus.Missing),
                "F142: статусы концов только resolved/empty/zero/missing");

            var preview = TemplatePouLayout.BuildPages(ScadaLibraryService.BuildPouXml(template));
            Check(preview.Error.Length == 0 && preview.BlockCount > 0,
                $"F142: схема «AD» разобрана предпросмотром — блоков {preview.BlockCount}, связей {preview.LinkCount}");
            Check(preview.LinkCount == (template?.Edges.Count ?? 0),
                $"F142: все соединения шаблона дошли до предпросмотра — {preview.LinkCount}");

            // эталон спецификации v29 для файла с этим отпечатком
            if (catalog.FileBytes == 43908020)
            {
                Check(catalog.TypeCount == 48, $"F142: типов 48 — {catalog.TypeCount}");
                Check(catalog.Groups.Count == 3, $"F142: групп 3 — {catalog.Groups.Count}");
                Check(catalog.TemplateCount == 241, $"F142: шаблонов 241 — {catalog.TemplateCount}");
                Check(catalog.PrimitiveCount == 7983, $"F142: примитивов 7983 — {catalog.PrimitiveCount}");
                Check(catalog.EdgeCount == 3827, $"F142: соединений 3827 — {catalog.EdgeCount}");
                Check(catalog.IsaCount == 560, $"F142: объектов ISA 560 — {catalog.IsaCount}");
                Check(catalog.ChannelCount == 1623, $"F142: каналов 1623 — {catalog.ChannelCount}");
                Check(catalog.HmiCount == 1370, $"F142: записей HMI 1370 — {catalog.HmiCount}");
                Check(catalog.EmptyTemplateCount == 7, $"F142: пустых шаблонов 7 — {catalog.EmptyTemplateCount}");
                Check(catalog.UnresolvedEdgeCount == 58, $"F142: неразрешённых концов 58 — {catalog.UnresolvedEdgeCount}");
                Check(catalog.Templates.Count(t => t.UnresolvedEdgeCount > 0) == 24,
                    $"F142: шаблонов с неразрешёнными концами 24 — {catalog.Templates.Count(t => t.UnresolvedEdgeCount > 0)}, " +
                    $"концов «missing»: {catalog.Templates.Sum(t => t.Edges.Count(e => e.HasMissingEnd))}");
                Check(catalog.TypesWithoutDefaultTemplate == 8,
                    $"F142: типов без шаблона по DEFPOUID — 8 ({catalog.TypesWithoutDefaultTemplate})");
                Check(catalog.PrimitiveTypeCounts.TryGetValue("20", out int c20) && c20 == 3681 &&
                      catalog.PrimitiveTypeCounts.TryGetValue("21", out int c21) && c21 == 146 &&
                      catalog.PrimitiveTypeCounts.TryGetValue("31", out int c31) && c31 == 1629 &&
                      catalog.PrimitiveTypeCounts.TryGetValue("37", out int c37) && c37 == 655,
                    "F142: разбивка по GROBJTYPE совпала с эталоном (20/21/31/37)");
            }
            else
            {
                Log($"F142: файл библиотеки отличается от эталона ({catalog.FileBytes} байт) — проверены инварианты");
                Check(catalog.Types.All(t => t.Name.Length > 0),
                    "F142: у каждого типа есть имя");
                Check(catalog.Templates.All(t => t.OwnerTypeId != 0),
                    "F142: у каждого шаблона есть тип-владелец");
            }
        }
        /// <summary>F142: перечень тех.объектов — файл сохраняется экспортом F12 (лист TEHOBJ, шапка
        /// 4 строки) и читается обратно тем же набором колонок.</summary>
        private static void TechObjectFileChecks40()
        {
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f142_{Guid.NewGuid():N}.xlsx");
            try
            {
                var service = new ScadaTechObjectService(""); // экспорт не обращается к базе
                var rows = new List<ScadaTechObjectRow>
                {
                    new()
                    {
                        Marka = "_1110_FVZ_10301B", ObjType = "BOOL", Name = "Задвижка",
                        Disc = "FVZ-10301B", Kks = "1110-FVZ-10301B", PlcName = "1000_D_SC_B01",
                        PlcAdress = "0", PlcGr = "1", Template = "простой",
                        ObjDParam = "FC2 HR1024 1", UserGroup = "[Все]\\[Все технологические]",
                        SrezControl = "1", ArhPer = "0"
                    },
                    new()
                    {
                        Marka = "_1110_MHS_00101A", ObjType = "REAL", Name = "Датчик",
                        Disc = "MHS-00101A", Kks = "1110-MHS-00101A", PlcName = "1000_D_SC_B01",
                        Template = "простой", ObjDParam = "FC3 IR2000 1"
                    }
                };
                service.Export(rows, xlsx);
                Check(File.Exists(xlsx), "F142: перечень тех.объектов сохранён экспортом F12 (лист TEHOBJ)");

                var file = new ScadaTechObjectReader().Read(xlsx);
                Check(file.Error.Length == 0 && file.SheetName == "TEHOBJ",
                    $"F142: лист TEHOBJ прочитан (ошибка: «{file.Error}»)");
                Check(file.Count == 2 && file.WithMarka == 2,
                    $"F142: строки перечня прочитаны — {file.Count} (с Маркой: {file.WithMarka})");
                Check(file.HeaderRow == 4, $"F142: шапка найдена в строке 4 — {file.HeaderRow}");
                var first = file.Rows.FirstOrDefault();
                Check(first != null && first.Marka == "_1110_FVZ_10301B" && first.ObjType == "BOOL" &&
                      first.Kks == "1110-FVZ-10301B" && first.Template == "простой",
                    "F142: колонки перечня сопоставлены по шапке (Марка/Тип объекта/KKS/Шаблон)");
                Check(first != null && first.ObjDParam == "FC2 HR1024 1" && first.PlcName == "1000_D_SC_B01",
                    "F142: Доп.параметр и контроллер прочитаны");

                var missing = new ScadaTechObjectReader().Read(Path.Combine(Path.GetTempPath(),
                    $"iosmoke_f142_absent_{Guid.NewGuid():N}.xlsx"));
                Check(missing.Error.Length > 0 && missing.Count == 0,
                    $"F142: отсутствующий файл перечня — понятная ошибка («{missing.Error}»)");
            }
            finally
            {
                try { if (File.Exists(xlsx)) File.Delete(xlsx); } catch { /* файл мог остаться открытым */ }
            }
        }
        /// <summary>F142: элементы интерфейса (меню SCADA, окно, модель) и документация.</summary>
        private static void UiAndDocChecks40()
        {
            string mainXaml = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
            Check(mainXaml.Contains("ScadaPouGenerationCommand") &&
                  mainXaml.Contains("Генерация технологических объектов на POU"),
                "F142: пункт меню SCADA «Генерация технологических объектов на POU…» добавлен");

            string mainVm = ReadRepoFile(@"IO_PJT\ViewModels\MainViewModel.cs");
            Check(mainVm.Contains("OpenScadaPouGenerationWindow") && mainVm.Contains("ScadaPouGenerationCommand"),
                "F142: команда и хук открытия окна заведены в MainViewModel");

            string mainCs = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml.cs");
            Check(mainCs.Contains("ShowScadaPouGeneration") && mainCs.Contains("TemplatePouPreviewWindow"),
                "F142: окно открывается из главного, схема — в окне предпросмотра POU");

            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Структура схемы") && win.Contains("Связи (FP/LP/PL)") &&
                  win.Contains("Тех.объекты (TEHOBJ)") && win.Contains("Состав типа (ISA)"),
                "F142: окно показывает структуру схемы, связи, состав типа и перечень тех.объектов");
            Check(win.Contains("OpenLibraryCommand") && win.Contains("OpenTechObjectsCommand") &&
                  win.Contains("ShowSchemeCommand"),
                "F142: в окне — открытие библиотеки, открытие перечня и показ схемы");

            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("ScadaLibraryService.BuildPouXml") && vm.Contains("ShowPreview") &&
                  vm.Contains("ShowSchemeForRow"),
                "F142: модель собирает схему в BufScadaPOUS и ищет тип по строке перечня");

            string svc = ReadRepoFile(@"IO_PJT\Services\ScadaLibraryService.cs");
            Check(svc.Contains("ReadSubtree") && svc.Contains("grprim") && svc.Contains("ScadaEdgeStatus.Missing"),
                "F142: разбор библиотеки потоковый (ReadSubtree), статусы концов разрешаются");
            Check(ReadRepoFile(@"IO_PJT\Services\ScadaTechObjectReader.cs").Contains("DefaultSheet"),
                "F142: чтение перечня — лист TEHOBJ по умолчанию");

            Check(AppInfo.Version == "1.63", $"F142: версия программы 1.63 — {AppInfo.Version}");

            string tz = ReadRepoFile(@"Work\ТЗ.md");
            Check(tz.Contains("F142") && tz.Contains("типов SCADA"),
                "F142: ТЗ дополнено разделом про библиотеку типов SCADA");
            string io = ReadRepoFile(@"Work\IOclass.md");
            Check(io.Contains("F142"), "F142: журнал фич IOclass.md дополнен");
            string spec = ReadRepoFile(@"IO_PJT\AI_SPEC.md");
            Check(spec.Contains("ScadaLibraryService") && spec.Contains("ScadaPouGenerationWindow"),
                "F142: AI_SPEC описывает сервис разбора и окно модуля");
        }
    }
}




