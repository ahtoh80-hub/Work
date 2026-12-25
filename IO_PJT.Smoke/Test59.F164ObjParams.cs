using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    /// <summary>F164: обновление шкал и уставок в XML тех. объектов (кодек INITIALVALUE,
    /// каталог типов ISA, правила по шаблонам, привязка по Марке, запись XML без изменения
    /// структуры, настройки/правила в БД).</summary>
    public static partial class Program
    {
        private const string Ad3IvReady =
            "2(0),-1000,17383,-1000.0,0.0,0.0,4(0.0),17383.0,0.0,T#0ms,2(FALSE),0.0,FALSE,0,0.0," +
            "0,0,0.0,3(FALSE),0.0,0,T#0ms,3(0.0),D#1970-01-01,FALSE,0";

        private const string AdrIvReady =
            "0.0,FALSE,0.0,FALSE,0.0,FALSE,0.0,T#0ms,FALSE,0.0,0,3(FALSE),0.0,2(FALSE),TRUE," +
            "3((FALSE,T#0ms)),T#0ms,0,0.0";

        private static void Test59_F164ObjParams()
        {
            // ===== кодек упакованного INITIALVALUE =====
            Check(ScadaIsaInitValue.TryParse(Ad3IvReady, out var ad3, out string? err1),
                $"F164: строка AD3_v2 разобрана (ошибка: «{err1}»)");
            Check(ad3.FieldCount == 35, $"F164: AD3_v2 — 35 позиций (получено {ad3.FieldCount})");
            Check(ad3.Render() == Ad3IvReady, "F164: AD3_v2 — обратная сборка без изменений (round-trip)");
            Check(ad3.GetRaw(4) == "-1000.0" && ad3.GetRaw(11) == "17383.0",
                $"F164: чтение полей — IN0={ad3.GetRaw(4)}, IN100={ad3.GetRaw(11)}");
            Check(ad3.GetRaw(13) == "T#0ms" && ad3.GetRaw(32) == "D#1970-01-01",
                "F164: TIME/DATE читаются как в файле");

            Check(ad3.TrySetRaw(9, "1000.00", out string? err2),
                $"F164: запись PAv (ошибка: «{err2}»)");
            string updated = ad3.Render();
            Check(updated.Contains("1000.00"), $"F164: новое значение в строке: {updated}");
            Check(ScadaIsaInitValue.TryParse(updated, out var ad3b, out _) && ad3b.FieldCount == 35,
                "F164: после правки повтор развёрнут и число позиций сохранено (35)");
            Check(ad3b.GetRaw(9) == "1000.00" && ad3b.GetRaw(11) == "17383.0" &&
                  ad3b.GetRaw(8) == "0.0",
                "F164: правка не сдвинула соседние позиции");

            Check(ScadaIsaInitValue.TryParse(AdrIvReady, out var adr, out string? err3),
                $"F164: строка ADR_v3 разобрана (ошибка: «{err3}»)");
            Check(adr.FieldCount == 27, $"F164: ADR_v3 — 27 значений (21 скаляр + 3 структуры T_out по 2), получено {adr.FieldCount}");
            Check(adr.Render() == AdrIvReady, "F164: ADR_v3 — round-trip с кортежами 3((FALSE,T#0ms))");
            Check(!adr.TrySetRaw(18, "1", out string? err4) && !string.IsNullOrEmpty(err4),
                $"F164: запись внутрь структуры Tnes1 запрещена и объяснена: «{err4}»");

            Check(!ScadaIsaInitValue.TryParse("2(0),", out var bad, out string? err5) || bad.FieldCount == 2,
                $"F164: строка с пустым элементом устойчива: «{err5}»");
            Check(ScadaIsaInitValue.TryParse("", out var empty, out _) && empty.IsEmpty,
                "F164: пустое INITIALVALUE — пустое значение, не ошибка");

            // ===== каталог типов ISA =====
            var catalog = ScadaIsaTypeCatalog.BuiltIn();
            Check(catalog.TryGet("AD3_v2", out var ad3def) && ad3def.SlotCount == 35,
                $"F164: сид каталога — AD3_v2 с 35 позициями ({ad3def?.SlotCount})");
            Check(ad3def!.IndexOf("IN0") == 4 && ad3def.IndexOf("An") == 5 &&
                  ad3def.IndexOf("PAn") == 6 && ad3def.IndexOf("PAv") == 9 &&
                  ad3def.IndexOf("Av") == 10 && ad3def.IndexOf("IN100") == 11,
                "F164: индексы полей AD3_v2 — IN0/An/PAn/PAv/Av/IN100 = 4/5/6/9/10/11");
            Check(ad3def.Fields.Any(f => f.ShortName == "АН") &&
                  ad3def.Fields.Any(f => f.ShortName == "ПАН") &&
                  ad3def.Fields.Any(f => f.ShortName == "ПН") &&
                  ad3def.Fields.Any(f => f.ShortName == "ПВ") &&
                  ad3def.Fields.Any(f => f.ShortName == "ПАВ") &&
                  ad3def.Fields.Any(f => f.ShortName == "АВ") &&
                  ad3def.Fields.Any(f => f.ShortName == "Сигн") &&
                  ad3def.Fields.Any(f => f.ShortName == "ШкН" && f.Name == "IN0") &&
                  ad3def.Fields.Any(f => f.ShortName == "ШкВ" && f.Name == "IN100"),
                    "F164.1: обозначения AD3_v2 по спецификации заказчика (ШкН/АН/ПАН/ПН/ПВ/ПАВ/АВ/ШкВ/Сигн)");
            Check(catalog.TryGet("ADR_v3", out var adrdef) && adrdef.SlotCount == 27,
                $"F164: сид каталога — ADR_v3 с 27 значениями ({adrdef?.SlotCount})");
            Check(adrdef!.IndexOf("Tnes1") == null && adrdef.IndexOf("Koff3") == 17,
                "F164: структура T_out — не скалярная позиция; Koff3 = 17");
            Check(adrdef.Slots.Any(s => s.Name == "Tnes1.q") && adrdef.Slots.Any(s => s.Name == "Tnes1.et"),
                "F164: структура T_out развёрнута в Tnes1.q/Tnes1.et (позиции IV)");
            Check(catalog.TryGet("REAL", out var realDef) && realDef.IndexOf("Value") == 0,
                "F164: простая карта REAL — одна позиция (индекс 0)");

            string tacs = Path.Combine("C:\\_ScadaV\\DefTypes");
            var tacsFiles = Directory.Exists(tacs)
                ? Directory.GetFiles(tacs, "TACSfbl_all_TENIX-CPU715_v.1.1.35.txt", SearchOption.AllDirectories)
                : Array.Empty<string>();
            if (tacsFiles.Length > 0)
            {
                var fileCatalog = ScadaIsaTypeCatalog.LoadFile(tacsFiles[0]);
                bool okAd3 = fileCatalog.TryGet("AD3_v2", out var f3) && f3.SlotCount == 35;
                bool okAdr = fileCatalog.TryGet("ADR_v3", out var fr) && fr.SlotCount == 27;
                Check(okAd3, $"F164: файл TACSfbl — AD3_v2 35 позиций ({f3?.SlotCount})");
                Check(okAdr, $"F164: файл TACSfbl — ADR_v3 27 значений ({fr?.SlotCount})");
                Check(fileCatalog.Count > 50, $"F164: из файла прочитано типов: {fileCatalog.Count}");
            }
            else
            {
                Log("F164: файл TACSfbl не найден — проверка импорта каталога пропущена (сид работает)");
            }

            F164BuildAndWrite();
            F164Store();
            F164RealFile();
            F164DocsAndUi();
        }

        /// <summary>Синтетический объект AD3: реальная строка INITIALVALUE, марка «_TEST_101».</summary>
        private static string MakeF164Xml(string marka, string template = "ADR+AD3+HLB")
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                   "<root>\n" +
                   $"  <TEHOBJ CARDID=\"1\" MARKA=\"{marka}\" OBJTYPENAME=\"AD3_v2\" NAME=\"Тест\" " +
                   "DISC=\"TEST-101\" OBJSIGN=\"\" OBJNUMBER=\"\" PLC_VARNAME=\"\" ARH_PER=\"0\" " +
                   "KKS=\"TEST-101\" OBJDPARAM=\"\" SREZCONTROL=\"1\" KLASSNAME=\"\" EVKLASSNAME=\"\" " +
                   "PLCNAME=\"\" PLC_ADRESS=\"0\" PLC_GR=\"1\" RESOURCENUM=\"1\" " +
                   $"TEMPLATENAME=\"{template}\">\n" +
                   "    <PARAMS>\n" +
                   "      <PARAM PARAMID=\"1\" PARAMNAME=\"[]AD_ШкН\" S0=\"0\" S100=\"100\" M=\"1\" " +
                   "PLC_VARNAME=\"\" ED_IZM=\"\" ARH_APP=\"-1\" DISC=\"\" INITIALVALUE=\"\" KA=\"1\" KB=\"0\"/>\n" +
                   "      <PARAM PARAMID=\"2\" PARAMNAME=\"[]AD_ШкВ\" S0=\"0\" S100=\"100\" M=\"1\" " +
                   "PLC_VARNAME=\"\" ED_IZM=\"\" ARH_APP=\"-1\" DISC=\"\" INITIALVALUE=\"\" KA=\"1\" KB=\"0\"/>\n" +
                   "    </PARAMS>\n" +
                   "    <ISACARDS>\n" +
                   $"      <IsaCard TEMPLATEPREFIX=\"\" TYPENAME=\"AD3_V2\" DISC=\"\" INITIALVALUE=\"{Ad3IvReady}\" " +
                   "ISRETAIN=\"1\" SSIZE=\"\"/>\n" +
                   "    </ISACARDS>\n" +
                   "  </TEHOBJ>\n" +
                   "</root>\n";
        }

        private static IoPoint MakeF164Point()
        {
            var p = MakePoint("TEST-101", "Аналоговый", "Уровень");
            p.Ranges = new Ranges
            {
                Primary = new Ranges.Range { Min = "-1000.00", Max = "17383.00", Unit = "мм" },
                Alarms = new Ranges.AlarmsData
                {
                    LL = "0.00", L = "100.00", H = "1000.00", HH = "1500.00"
                }
            };
            p.Modbus = new Modbus { Marka = "_TEST_101" };
            return p;
        }

        // BUILD2

        private static void F164BuildAndWrite()
        {
            string dir = Path.Combine(Path.GetTempPath(), "f164_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string src = Path.Combine(dir, "techobj.xml");
            string dst = Path.Combine(dir, "techobj_params.xml");
            try
            {
                File.WriteAllText(src, MakeF164Xml("_TEST_101"), new System.Text.UTF8Encoding(true));
                var snap = ScadaTechObjectXmlSnapshot.Load(src);
                Check(snap.Objects.Count == 1 && snap.Objects[0].Marka == "_TEST_101",
                    "F164: XML прочитан — объект и Марка");
                Check(snap.Types.TryGetValue("AD3_V2", out int n) && n == 1,
                    "F164: сводка типов ISA содержит AD3_V2");

                var settings = new ScadaObjParamSettings { OnlyChanged = true };
                var catalog = ScadaIsaTypeCatalog.BuiltIn();
                var rules = ScadaTechObjectParamService.SeedRules("ADR+AD3+HLB");
                Check(rules.Count(r => r.Enabled) == 6,
                    $"F164: сид правил — 6 включённых параметров (всего {rules.Count})");

                var service = new ScadaTechObjectParamService("");
                var result = service.Build(snap, new[] { MakeF164Point() }, settings, rules, catalog);
                Check(result.ObjectsMatched == 1,
                    $"F164: точка IO_LIST найдена по марке (нашлось {result.ObjectsMatched})");
                Check(result.Changed == 6,
                    $"F164: изменено 6 значений шкалы/уставок (получено {result.Changed})");
                Check(result.PlannableObjects == 1, "F164: в плане есть объект к записи");

                var plan = result.Plans[0];
                var card = plan.Cards.FirstOrDefault();
                Check(card is { Changed: true }, "F164: план карты AD3_V2 изменён");
                Check(ScadaIsaInitValue.TryParse(card!.NewValue, out var newIv, out _) &&
                      newIv.FieldCount == 35, "F164: новое значение — 35 позиций");
                Check(newIv.GetRaw(4) == "-1000.00" && newIv.GetRaw(11) == "17383.00",
                    $"F164: шкала с точностью IO LIST: IN0={newIv.GetRaw(4)}, IN100={newIv.GetRaw(11)}");
                Check(newIv.GetRaw(5) == "0.00" && newIv.GetRaw(6) == "100.00" &&
                      newIv.GetRaw(9) == "1000.00" && newIv.GetRaw(10) == "1500.00",
                    "F164: уставки An/PAn/PAv/Av из LL/L/H/HH");
                Check(newIv.GetRaw(13) == "T#0ms" && newIv.GetRaw(32) == "D#1970-01-01",
                    "F164: TIME/DATE в остальных полях не тронуты");

                // F164.1: Wsig — битовая упаковка использования пределов по включённым уставкам
                var withWsig = ScadaTechObjectParamService.SeedRules("ADR+AD3+HLB");
                withWsig.First(r => r.Target == ScadaObjParamTargets.Calc("Wsig")).Enabled = true;
                var resultW = service.Build(snap, new[] { MakeF164Point() },
                    new ScadaObjParamSettings(), withWsig, catalog);
                var wsigPlan = resultW.Plans[0].Cards.FirstOrDefault();
                ScadaIsaInitValue? wsigIv = null;
                bool wsigParsed = wsigPlan != null &&
                    ScadaIsaInitValue.TryParse(wsigPlan.NewValue, out wsigIv, out _);
                Check(wsigParsed && wsigIv!.GetRaw(18) == "51",
                    $"F164.1: Wsig = 51 (биты An/PAn/PAv/Av) — {(wsigParsed ? wsigIv!.GetRaw(18) : "нет")}");
                Check(resultW.Changed == 7,
                    $"F164.1: изменено 7 значений (6 уставок + Wsig), получено {resultW.Changed}");

                var write = service.WriteXml(src, dst, result);
                Check(write.ObjectsTouched == 1 && write.ValuesChanged == 1,
                    $"F164: запись — объектов {write.ObjectsTouched}, значений {write.ValuesChanged}");
                string outText = File.ReadAllText(dst);
                string srcText = File.ReadAllText(src);
                Check(!outText.Contains(Ad3IvReady) && outText.Contains(card.NewValue),
                    "F164: в файле новое упакованное значение (старое заменено)");
                Check(CountOf(outText, "<PARAM ") == CountOf(srcText, "<PARAM ") &&
                      CountOf(outText, "<TEHOBJ ") == CountOf(srcText, "<TEHOBJ ") &&
                      CountOf(outText, "INITIALVALUE=\"") == CountOf(srcText, "INITIALVALUE=\""),
                    "F164: структура файла не изменилась (те же теги и атрибуты)");
                Check(outText.Replace(card.NewValue, Ad3IvReady) == srcText,
                    "F164: вне значения INITIALVALUE файл совпадает байт-в-байт");
                Check(File.ReadAllBytes(dst).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }),
                    "F164: BOM исходного файла сохранён");
                Check(ScadaTechObjectXmlSnapshot.Load(dst).Objects.Count == 1,
                    "F164: выходной файл — валидный XML SCADA");

                // PARAM: паспорт канала — только по включённой галочке
                var withParam = ScadaTechObjectParamService.SeedRules("ADR+AD3+HLB");
                var s100 = withParam.Last(r => r.Target == ScadaObjParamTargets.Param("S100"));
                s100.Enabled = true;
                string dst2 = Path.Combine(dir, "techobj_params2.xml");
                var result2 = service.Build(snap, new[] { MakeF164Point() }, settings, withParam, catalog);
                var attr = result2.Plans[0].AttrEdits.FirstOrDefault();
                Check(attr is { Param: "[]AD_ШкВ", Attribute: "S100", NewValue: "17383.00" },
                    $"F164: правило PARAM:S100 дало правку паспорта ({attr?.Param}.{attr?.Attribute})");
                var write2 = service.WriteXml(src, dst2, result2);
                string out2 = File.ReadAllText(dst2);
                Check(write2.ValuesChanged == 2 &&
                      out2.Contains("PARAMNAME=\"[]AD_ШкВ\" S0=\"0\" S100=\"17383.00\""),
                    "F164: атрибут S100 записан в строку параметра (структура строки сохранена)");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* временные файлы могли остаться */ }
            }
        }

        private static int CountOf(string text, string token)
        {
            int count = 0, i = 0;
            while ((i = text.IndexOf(token, i, StringComparison.Ordinal)) >= 0) { count++; i += token.Length; }
            return count;
        }

        private static string Norm(string raw, string type) =>
            ScadaObjParamResolver.TryNormalizeValue(raw, type, out string v, out _) ? v : "{ERR}";

        private static void F164Store()
        {
            // F164.1: Wsig — состав маски по включённым уставкам и настройкам
            var wsigRules = ScadaTechObjectParamService.SeedRules("*");
            Check(ScadaTechObjectParamService.BuildWsigMask(wsigRules, new ScadaObjParamSettings()) == "51",
                $"F164.1: авто-маска Wsig = 51 (An/PAn/PAv/Av) — {ScadaTechObjectParamService.BuildWsigMask(wsigRules, new ScadaObjParamSettings())}");
            var wsigRate = new ScadaObjParamSettings { WsigRateControl = true };
            Check(ScadaTechObjectParamService.BuildWsigMask(wsigRules, wsigRate) == "115",
                "F164.1: бит 6 (контроль по скорости) → 51 + 64 = 115");
            var wsigManual = new ScadaObjParamSettings { WsigMask = "7" };
            Check(ScadaTechObjectParamService.BuildWsigMask(wsigRules, wsigManual) == "7",
                "F164.1: явно заданная маска важнее авто");
            var wsigOff = new ScadaObjParamSettings { WsigAuto = false };
            Check(ScadaTechObjectParamService.BuildWsigMask(wsigRules, wsigOff) == "",
                "F164.1: авто выключено и маска пуста — «вычисление не задано»");
            wsigRules.Add(new ScadaObjParamRule
            {
                Template = "*",
                Param = "[]AD_ПН",
                Target = ScadaObjParamTargets.Isa("Pn"),
                Source = ScadaObjParamSources.IoList,
                Field = "LL",
                Enabled = true
            });
            Check(ScadaTechObjectParamService.BuildWsigMask(wsigRules, new ScadaObjParamSettings()) == "55",
                "F164.1: включение нижней предупредительной уставки добавляет бит 2 (51+4=55)");

            Check(Norm("0,00", "REAL") == "0.00" && Norm("5", "REAL") == "5.0",
                $"F164: формат REAL как в IO LIST: 0,00 → {Norm("0,00", "REAL")}, 5 → {Norm("5", "REAL")}");
            Check(Norm("17383.000", "REAL") == "17383.000", "F164: число знаков источника не теряется");
            Check(Norm("5.0", "DINT") == "5", "F164: целое поле — без дробной части");
            Check(Norm("1", "BOOL") == "TRUE" && Norm("false", "BOOL") == "FALSE", "F164: BOOL нормализуется");
            Check(Norm("250", "TIME") == "T#250ms" && Norm("T#1s", "TIME") == "T#1s",
                "F164: TIME — T#…");
            Check(Norm("2026-12-24", "DATE") == "D#2026-12-24", "F164: DATE — D#гггг-мм-дд");
            Check(!ScadaObjParamResolver.TryNormalizeValue("abc", "REAL", out _, out string? nerr) &&
                  !string.IsNullOrEmpty(nerr), $"F164: нечисловое значение — понятная ошибка: «{nerr}»");

            // привязка: «Без «_»» и M_Marka
            var point = MakeF164Point();
            var noUnderscore = new ScadaObjParamSettings { MatchMode = "Без «_»" };
            var idx1 = new ScadaObjParamPointIndex(new[] { point }, noUnderscore);
            Check(idx1.Find("TEST_101", noUnderscore) != null,
                "F164: режим «Без «_»» находит точку по марке без подчёркивания");
            var byMarka = new ScadaObjParamSettings { MarkaField = "M_Marka" };
            var idx2 = new ScadaObjParamPointIndex(new[] { point }, byMarka);
            Check(idx2.Find("_TEST_101", byMarka) != null && idx2.Find("_OTHER", byMarka) == null,
                "F164: ключ M_Marka (как есть) и отсутствие ложных совпадений");

            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var svc = new ScadaTechObjectParamService(db);
                svc.EnsureTables();
                var creator = new TableCreator(db);
                Check(creator.TableExists("SCADA_TEHOBJ_PARAM_RULES"),
                    "F164: таблица SCADA_TEHOBJ_PARAM_RULES создана");
                Check(creator.TableExists("SCADA_ISA_TYPES"),
                    "F164: таблица SCADA_ISA_TYPES создана");

                var st = new ScadaObjParamSettings
                {
                    MarkaField = "M_Marka",
                    MatchMode = "Без «_»",
                    OverwriteOutput = true,
                    OnlyChanged = false,
                    DefaultScaleMin = "-1000.00",
                    DefaultScaleMax = "17383.00",
                    GisPercent = "0.5",
                    OutputSuffix = "_new"
                };
                svc.SaveSettings(st, "Тест164");
                var loaded = svc.LoadSettings("Тест164");
                Check(loaded.MarkaField == "M_Marka" && loaded.MatchMode == "Без «_»" &&
                      loaded.OverwriteOutput && !loaded.OnlyChanged,
                    "F164: настройки профиля сохранены и прочитаны");
                Check(loaded.DefaultScaleMin == "-1000.00" && loaded.DefaultScaleMax == "17383.00" &&
                      loaded.GisPercent == "0.5" && loaded.OutputSuffix == "_new",
                    "F164: умолчания/Gis/суффикс в профиле");

                var ruleList = ScadaTechObjectParamService.SeedRules("ADR+AD3+HLB");
                svc.SaveRules(ruleList, "Тест164");
                var loadedRules = svc.LoadRules("Тест164");
                Check(loadedRules.Count == ruleList.Count,
                    $"F164: правила сохранены и прочитаны ({loadedRules.Count} из {ruleList.Count})");
                Check(loadedRules.Count(r => r.Enabled) == 6, "F164: галочки «Вкл» сохранены");
                Check(loadedRules.Any(r => r.Target == "Isa:IN100" && r.Field == "Range_MAX"),
                    "F164: цель и поле правила сохранены");

                var catalog = ScadaIsaTypeCatalog.BuiltIn();
                svc.SaveCatalog(catalog);
                var fromDb = ScadaIsaTypeCatalog.LoadFromDb(db);
                Check(fromDb.Count >= 10 && fromDb.TryGet("AD3_v2", out var a3) && a3.SlotCount == 35,
                    $"F164: каталог типов кэширован в БД (типов {fromDb.Count})");
                Check(fromDb.TryGet("ADR_v3", out var ar) && ar.SlotCount == 27,
                    "F164: структура T_out восстановлена из кэша (ADR_v3 — 27 значений)");
                Check(svc.LoadProfiles().Contains("Тест164"),
                    "F164: профиль виден в общем списке профилей (F57)");

                var app = new AppServices(db);
                var model = new IO_PJT.ViewModels.ScadaObjParamsViewModel(app);
                Check(model.Profiles.Count > 0 && model.MatchModes.Count == 3 &&
                      model.FieldNames.Count > 100 && model.TargetSuggestions.Count > 10,
                    "F164: ViewModel окна создаётся, списки профилей/полей/целей заполнены");
                Check(model.Settings != null && model.Rules != null && model.Preview != null,
                    "F164: ViewModel предоставляет настройки, правила и превью");
            }
            finally { DeleteDb(db); }
        }

        /// <summary>Реальная выгрузка заказчика (если есть в рабочей копии): 469 объектов,
        /// значения по умолчанию, один объект с уставкой. Проверяем масштаб и устойчивость.</summary>
        private static void F164RealFile()
        {
            string bulk = Path.Combine("Work", "_Уставки", "ТехОбъекты_2026_12_24 16_19_14.xml");
            if (!File.Exists(bulk)) bulk = Path.Combine("..", bulk);
            if (!File.Exists(bulk)) bulk = Path.Combine("..", "..", bulk);
            if (!File.Exists(bulk))
            {
                Log("F164: реальная выгрузка Work\\_Уставки\\ТехОбъекты_…xml не найдена — проверка пропущена");
                return;
            }
            var snap = ScadaTechObjectXmlSnapshot.Load(bulk);
            Check(snap.Objects.Count == 469, $"F164: реальная выгрузка — 469 объектов ({snap.Objects.Count})");
            Check(snap.Templates.ContainsKey("ADR+AD3+HLB") && snap.Templates.ContainsKey("AD3_v2_lite"),
                "F164: в выгрузке два шаблона — ADR+AD3+HLB и AD3_v2_lite");
            Check(snap.Types.TryGetValue("AD3_V2", out int ad3) && ad3 == 469,
                $"F164: однотипные ISA-карты AD3_V2 у всех объектов ({ad3})");

            var adrObj = snap.Objects.First(o => o.Template == "ADR+AD3+HLB");
            var adrCard = adrObj.Card("ADR_V3");
            Check(adrCard != null &&
                  ScadaIsaInitValue.TryParse((string?)adrCard.Attribute("INITIALVALUE"), out var adrIv, out _) &&
                  adrIv.FieldCount == 27,
                "F164: реальная ADR_V3 разобрана (27 значений, структуры T_out)");

            var settings = new ScadaObjParamSettings();
            var catalog = ScadaIsaTypeCatalog.BuiltIn();
            var rules = ScadaTechObjectParamService.SeedRules("*");
            var result = new ScadaTechObjectParamService("").Build(snap,
                new[] { MakeF164Point() }, settings, rules, catalog);
            Check(result.Objects == 469, $"F164: проверено объектов — {result.Objects}");
            Check(result.ObjectsNoPoint > 400,
                $"F164: без точки IO_LIST — {result.ObjectsNoPoint} (в базе теста только одна марка)");
            Check(result.Rows.Count > 400 * 6,
                $"F164: строк превью по всем объектам — {result.Rows.Count}");
            Check(result.Changed == 0,
                "F164: без значений и умолчаний файл не меняется (защита от массовой порчи)");
        }

        /// <summary>UI и документация F164: пункт меню, окно, модель, ТЗ/журнал/справка/версия.</summary>
        private static void F164DocsAndUi()
        {
            string menu = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
            Check(menu.Contains("ScadaObjParamsCommand") &&
                  menu.Contains("Обновление шкал и уставок (XML тех. объектов)"),
                "F164: пункт меню «SCADA → Обновление шкал и уставок…» есть");
            string mainCs = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml.cs");
            Check(mainCs.Contains("OpenScadaObjParamsWindow = ShowScadaObjParams"),
                "F164: окно открывается из главного окна");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaObjParamsWindow.xaml");
            Check(win.Contains("Enabled, UpdateSourceTrigger=PropertyChanged") &&
                  win.Contains("Сохранить правила") && win.Contains("Сформировать XML"),
                "F164: в окне есть галочки «Вкл», сохранение правил и запись XML");
            Check(win.Contains("Settings.DefaultScaleMin") && win.Contains("Settings.GisPercent"),
                "F164: настройки умолчаний и Gis/Wsig доступны в окне");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaObjParamsViewModel.cs");
            Check(vm.Contains("ScadaTechObjectParamService.SeedRules") &&
                  vm.Contains("OnlyChanged"),
                "F164: ViewModel связывает сид правил и фильтр «только изменения»");
            string services = ReadRepoFile(@"IO_PJT\Services\AppServices.cs");
            Check(services.Contains("ScadaObjParams"), "F164: сервис подключён в AppServices");

            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F164"), "F164: ТЗ дополнено пунктом F164");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F164"), "F164: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F164"), "F164: AI_SPEC описывает модуль");
            string manual = ReadRepoFile(@"IO_PJT\Help\manual.html");
            Check(manual.Contains("12.11. Шкалы и уставки в XML тех. объектов (F164)"),
                "F164: в руководстве есть §12.11");
            Check(manual.Contains("IsaCard/@INITIALVALUE") && manual.Contains("IN100"),
                "F164: руководство объясняет, где лежат значения и таблицу полей AD3_v2");
            Check(AppInfo.Version == "1.77", $"F164: версия программы 1.77 — {AppInfo.Version}");
            Check(win.Contains("Settings.WsigAuto") && win.Contains("Settings.WsigRateControl"),
                "F164.1: в окне есть галочки авто-маски Wsig и бита 6");
            Check(manual.Contains("Биты <code>Wsig</code>") && manual.Contains("<code>no_sig</code>"),
                "F164.1: руководство содержит таблицу полей AD3_v2 и биты Wsig");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F164.1") &&
                  ReadRepoFile(@"Work\IOclass.md").Contains("F164.1") &&
                  ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F164.1"),
                "F164.1: F164.1 описан в ТЗ, журнале и AI_SPEC");
        }
    }
}
