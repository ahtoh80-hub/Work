using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 19. F119: логика — только SCADA_ALGO_TEMPLATES ============

        /// <summary>F119: вид шаблона определяет хранилище — логика (нет «.DataOut[»/«.DataIn[»)
        /// живёт ТОЛЬКО в SCADA_ALGO_TEMPLATES, чтение — в DATAOUT, запись — в DATAIN;
        /// FilePath = имя файла-источника (пути не хранятся), Version/SavedAt как F81;
        /// миграция переносит легаси-логику из data-таблиц и нормализует пути.</summary>
        private static void Test19_F119LogicTemplates()
        {
            Log("=== Тест 19: F119 — логика только в SCADA_ALGO_TEMPLATES ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                string logic = SimpleLogicTemplateXml();
                string read = BitDataTemplateXml();
                string write = BitWriteDataTemplateXml();

                Check(ScadaDataOutXmlService.ClassifyTemplate(logic) == ScadaDataOutXmlService.TemplateKind.Logic,
                    "F119: логическое тело распознано (нет .DataOut[/.DataIn[)");
                Check(ScadaDataOutXmlService.ClassifyTemplate(read) == ScadaDataOutXmlService.TemplateKind.Read,
                    "F119: read-шаблон распознан (.DataOut[)");
                Check(ScadaDataOutXmlService.ClassifyTemplate(write) == ScadaDataOutXmlService.TemplateKind.Write,
                    "F119: write-шаблон распознан (.DataIn[)");

                // 1) сохранение логики в редакторе data-шаблонов → только ALGO
                var k1 = app.ModbusBlocks.SaveDataOutTemplate("TP_LOGIC", logic, @"C:\tmp\src\TP_LOGIC.xml");
                var algo = app.AlgoTemplates.LoadTemplates();
                var logical = algo.FirstOrDefault(t => t.Name == "TP_LOGIC");
                Check(k1 == ScadaDataOutXmlService.TemplateKind.Logic && logical != null,
                    "F119: логика сохранена в SCADA_ALGO_TEMPLATES");
                Check(!app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_LOGIC"),
                    "F119: в SCADA_DATAOUT_TEMPLATES логической строки нет");
                Check(logical!.FilePath == "TP_LOGIC.xml" && !logical.FilePath.Contains("\\"),
                    $"F119: FilePath = имя файла-источника без пути (факт «{logical.FilePath}»)");
                Check(logical.Version == 1 && logical.SavedAt.Length > 0,
                    $"F119: Version/SavedAt заполнены (v{logical.Version}, {logical.SavedAt})");
                Check(logical.Mode == "Tagname",
                    $"F119.8: у логического шаблона режим по умолчанию Tagname (факт «{logical.Mode}»)");

                // 2) повторное сохранение → Version+1, без дубля
                app.ModbusBlocks.SaveDataOutTemplate("TP_LOGIC", logic, "");
                algo = app.AlgoTemplates.LoadTemplates();
                var logical2 = algo.FirstOrDefault(t => t.Name == "TP_LOGIC");
                Check(logical2!.Version == 2 && algo.Count(t => t.Name == "TP_LOGIC") == 1,
                    $"F119: повторное сохранение — версия+1, одна строка (v{logical2.Version})");
                Check(logical2.FilePath == "TP_LOGIC.xml",
                    "F119: пустой источник сохраняет прежнее имя файла-источника");

                // 3) read/write — в своих таблицах, без ALGO
                app.ModbusBlocks.SaveDataOutTemplate("TP_READ", read, "");
                app.ModbusBlocks.SaveDataInTemplate("TP_WRITE", write, "");
                Check(app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_READ") &&
                      !app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_READ"),
                    "F119: read-шаблон — только SCADA_DATAOUT_TEMPLATES");
                Check(app.ModbusBlocks.LoadDataOutTemplates()
                          .First(t => t.Name == "TP_READ").Mode == "Адрес",
                    "F119.8: у data-шаблона режим по умолчанию «Адрес»");
                // F119.8: режим можно изменить и он сохраняется в БД
                app.Templates.SaveTemplateMode(ScadaDataOutXmlService.TemplateKind.Logic,
                    "TP_LOGIC", "Адрес");
                Check(app.AlgoTemplates.LoadTemplates()
                          .First(t => t.Name == "TP_LOGIC").Mode == "Адрес",
                    "F119.8: режим логического шаблона изменён на «Адрес» и сохранён");
                app.Templates.SaveTemplateMode(ScadaDataOutXmlService.TemplateKind.Logic,
                    "TP_LOGIC", "Tagname");
                // F119.9: data-шаблон не может быть Tagname — сохраняется «Адрес»
                app.Templates.SaveTemplateMode(ScadaDataOutXmlService.TemplateKind.Read,
                    "TP_READ", "Tagname");
                Check(app.ModbusBlocks.LoadDataOutTemplates()
                          .First(t => t.Name == "TP_READ").Mode == "Адрес",
                    "F119.9: Tagname у data-шаблона нормализуется в «Адрес»");
                Check(app.ModbusBlocks.LoadDataInTemplates().Any(t => t.Name == "TP_WRITE") &&
                      !app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_WRITE"),
                    "F119: write-шаблон — только SCADA_DATAIN_TEMPLATES");

                // 4) логика через SaveDataInTemplate → в ALGO, не в DATAIN
                app.ModbusBlocks.SaveDataInTemplate("TP_LOGIC_IN", logic, "");
                Check(app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_LOGIC_IN") &&
                      !app.ModbusBlocks.LoadDataInTemplates().Any(t => t.Name == "TP_LOGIC_IN"),
                    "F119: логика не попадает в SCADA_DATAIN_TEMPLATES");

                // 4.1) F119.1: маппинг объектов логики — собственный scope «logic»
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeLogic, "TP_LOGIC_IN", new[]
                {
                    new MbTemplateVar { Var = "SRC_TAG", IoColumn = "{M_Marka}" },
                    new MbTemplateVar { Var = "DST_TAG", Literal = "LOOP" }
                });
                var logicVars = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeLogic, out _);
                var outVars = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out _);
                Check(logicVars.TryGetValue("TP_LOGIC_IN", out var logicRows) && logicRows.Count == 2 &&
                      !outVars.ContainsKey("TP_LOGIC_IN"),
                    "F119.1: маппинг логики хранится в scope «logic» (в dataout его нет)");

                // 4.2) сохранение/пересохранение шаблона переносит маппинг в скоуп своего вида
                app.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeDataOut, "TP_MOVE",
                    new[] { new MbTemplateVar { Var = "SRC_TAG", IoColumn = "{M_Marka}" } });
                app.ModbusBlocks.SaveDataOutTemplate("TP_MOVE", logic, "");
                var movedLogic = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeLogic, out _);
                var movedOut = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out _);
                Check(movedLogic.ContainsKey("TP_MOVE") && !movedOut.ContainsKey("TP_MOVE"),
                    "F119.1: сохранение логики переносит маппинг dataout → logic");
                app.ModbusBlocks.SaveDataOutTemplate("TP_MOVE", read, "");
                var movedLogic2 = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeLogic, out _);
                var movedOut2 = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out _);
                Check(movedOut2.ContainsKey("TP_MOVE") && !movedLogic2.ContainsKey("TP_MOVE"),
                    "F119.1: пересохранение как чтение возвращает маппинг logic → dataout");

                // 5) пересохранение логики как read → строка уходит из ALGO
                app.ModbusBlocks.SaveDataOutTemplate("TP_LOGIC", read, "");
                Check(!app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_LOGIC") &&
                      app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_LOGIC"),
                    "F119: шаблон перестал быть логикой — перенесён в DATAOUT, из ALGO удалён");

                // 6) F65: сохранение read-тела из окна алгоритмов → в DATAOUT
                var k6 = app.AlgoTemplates.SaveTemplate(new AlgoTemplate
                { Name = "TP_FROM_ALGO", Body = read, FilePath = @"D:\x\TP_FROM_ALGO.xml" });
                Check(k6 == ScadaDataOutXmlService.TemplateKind.Read &&
                      app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_FROM_ALGO") &&
                      !app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_FROM_ALGO"),
                    "F119: окно F65 маршрутизирует не-логику в data-хранилище");

                // 7) миграция легаси: логическая строка в DATAOUT с полным путём
                InsertDataOutRow(db, "TP_LEGACY", logic, @"C:\old\TP_LEGACY.xml", 7, "2026.11.20 10:00");
                InsertVarRow(db, "dataout", "TP_LEGACY", "SRC_TAG", "{M_Marka}");
                var migr = app.Templates.MigrateLogicTemplates();
                var legacy = app.AlgoTemplates.LoadTemplates().FirstOrDefault(t => t.Name == "TP_LEGACY");
                Check(migr.Moved == 1 && legacy != null &&
                      !app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_LEGACY"),
                    $"F119: миграция перенесла легаси-логику в ALGO (moved {migr.Moved})");
                Check(legacy != null && legacy.Version == 7 && legacy.SavedAt == "2026.11.20 10:00" &&
                      legacy.FilePath == "TP_LEGACY.xml",
                    $"F119: миграция сохранила Version/SavedAt и путь-имя ({legacy?.Version}, {legacy?.SavedAt}, {legacy?.FilePath})");
                var legacyVars = app.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeLogic, out _);
                Check(migr.ScopeMoved >= 1 && legacyVars.ContainsKey("TP_LEGACY"),
                    $"F119.1: миграция перенесла маппинг легаси-логики в scope logic (строк {migr.ScopeMoved})");
                var again = app.Templates.MigrateLogicTemplates();
                Check(again.Moved == 0 && again.Normalized == 0 && again.Stamped == 0 &&
                      again.ScopeMoved == 0,
                    "F119: повторная миграция идемпотентна");

                // 8) удаление — из всех хранилищ
                int del = app.Templates.Delete("TP_LEGACY");
                Check(del > 0 && !app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_LEGACY"),
                    "F119: удаление шаблона чистит хранилища");

                // 9) VM: логика видна в перечне/ComboBox Typno, тело читается из ALGO
                var app2 = new AppServices(db);
                var vm = new ScadaModbusBlocksViewModel(app2);
                Check(vm.AlgoTemplates.Count > 0 &&
                      vm.DataTemplates.Any(r => r.IsLogic && r.Name == "TP_LOGIC_IN"),
                    $"F119: перечень «Data-шаблоны» показывает логику из ALGO ({vm.AlgoTemplates.Count})");
                Check(vm.DataOutTemplateNames.Contains("TP_LOGIC_IN"),
                    "F119: имя логики доступно правилу Typno «Шаблон привязок»");
                string txt = ScadaModbusBlocksViewModel.BuildDataTemplatesText(
                    new[] { "TYPNO_X" },
                    new[] { new MbTypnoMapRule { Typno = "TYPNO_X", Exemplar = "LOGIC", Template = "TP_LOGIC_IN" } },
                    Array.Empty<MbDataOutTemplate>(), "статус", vm.AlgoTemplates);
                Check(txt.Contains("[логика, SCADA_ALGO_TEMPLATES]"),
                    $"F119: статус data-шаблонов указывает источник логики ({txt})");
                // F119.4: правило Typno на шаблон ЗАПИСИ (выходной сигнал → DataIn мастера)
                string txtWrite = ScadaModbusBlocksViewModel.BuildDataTemplatesText(
                    new[] { "AOR16" },
                    new[] { new MbTypnoMapRule { Typno = "AOR16", Exemplar = "INT", Template = "TP_WRITE" } },
                    Array.Empty<MbDataOutTemplate>(), "статус", Array.Empty<AlgoTemplate>(),
                    new[] { new MbDataInTemplate { Name = "TP_WRITE", Body = write, Version = 1, SavedAt = "2026.12.01 12:00" } });
                Check(txtWrite.Contains("[запись, SCADA_DATAIN_TEMPLATES]") && !txtWrite.Contains("не найден"),
                    $"F119.4: правило на шаблон записи находит SCADA_DATAIN_TEMPLATES ({txtWrite})");
                string txtMissing = ScadaModbusBlocksViewModel.BuildDataTemplatesText(
                    new[] { "AOR16" },
                    new[] { new MbTypnoMapRule { Typno = "AOR16", Exemplar = "INT", Template = "NO_SUCH" } },
                    Array.Empty<MbDataOutTemplate>(), "статус", Array.Empty<AlgoTemplate>(),
                    Array.Empty<MbDataInTemplate>());
                Check(txtMissing.Contains("не найден") && txtMissing.Contains("SCADA_DATAIN_TEMPLATES") &&
                      txtMissing.Contains("SCADA_DATAOUT_TEMPLATES") && txtMissing.Contains("SCADA_ALGO_TEMPLATES"),
                    $"F119.4: «не найден» перечисляет все три хранилища ({txtMissing})");
                string txtUnmapped = ScadaModbusBlocksViewModel.BuildDataTemplatesText(
                    new[] { "AOR16" },
                    new[] { new MbTypnoMapRule { Typno = "AOR16", Exemplar = "INT", Template = "TP_WRITE" } },
                    Array.Empty<MbDataOutTemplate>(), "статус",
                    new[] { new AlgoTemplate { Name = "UNMAPPED_LOGIC", Body = logic } },
                    new[] { new MbDataInTemplate { Name = "TP_WRITE", Body = write, Version = 1, SavedAt = "" } });
                Check(txtUnmapped.Contains("логика без правила") && txtUnmapped.Contains("UNMAPPED_LOGIC"),
                    $"F119.6: статус предупреждает о логике без правила Typno ({txtUnmapped})");

                // 10.2) F119.5: правила Typno ограничивают логические шаблоны (нет наложения)
                string logicB = logic.Replace("SRC_TAG", "SRC_B").Replace("DST_TAG", "DST_B");
                string logicG = logic.Replace("SRC_TAG", "GLOBAL_SRC").Replace("DST_TAG", "GLOBAL_DST");
                var namedGen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LOGIC"] = logic, ["LOGIC_B"] = logicB
                };
                var rulesGen = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
                {
                    ["ANY_T"] = new List<(string, string, string)> { ("LOGIC", "", "logic") },
                    ["OTHER_T"] = new List<(string, string, string)> { ("LOGIC_B", "", "logic") }
                };
                var svcGen = new ScadaDataOutXmlService();
                string genXml = svcGen.WriteMulti(SimpleLogicPackets(), logic,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), typnoMap: rulesGen, namedTemplates: namedGen,
                    dataVarsTemplateKey: "");
                Check(genXml.Contains("SRC_TAG") && !genXml.Contains("SRC_B"),
                    "F119.5: логика, привязанная к другому Typno, не накладывается на файл");
                namedGen["GLOBAL"] = logicG;
                string genXml2 = svcGen.WriteMulti(SimpleLogicPackets(), logic,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), typnoMap: rulesGen, namedTemplates: namedGen,
                    dataVarsTemplateKey: "");
                Check(genXml2.Contains("SRC_TAG") && !genXml2.Contains("GLOBAL_SRC") &&
                      !genXml2.Contains("SRC_B"),
                    "F119.6: логика без правила Typno не применяется (строгая привязка)");
                // Проверка по УНИКАЛЬНЫМ ЗНАЧЕНИЯМ (имена объектов шаблона ничего не значат):
                // каждому объекту шаблона — литерал-маркер; в XML должен быть маркер ТОЛЬКО
                // применённого шаблона.
                var varsGen = new Dictionary<string, IReadOnlyDictionary<string,
                    (string IoColumn, string Literal, string BitMode, string BitNo)>>
                {
                    ["LOGIC"] = new Dictionary<string, (string, string, string, string)>
                    {
                        ["SRC_TAG"] = ("", "MARK_LOGIC", "", ""),
                        ["DST_TAG"] = ("", "MARK_LOGIC", "", "")
                    },
                    ["LOGIC_B"] = new Dictionary<string, (string, string, string, string)>
                    {
                        ["SRC_B"] = ("", "MARK_LOGIC_B", "", ""),
                        ["DST_B"] = ("", "MARK_LOGIC_B", "", "")
                    },
                    ["GLOBAL"] = new Dictionary<string, (string, string, string, string)>
                    {
                        ["GLOBAL_SRC"] = ("", "MARK_GLOBAL", "", ""),
                        ["GLOBAL_DST"] = ("", "MARK_GLOBAL", "", "")
                    }
                };
                string genMark = svcGen.WriteMulti(SimpleLogicPackets(), logic,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), typnoMap: rulesGen, namedTemplates: namedGen,
                    dataVars: varsGen, dataVarsTemplateKey: "");
                Check(genMark.Contains("MARK_LOGIC") && !genMark.Contains("MARK_LOGIC_B") &&
                      !genMark.Contains("MARK_GLOBAL"),
                    "F119.6: по маркерам значений в XML только цепочка правила (имена объектов не важны)");

                // 10.3) F119.7: логика — по ЗАПИСЯМ IO_LIST (адрес Modbus не используется)
                static IoPoint Pt(string tag, string typno) => new()
                {
                    Identification = new Identification { Tag = tag, Typno = typno, IoType = "BOOL" },
                    Modbus = new Modbus { SlaveStation = "ST1", PlcTag = "" } // адреса нет
                };
                static IoPoint PtWithStation(string tag, string typno, string st) => new()
                {
                    Identification = new Identification { Tag = tag, Typno = typno, IoType = "BOOL" },
                    Modbus = new Modbus { SlaveStation = st, PlcTag = "" } // адреса нет
                };
                var pts = new List<IoPoint>
                {
                    Pt("TAG_A1", "DIR_BOOL"), Pt("TAG_A2", "DIR_BOOL"),
                    Pt("TAG_B1", "DOR16_BIT"), Pt("TAG_C1", "AIR32")
                };
                var logicMap = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
                {
                    ["DIR_BOOL"] = new() { ("LOGIC", "", "logic") },
                    ["DOR16_BIT"] = new() { ("LOGIC_B", "", "logic") },
                    ["AIR32"] = new() { ("READ_TPL", "", "") }
                };
                var built = ScadaModbusBlocksViewModel.BuildLogicPackets(pts, logicMap,
                    new[] { "LOGIC", "LOGIC_B" });
                Check(built.Count == 2,
                    $"F119.7: логический проход — файл на (Typno, шаблон), без адресов (факт {built.Count})");
                var dirPkt = built.FirstOrDefault(x => x.Typno == "DIR_BOOL");
                Check(dirPkt.Packet != null && dirPkt.Template == "LOGIC" &&
                      dirPkt.Packet.Bindings.Count == 2,
                    "F119.7: цепочка на КАЖДУЮ запись IO_LIST с Typno (2 записи DIR_BOOL → 2 привязки)");
                Check(built.All(x => x.Typno != "AIR32"),
                    "F119.7: шаблоны чтения не попадают в логический проход по записям");
                // F119.10: имя POU логического файла — токены {ИмяКолонки}/{Typno} разрешаются
                Check(dirPkt.Packet != null &&
                      dirPkt.Packet.ColumnValues.TryGetValue("M_SlaveStation", out var cvSt) &&
                      cvSt == "ST1" &&
                      dirPkt.Packet.ColumnValues.TryGetValue("Typno", out var cvTn) &&
                      cvTn == "DIR_BOOL",
                    "F119.10: логический пакет несёт колонки записей (M_SlaveStation, Typno)");
                var pouSettings = new ScadaMbGenSettings
                { DataOutPouNamePattern = "MB_{M_SlaveStation}_data_{Typno}" };
                var pouMap = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
                {
                    ["DIR_BOOL"] = new() { ("LOGIC", "", "logic") }
                };
                string pouXml = svcGen.WriteMulti(new[] { dirPkt.Packet! }, logic,
                    new Dictionary<string, (int CardId, string Iv)>(), pouSettings,
                    new List<string>(), typnoMap: pouMap,
                    namedTemplates: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    { ["LOGIC"] = logic });
                Check(pouXml.Contains("NAME=\"MB_ST1_data_DIR_BOOL\"") &&
                      !pouXml.Contains("M_SlaveStation") && !pouXml.Contains("_data_Typno"),
                    "F119.10: имя POU логики — данные подставлены (MB_{M_SlaveStation}_data_{Typno})");
                // F119.8: галочка «только по контроллерам» — 1 пакет (файл) на контроллер
                var ptsCtrl = new List<IoPoint>
                {
                    PtWithStation("TAG_S1", "DIR_BOOL", "ST1"),
                    PtWithStation("TAG_S2", "DIR_BOOL", "ST2")
                };
                var byStation = ScadaModbusBlocksViewModel.BuildLogicPackets(ptsCtrl, logicMap,
                    new[] { "LOGIC" });
                var byCtrl = ScadaModbusBlocksViewModel.BuildLogicPackets(ptsCtrl, logicMap,
                    new[] { "LOGIC" }, byControllerOnly: true);
                Check(byStation.Count == 2 && byCtrl.Count == 1 &&
                      byCtrl[0].Packet.Bindings.Count == 2,
                    "F119.8: «только по контроллерам» — один файл на контроллер, записи всех станций");
                Check(ScadaModbusBlocksViewModel.TemplateModeOf("", true) == "Tagname" &&
                      ScadaModbusBlocksViewModel.TemplateModeOf("", false) == "Адрес" &&
                      ScadaModbusBlocksViewModel.TemplateModeOf("Адрес/бит", true) == "Адрес",
                    "F119.8/F119.9: режим шаблона — только Адрес/Tagname («Адрес/бит» — у объекта)");
                Check(vm.TemplateModes.Length == 2,
                    "F119.9: у шаблона два режима (Адрес, Tagname)");

                // F119.9: Tagname-генерация не применяет битовую привязку объектов
                string logicBit = logic.Replace("SRC_TAG", "Bit0");
                var bitVars = new Dictionary<string, IReadOnlyDictionary<string,
                    (string IoColumn, string Literal, string BitMode, string BitNo)>>
                {
                    ["LOGIC"] = new Dictionary<string, (string, string, string, string)>
                    {
                        ["Bit0"] = ("", "", "Адрес/бит", "0"),
                        ["DST_TAG"] = ("", "", "", "")
                    }
                };
                var bitPkts = SimpleLogicPackets();
                bitPkts[0].Bindings[0].ColumnValues["M_Bit"] = "0";
                bitPkts[0].Bindings[0].ColumnValues["M_Marka"] = "MARKA0";
                var namedBit = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                { ["LOGIC"] = logicBit };
                string xBitNormal = svcGen.WriteMulti(bitPkts, logicBit,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), typnoMap: null, namedTemplates: namedBit,
                    dataVars: bitVars, dataVarsTemplateKey: "LOGIC");
                string xBitTag = svcGen.WriteMulti(bitPkts, logicBit,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), typnoMap: null, namedTemplates: namedBit,
                    dataVars: bitVars, dataVarsTemplateKey: "LOGIC", noBitBinding: true);
                Check(xBitNormal.Contains("MARKA0") && !xBitTag.Contains("MARKA0") &&
                      xBitTag.Contains("Bit0"),
                    "F119.9: Tagname-генерация игнорирует битовые режимы объектов (noBitBinding)");
                // F135: тело логического шаблона разбирается тем же парсером, что и генерация
                // («Проверить» выбранной строки; основного data-шаблона больше нет)
                vm.SelectedDataTemplate = vm.DataTemplates.First(r =>
                    string.Equals(r.Name, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase));
                vm.CheckSelectedDataTemplateCommand.Execute(null);
                Check((vm.DataCheckText ?? "").Contains("Проверка «TP_LOGIC_IN»") &&
                      !(vm.DataCheckText ?? "").Contains("ОШИБКА"),
                    $"F119: логический шаблон разбирается парсером генерации ({vm.DataCheckText})");

                // F119.9: у Tagname-шаблона режим объектов пустой и недоступен
                var tagObjRows = vm.DataTemplateVars
                    .Where(r => string.Equals(r.TemplateName, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Check(tagObjRows.Count > 0 && tagObjRows.All(r => r.BitMode.Length == 0 && !r.ModeEditable),
                    "F119.9: у Tagname-шаблона режим объектов пустой и недоступен");
                var tplRow = vm.DataTemplates.First(r =>
                    string.Equals(r.Name, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase));
                tplRow.Mode = "Адрес";
                vm.SaveTemplateMode(tplRow);
                var addrObjRows = vm.DataTemplateVars
                    .Where(r => string.Equals(r.TemplateName, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Check(addrObjRows.Count > 0 && addrObjRows.All(r => r.ModeEditable && r.BitMode.Length > 0),
                    "F119.9: режим «Адрес» возвращает объектам «Адрес»/«Адрес/бит»");
                tplRow = vm.DataTemplates.First(r =>
                    string.Equals(r.Name, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase));
                tplRow.Mode = "Tagname";
                vm.SaveTemplateMode(tplRow);
                var tagObjRows2 = vm.DataTemplateVars
                    .Where(r => string.Equals(r.TemplateName, "TP_LOGIC_IN", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Check(tagObjRows2.Count > 0 && tagObjRows2.All(r => r.BitMode.Length == 0 && !r.ModeEditable),
                    "F119.9: возврат в Tagname снова очищает режим объектов");

                // 10) F119.1: команда «Сохранить маппинг объектов» пишет логику в scope «logic»
                app2.ModbusBlocks.SaveTemplateVars(ScadaTemplateStore.ScopeLogic, "TP_LOGIC_IN",
                    Array.Empty<MbTemplateVar>());
                vm.FillDataTemplateVarsCommand.Execute(null);
                vm.SaveDataTemplateVarsCommand.Execute(null);
                var vmLogicVars = app2.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeLogic, out _);
                var vmOutVars = app2.ModbusBlocks.LoadTemplateVarsAll(ScadaTemplateStore.ScopeDataOut, out _);
                bool vmHasLogic = vmLogicVars.TryGetValue("TP_LOGIC_IN", out var vmRows) && vmRows.Count > 0;
                Check(vmHasLogic && !vmOutVars.ContainsKey("TP_LOGIC_IN"),
                    $"F119.1: «Сохранить маппинг объектов» пишет логику в scope logic (строк {(vmRows?.Count ?? 0)})");
                Check(vmHasLogic && vmRows!.All(v => string.IsNullOrWhiteSpace(v.BitMode)),
                    "F119.9: маппинг Tagname-шаблона сохраняется без режима объекта");

                // 10.1) F135: шаблон привязок задаётся ТОЛЬКО правилом Typno — правило без
                // шаблона цепочку не строит (привязка остаётся простой) + предупреждение
                var strictWarn = new List<string>();
                var rulesNoTpl = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
                {
                    ["ANY_T"] = new List<(string, string, string)> { ("", "", "") }
                };
                string strictXml = svcGen.WriteMulti(SimpleLogicPackets(), logic,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    strictWarn, typnoMap: rulesNoTpl, namedTemplates: namedGen,
                    dataVarsTemplateKey: "", allowDefaultTemplate: false);
                Check(!strictXml.Contains("SRC_TAG") &&
                      strictWarn.Any(w => w.StartsWith("F135:", StringComparison.Ordinal)),
                    "F135: правило Typno без шаблона не клонирует цепочку (привязка без шаблона)");
                var strictWarn2 = new List<string>();
                string strictXml2 = svcGen.WriteMulti(SimpleLogicPackets(), logic,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    strictWarn2, typnoMap: new Dictionary<string, List<(string, string, string)>>(),
                    namedTemplates: namedGen, dataVarsTemplateKey: "", allowDefaultTemplate: false);
                Check(!strictXml2.Contains("SRC_TAG") &&
                      strictWarn2.Any(w => w.Contains("не сопоставлен")),
                    "F135: без правила Typno привязка пропускается (привязка без шаблона)");

                // 11) F119.2/F134: остаток кода редактора разово переносится в именованный шаблон,
                // а удалённое имя в настройках не воскрешается и очищается при сохранении
                string db2 = NewDbPath();
                try
                {
                    CreateDb(db2);
                    var app3 = new AppServices(db2);
                    // состояние «после удаления»: тело осталось в легаси-строке редактора
                    app3.ModbusBlocks.SaveInlineTemplate(
                        ModbusBlockPlannerService.InlineDataOutTemplateName, logic);
                    var vm3 = new ScadaModbusBlocksViewModel(app3);
                    Check(!app3.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TP_GONE") &&
                          !app3.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TP_GONE"),
                        "F119.2: открытие окна не создаёт заново удалённый шаблон");
                    var migrated = app3.AlgoTemplates.LoadTemplates()
                        .FirstOrDefault(t => t.Name.StartsWith("Из_редактора_data_", StringComparison.Ordinal));
                    Check(migrated != null && migrated.Body.Contains("SRC_TAG"),
                        $"F134: остаток кода редактора перенесён в шаблон «{migrated?.Name}» (ALGO)");
                    Check(string.IsNullOrWhiteSpace(app3.ModbusBlocks.LoadInlineTemplate(
                              ModbusBlockPlannerService.InlineDataOutTemplateName)),
                        "F134: легаси-строка SCADA_MB_TEMPLATE «dataout» очищена после переноса");
                    Check((vm3.TemplateMigrationNote ?? "").Contains("Typno"),
                        $"F135: перенос сообщает, что шаблон назначается правилом Typno ({vm3.TemplateMigrationNote})");
                    vm3.SaveSettingsCommand.Execute(null);
                    Check(app3.AlgoTemplates.LoadTemplates().Count(t => t.Name == "TP_GONE") == 0,
                        "F119.2: сохранение настроек не «воскрешает» удалённый шаблон");
                }
                finally { DeleteDb(db2); }
            }
            finally { DeleteDb(db); }
        }

        /// <summary>F119.1: вставить строку маппинга в SCADA_TEMPLATE_VARS (легаси-строка).</summary>
        private static void InsertVarRow(string db, string scope, string templateName, string var,
            string ioColumn)
        {
            using var cn = new OleDbConnection(DbProbe.ConnStr(db));
            cn.Open();
            using var cmd = new OleDbCommand(
                $"INSERT INTO [{Schema.ScadaTemplateVarsTable}] " +
                "([Scope],[TemplateName],[Var],[IoColumn]) VALUES (?,?,?,?)", cn);
            OleDbArgs.Add(cmd, scope);
            OleDbArgs.Add(cmd, templateName);
            OleDbArgs.Add(cmd, var);
            OleDbArgs.Add(cmd, ioColumn);
            cmd.ExecuteNonQuery();
        }

        /// <summary>F119: вставить строку в SCADA_DATAOUT_TEMPLATES «как легаси» (полный путь).</summary>
        private static void InsertDataOutRow(string db, string name, string body, string filePath,
            int version, string savedAt)
        {
            using var cn = new OleDbConnection(DbProbe.ConnStr(db));
            cn.Open();
            using var cmd = new OleDbCommand(
                $"INSERT INTO [{Schema.ScadaDataOutTemplatesTable}] " +
                "([Name],[Body],[FilePath],[Version],[SavedAt]) VALUES (?,?,?,?,?)", cn);
            OleDbArgs.Add(cmd, name);
            OleDbArgs.Add(cmd, body);
            OleDbArgs.Add(cmd, filePath);
            OleDbArgs.Add(cmd, version);
            OleDbArgs.Add(cmd, savedAt);
            cmd.ExecuteNonQuery();
        }
    }
}
