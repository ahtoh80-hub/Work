using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 48. F150: одна кнопка сохранения, имя мастера в шаблонах, «окончание по шаблону» =====

        /// <summary>F150: (1) правила SlaveId и сопоставление Typno сохраняются одной кнопкой
        /// «Сохранить настройки» (отдельные кнопки-дубликаты удалены); (2) имя блока мастера в
        /// шаблоне может быть любым (в т.ч. «Name_pack_tcp_maine») — в сгенерированном XML оно
        /// везде заменяется именем экземпляра пакета, хвост сохраняется; (3) «Окончание» можно не
        /// заполнять: в гриде видно окончание из шаблона (колонка «По шаблону»), заполненное
        /// окончание заменяет хвост.</summary>
        private static void Test48_F150MasterNames()
        {
            Log("=== Тест 48: F150 — общая кнопка сохранения, имя мастера в шаблонах, «По шаблону» ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                ParseEndingsChecks48();
                SubstitutionChecks48();
                MasterDetectChecks48();
                GridChecks48(app);
                SingleSaveChecks48(app);
                UiAndDocChecks48();
            }
            finally { DeleteDb(db); }
        }

        /// <summary>Разбор шаблона: произвольное имя блока мастера + окончания объектов.</summary>
        private static void ParseEndingsChecks48()
        {
            var svc = new ScadaTemplateXmlService();
            string tpl = MasterTemplateXml48(Master48, Reserve48, "MB_TCP_MASTER");
            var info = svc.Parse(tpl);
            Check(info.Valid, $"F150: шаблон с именем мастера «{Master48}» разобран ({info.Error})");
            Check(info.MasterNameBase == Master48,
                $"F150: имя мастера взято из шаблона как есть ({info.MasterNameBase})");
            Check(info.ReserveTokenBase == Reserve48,
                $"F150: резервный токен — второй мастер шаблона ({info.ReserveTokenBase})");

            var objs = svc.ParseMasterTemplateObjects(tpl);
            Check(objs.Count == 5, $"F150: объектов шаблона 5 (факт {objs.Count})");
            string End(string name) => objs.FirstOrDefault(o => o.Name == name)?.DefaultEnding ?? "<нет>";
            Check(End(Master48 + ".Error") == ".Error",
                $"F150: «{Master48}.Error» → окончание «.Error» (факт «{End(Master48 + ".Error")}»)");
            Check(End(Master48 + ".Busy") == ".Busy",
                $"F150: «{Master48}.Busy» → окончание «.Busy» (факт «{End(Master48 + ".Busy")}»)");
            Check(End(Master48 + "_LINK") == "_LINK",
                $"F150: «{Master48}_LINK» → окончание «_LINK» (факт «{End(Master48 + "_LINK")}»)");
            Check(End(Reserve48 + "_LINK") == "_LINK",
                $"F150: «{Reserve48}_LINK» → окончание «_LINK» (факт «{End(Reserve48 + "_LINK")}»)");
            Check(End("SLAVEID") == "",
                $"F150: у объекта без имени мастера окончания нет (факт «{End("SLAVEID")}»)");
        }

        /// <summary>Генерация: имя мастера из шаблона заменяется именем экземпляра пакета,
        /// хвост сохраняется; заполненное «Окончание» заменяет хвост.</summary>
        private static void SubstitutionChecks48()
        {
            var svc = new ScadaTemplateXmlService();
            string tpl = MasterTemplateXml48(Master48, Reserve48, "MB_TCP_MASTER");

            string x0 = svc.Write(MasterPackets(), tpl, new ScadaMbGenSettings()).PousXml;
            var names0 = BlockInfos48(x0);
            Check(names0.Contains("_MB_X_MAIN.Error"),
                "F150: член мастера — имя экземпляра + окончание шаблона (.Error)");
            Check(names0.Contains("_MB_X_MAIN.Busy"),
                "F150: второй член — имя экземпляра + .Busy");
            Check(names0.Contains("_MB_X_MAIN_LINK"),
                "F150: ссылка на мастер — имя экземпляра + _LINK");
            Check(names0.Contains("_MB_X_RESERVE_LINK"),
                "F150: ссылка на резервный мастер — имя резервного экземпляра + _LINK");
            Check(!x0.Contains(Master48) && !x0.Contains(Reserve48),
                "F150: шаблонных имён мастеров в XML не осталось");

            // заполненное «Окончание» заменяет хвост шаблонного имени
            var map = new Dictionary<string, (string NameSuffix, string IoColumn, string Literal)>
            {
                [Master48 + ".Busy"] = (".Fault", "", ""),
                [Reserve48 + "_LINK"] = (".Error", "", "")
            };
            string x1 = svc.Write(MasterPackets(), tpl, new ScadaMbGenSettings(), masterObjVars: map).PousXml;
            var names1 = BlockInfos48(x1);
            Check(names1.Contains("_MB_X_MAIN.Fault"),
                "F150: «Окончание» = .Fault → имя экземпляра + .Fault (хвост заменён)");
            Check(!names1.Contains("_MB_X_MAIN.Fault.Busy"),
                "F150: задвоения окончания нет (_MB_X_MAIN.Fault)");
            Check(names1.Contains("_MB_X_RESERVE.Error"),
                "F150: окончание резервного объекта считается от имени резервного мастера");
            string? faultT11 = T11For48(x1, "_MB_X_MAIN.Fault");
            Check(faultT11 == ".Fault",
                $"F150: T11Text члена изменён вместе с окончанием (факт «{faultT11}»)");
            Check(names1.Contains("_MB_X_MAIN.Error"),
                "F150: объекты без «Окончания» — по-прежнему хвост из шаблона");
        }

        /// <summary>Распознавание мастера: нестандартное имя объекта библиотеки (с «MASTER»)
        /// поддерживается как fallback, полностью чужой объект — нет (прежняя ошибка).</summary>
        private static void MasterDetectChecks48()
        {
            var svc = new ScadaTemplateXmlService();
            string tplLoose = MasterTemplateXml48(Master48, Reserve48, "MB_MODBUS_MASTER");
            var infoLoose = svc.Parse(tplLoose);
            Check(infoLoose.Valid,
                $"F150: мастер опознан по объекту библиотеки «MB_MODBUS_MASTER» ({infoLoose.Error})");
            Check(infoLoose.Summary.Contains("F150: мастер опознан по объекту библиотеки"),
                $"F150: сводка сообщает, чем опознан мастер — «{FirstLine48(infoLoose.Summary)}»");
            string xLoose = svc.Write(MasterPackets(), tplLoose, new ScadaMbGenSettings()).PousXml;
            Check(BlockInfos48(xLoose).Contains("_MB_X_MAIN_LINK") && !xLoose.Contains(Master48),
                "F150: подмена имени работает и для нестандартного объекта библиотеки");

            string tplBad = MasterTemplateXml48(Master48, Reserve48, "MB_SERIAL_LINK");
            var infoBad = svc.Parse(tplBad);
            Check(!infoBad.Valid && infoBad.Error.Contains("нет блока мастера"),
                $"F150: объект библиотеки без «MASTER» мастером не считается ({infoBad.Error})");
        }

        /// <summary>Грид «Объекты мастер-шаблона»: окончание из шаблона видно (колонка
        /// «По шаблону») и не записывается в БД вместо ручного «Окончания».</summary>
        private static void GridChecks48(AppServices app)
        {
            string tpl = MasterTemplateXml48(Master48, Reserve48, "MB_TCP_MASTER");
            app.ModbusBlocks.SaveMasterTemplate("TPL_F150", tpl, "TCP", "");

            var vm = new ScadaModbusBlocksViewModel(app);
            vm.SelectedMasterTemplate = vm.MasterTemplates.First(t => t.Name == "TPL_F150");
            vm.FillMasterObjectVarsCommand.Execute(null);
            var rows = vm.MasterObjectVars
                .Where(r => r.TemplateName == "TPL_F150").ToList();
            Check(rows.Count == 5, $"F150: «Заполнить из шаблонов» дало 5 строк (факт {rows.Count})");
            var busy = rows.FirstOrDefault(r => r.Var == Master48 + ".Busy");
            Check(busy != null && busy.DefaultEnding == ".Busy" && busy.NameSuffix == "",
                $"F150: «По шаблону» = .Busy, «Окончание» пустое (факт «{busy?.DefaultEnding}»/«{busy?.NameSuffix}»)");
            Check(rows.FirstOrDefault(r => r.Var == "SLAVEID")?.DefaultEnding == "",
                "F150: у объекта без имени мастера «По шаблону» пусто");
            Check((vm.StatusText ?? "").Contains("Окончания из шаблона"),
                $"F150: статус заполнения называет окончания из шаблона — «{FirstLine48(vm.StatusText)}»");

            // ручное окончание сохраняется, окончание по шаблону — нет
            if (busy != null) busy.NameSuffix = ".Fault";
            vm.SaveMasterObjectVarsCommand.Execute(null);
            var saved = app.ModbusBlocks.LoadTemplateVars("masterobj", "TPL_F150");
            var savedBusy = saved.FirstOrDefault(v => v.Var == Master48 + ".Busy");
            Check(savedBusy != null && savedBusy.NameSuffix == ".Fault",
                $"F150: ручное «Окончание» сохранено в SCADA_TEMPLATE_VARS (факт «{savedBusy?.NameSuffix}»)");
            Check(saved.All(v => v.NameSuffix != ".Busy"),
                "F150: окончание из шаблона не записано как ручное");

            var vm2 = new ScadaModbusBlocksViewModel(app);
            vm2.SelectedMasterTemplate = vm2.MasterTemplates.First(t => t.Name == "TPL_F150");
            var busy2 = vm2.MasterObjectVars.FirstOrDefault(r =>
                r.TemplateName == "TPL_F150" && r.Var == Master48 + ".Busy");
            Check(busy2 != null && busy2.NameSuffix == ".Fault" && busy2.DefaultEnding == ".Busy",
                "F150: после переоткрытия окна видны и ручное, и шаблонное окончание " +
                $"(«{busy2?.NameSuffix}»/«{busy2?.DefaultEnding}»)");
        }

        /// <summary>Одна кнопка сохранения: правила SlaveId + сопоставление Typno пишутся
        /// «Сохранить настройки», статус называет оба счётчика.</summary>
        private static void SingleSaveChecks48(AppServices app)
        {
            var vm = new ScadaModbusBlocksViewModel(app);
            vm.SlaveRules.Add(new MbSlaveIdRule { Station = "ST48", SlaveId = 48 });
            vm.TypnoRules.Add(new MbTypnoMapRule { Typno = "T48" });
            vm.SaveAllSettingsCommand.Execute(null);

            var rules = app.ModbusBlocks.LoadSlaveRules();
            Check(rules.Any(r => string.Equals(r.Station, "ST48", StringComparison.OrdinalIgnoreCase)),
                $"F150: «Сохранить настройки» записало правило SlaveId (строк {rules.Count})");
            var typno = app.ModbusBlocks.LoadTypnoMap();
            Check(typno.Any(r => string.Equals(r.Typno, "T48", StringComparison.OrdinalIgnoreCase)),
                $"F150: «Сохранить настройки» записало сопоставление Typno (строк {typno.Count})");
            Check((vm.StatusText ?? "").Contains("Настройки сохранены") &&
                  (vm.StatusText ?? "").Contains("правил SlaveId") &&
                  (vm.StatusText ?? "").Contains("сопоставлений Typno"),
                $"F150: статус называет оба счётчика — «{FirstLine48(vm.StatusText)}»");
        }

        /// <summary>Интерфейс (одна кнопка сохранения, колонка «По шаблону») и документы.</summary>
        private static void UiAndDocChecks48()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
            Check(!xaml.Contains("Сохранить правила SlaveId"),
                "F150: кнопка-дубликат «Сохранить правила SlaveId» убрана из окна");
            Check(!xaml.Contains("Сохранить сопоставление Typno"),
                "F150: кнопка-дубликат «Сохранить сопоставление Typno» убрана из окна");
            Check(xaml.Contains("одна кнопка сохраняет всё"),
                "F150: подсказка «Сохранить настройки» перечисляет, что сохраняется");
            Check(xaml.Contains("Header=\"По шаблону\"") && xaml.Contains("Binding=\"{Binding DefaultEnding"),
                "F150: в гриде объектов мастер-шаблона есть колонка «По шаблону»");

            Check(AppInfo.Version == "1.61", $"F150: версия программы 1.61 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F150"), "F150: ТЗ дополнено пунктом F150");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F150"), "F150: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F150"),
                "F150: AI_SPEC описывает общую кнопку сохранения и окончание по шаблону");
        }

        // ===== помощники F150 =====

        private const string Master48 = "Name_pack_tcp_maine";
        private const string Reserve48 = "Name_pack_tcp_reserve";

        private static string FirstLine48(string? text) => (text ?? "").Split('\n')[0].Trim();

        /// <summary>Имена блоков сгенерированного XML (Info).</summary>
        private static HashSet<string> BlockInfos48(string xml)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in XDocument.Parse(xml).Root!.Descendants("Block"))
                set.Add(((string?)b.Attribute("Info") ?? "").Trim());
            return set;
        }

        /// <summary>T11Text блока с заданным Info (null — блок не найден).</summary>
        private static string? T11For48(string xml, string info) =>
            XDocument.Parse(xml).Root!.Descendants("Block")
                .FirstOrDefault(b => string.Equals((string?)b.Attribute("Info"), info,
                    StringComparison.OrdinalIgnoreCase))
                ?.Element("Params")?.Attribute("T11Text")?.Value;

        /// <summary>Мини-шаблон F150: два мастера (main/reserve) с произвольными именами,
        /// члены (.Error/.Busy), ссылки (_LINK) и константа SLAVEID, связанная с мастером.
        /// libInfo — имя объекта библиотеки в ISAOBJSINFO (MB_TCP_MASTER или иное).</summary>
        private static string MasterTemplateXml48(string masterName, string reserveName, string libInfo)
        {
            string B(string t11, string info, string t11Text, int cardId, string iv = "") =>
                $"<Block T11ID=\"{t11}\" GROBJTYPE=\"31\" Info=\"{info}\">" +
                "<Graphics X=\"100\" Y=\"100\" WIDTH=\"150\" HEIGHT=\"20\"/>" +
                $"<Params T11Text=\"{t11Text}\" CI=\"1\" CO=\"1\" IsaObjId=\"-9\" " +
                $"cardId=\"{cardId}\"><IV>{iv}</IV></Params></Block>";
            string Card(int id, string info) =>
                $"<rec ID=\"{id}\" Info=\"{info}\" IsRetain=\"-1\" Name=\"\" SSize=\"0\" KLPath=\"\"/>";
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScadaPOUS><Common/>" +
                   "<POUS><OnePOU ID=\"2001\" NAME=\"TPL_F150\"><PARAMS WIDTH=\"800\" HEIGHT=\"800\"/>" +
                   "<ISAGraf><Blocks>" +
                   // мастера (GROBJTYPE 37): имена произвольные, связка с rec — по IsaObjId
                   "<Block T11ID=\"781001\" GROBJTYPE=\"37\" Info=\"" + masterName + "\">" +
                   "<Graphics X=\"440\" Y=\"130\" WIDTH=\"150\" HEIGHT=\"310\"/>" +
                   "<Params T11Text=\"\" CI=\"7\" CO=\"6\" IsaObjId=\"17573\" cardId=\"781010\"><IV/></Params></Block>" +
                   "<Block T11ID=\"781002\" GROBJTYPE=\"37\" Info=\"" + reserveName + "\">" +
                   "<Graphics X=\"440\" Y=\"530\" WIDTH=\"150\" HEIGHT=\"310\"/>" +
                   "<Params T11Text=\"\" CI=\"7\" CO=\"6\" IsaObjId=\"17573\" cardId=\"781011\"><IV/></Params></Block>" +
                   // объекты шаблона: члены мастера и ссылки на мастер/резерв
                   B("781003", masterName + ".Error", ".Error", 781012) +
                   B("781004", masterName + ".Busy", ".Busy", 781013) +
                   B("781005", masterName + "_LINK", "", 781014) +
                   B("781006", reserveName + "_LINK", "", 781015) +
                   B("781007", "SLAVEID", "", 781016, "1") +
                   "</Blocks><Links>" +
                   "<Link Negative=\"false\" asPointer=\"false\" UserEdit=\"false\" Color=\"0\" " +
                   "GetBitNum=\"-1\" ConvertTo=\"0\">" +
                   "<PointList PL=\"(370,190);(440,190);\"/>" +
                   "<FirstPoint FP=\"781007|False|0|0,0,100,20\"/>" +
                   "<LastPoint LP=\"781001|True|SlaveId|0,0,100,20\"/></Link>" +
                   "</Links></ISAGraf></OnePOU></POUS>" +
                   "<ISAOBJSINFO><rec ID=\"17573\" Info=\"" + libInfo + "\" LibName=\"TenixRtLib\"/>" +
                   "</ISAOBJSINFO><ISACARDSINFO>" +
                   Card(781010, masterName) + Card(781011, reserveName) +
                   Card(781012, masterName + ".Error") + Card(781013, masterName + ".Busy") +
                   Card(781014, masterName + "_LINK") + Card(781015, reserveName + "_LINK") +
                   Card(781016, "SLAVEID") +
                   "</ISACARDSINFO></BufScadaPOUS>";
        }
    }
}
