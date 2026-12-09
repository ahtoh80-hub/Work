using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 35. F137: предпросмотр POU сгенерированного кода по строке превью =====

        /// <summary>F137: «Предпросмотр POU» из контекстного меню таблицы пакетов и таблицы
        /// data-привязок. Генерация ПО КЛИКУ (без записи в БД/файлы): тот же XML, что уходит
        /// в файл при экспорте; для поля data пакет заужается до одной привязки, цепочка
        /// строится по правилам её Typno (значения — из колонок IO_LIST).</summary>
        private static void Test35_F137GeneratedPreview()
        {
            Log("=== Тест 35: F137 — предпросмотр POU по строке превью (пакет / поле data) ===");
            ScopeChecks();
            GenerationChecks();
            MergeChecks();
            GuardChecks();
            UiChecks();
        }

        /// <summary>F137: пакет из двух полей data + резервный twin (F68) — стенд проверок.</summary>
        private static List<MbPacketPlan> PreviewPackets2()
        {
            var reserve = new MbPacketPlan
            {
                No = 2, MasterName = "_MB_P_RESERVE", Station = "СТ7", Controller = "PLC1",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 21, Port = 502,
                SlaveId = 7, FuncCode = 3, Address = 100, Count = 2, TimeoutMs = 200,
                IsReserve = true, Protocol = "TCP", BitOffset = true
            };
            var main = new MbPacketPlan
            {
                No = 1, MasterName = "_MB_P_MAIN", Station = "СТ7", Controller = "PLC1",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 20, Port = 502,
                SlaveId = 7, FuncCode = 3, Address = 100, Count = 2, TimeoutMs = 200,
                ReserveTwin = reserve, Protocol = "TCP", BitOffset = true
            };
            main.Tags.Add("TAG_A");
            main.Tags.Add("TAG_B");
            main.Bindings.Add(new MbBinding
            {
                Tag = "TAG_A", Address = 100, Offset = 0, BlockName = "_MB_P_MAIN",
                DataType = "BOOL", Typno = "T_AUTO", DataOutExpr = "_MB_P_MAIN.DataOut[0]",
                ColumnValues = new Dictionary<string, string> { ["M_Marka"] = "MARK_A" },
                Packet = main
            });
            main.Bindings.Add(new MbBinding
            {
                Tag = "TAG_B", Address = 101, Offset = 1, BlockName = "_MB_P_MAIN",
                DataType = "16-Bit Signed", Typno = "T_AUTO", DataOutExpr = "_MB_P_MAIN.DataOut[1]",
                ColumnValues = new Dictionary<string, string> { ["M_Marka"] = "MARK_B" },
                Packet = main
            });
            return new List<MbPacketPlan> { main, reserve };
        }

        /// <summary>F137: заужение области предпросмотра и тексты окна (заголовок/сводка).</summary>
        private static void ScopeChecks()
        {
            var packets = PreviewPackets2();
            var main = packets[0];
            var reserve = packets[1];
            var a = main.Bindings[0];

            Check(ReferenceEquals(MbPreviewScope.MainPacketOf(main, packets), main),
                "F137: main-пакет предпросмотра возвращается как есть");
            Check(ReferenceEquals(MbPreviewScope.MainPacketOf(reserve, packets), main),
                "F137/F68: для reserve-пакета берётся main-twin (иначе WriteMulti его отбросит)");
            Check(ReferenceEquals(MbPreviewScope.MainPacketOf(a, packets), main),
                "F137: main-пакет привязки найден по её пакету");

            var scope = MbPreviewScope.ScopeToBinding(a, packets);
            Check(scope.Bindings.Count == 1 && ReferenceEquals(scope.Bindings[0], a),
                $"F137: зауженный пакет содержит ровно одну привязку (факт {scope.Bindings.Count})");
            Check(main.Bindings.Count == 2 && ReferenceEquals(a.Packet, main),
                "F137: исходный пакет плана не изменён (2 привязки сохранены)");
            Check(scope.MasterName == "_MB_P_MAIN" && scope.SlaveId == 7 && scope.FuncCode == 3 &&
                  scope.Address == 100 && scope.Count == 2 && scope.TimeoutMs == 200 &&
                  scope.Protocol == "TCP" && scope.BitOffset && scope.Controller == "PLC1" &&
                  scope.Station == "СТ7" && scope.Endpoint == "192.168.4.20:502",
                $"F137: адресация/входы/имя блока перенесены в зауженный пакет ({scope.Endpoint})");
            Check(ReferenceEquals(scope.ReserveTwin, reserve) && !scope.IsReserve,
                "F137/F68: связь резерва перенесена — цепочка получит нижнюю половину источников");
            scope.ColumnValues["M_Marka"] = "ИЗМЕНЕНО";
            Check(a.ColumnValues["M_Marka"] == "MARK_A",
                "F137: колонки IO_LIST скопированы (правка копии не меняет план)");

            var bindingOfReserve = new MbBinding
            {
                Tag = "TAG_R", Address = 100, Offset = 0, BlockName = "_MB_P_RESERVE",
                Typno = "T_AUTO", DataOutExpr = "_MB_P_RESERVE.DataOut[0]", Packet = reserve
            };
            var scopeR = MbPreviewScope.ScopeToBinding(bindingOfReserve, packets);
            Check(scopeR.MasterName == "_MB_P_MAIN" && !scopeR.IsReserve,
                "F137/F68: привязка reserve-пакета предпросматривается через main-блок");

            string tp = MbPreviewScope.TitleForPacket(main, "TPL_M");
            Check(tp.Contains("пакет №1") && tp.Contains("станция СТ7") && tp.Contains("PLC1") &&
                  tp.Contains("блок _MB_P_MAIN") && tp.Contains("шаблон TPL_M"),
                $"F137: заголовок пакета — «{tp}»");
            Check(MbPreviewScope.TitleForPacket(reserve, "").Contains("(резерв)"),
                "F137: заголовок reserve-пакета помечен");
            string tb = MbPreviewScope.TitleForBinding(a, "TPL_D");
            Check(tb.Contains("TAG_A") && tb.Contains("Typno T_AUTO") &&
                  tb.Contains("DataOut[0]") && tb.Contains("шаблон TPL_D"),
                $"F137: заголовок привязки — «{tb}»");
            string sp = MbPreviewScope.SummaryForPacket(main, "TPL_M");
            Check(sp.Contains("PLC1/СТ7") && sp.Contains("TCP 192.168.4.20:502") &&
                  sp.Contains("SlaveId 7") && sp.Contains("FC3") && sp.Contains("адрес 100") &&
                  sp.Contains("Count 2") && sp.Contains("привязок 2") && sp.Contains("шаблон TPL_M"),
                $"F137: сводка пакета — «{sp}»");
            string sb = MbPreviewScope.SummaryForBinding(a, "TPL_D");
            Check(sb.Contains("TAG_A") && sb.Contains("Typno T_AUTO") && sb.Contains("чтение") &&
                  sb.Contains("ширина 1") && sb.Contains("заужен"),
                $"F137: сводка привязки — «{sb}»");
        }

        /// <summary>F137: генерация тем же конвейером, что экспорт, — мастер-блок пакета и
        /// data-цепочки одного поля (значения подставлены, чужие теги не попадают).</summary>
        private static void GenerationChecks()
        {
            var packets = PreviewPackets2();
            var main = packets[0];
            var a = main.Bindings[0];
            var svc = new ScadaTemplateXmlService();

            // —— мастер-блок пакета (как в файле BufScadaPOUS) ——
            var byPacket = new Dictionary<MbPacketPlan, string> { [main] = MasterTemplateXml() };
            var gen = svc.WriteProtocolSplit(new[] { main },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                MasterTemplateXml(), null, new ScadaMbGenSettings(), templateByPacket: byPacket);
            Check(gen.PousXml.Length > 0 && gen.PousXml.Contains("_MB_P_MAIN"),
                "F137: мастер-блок пакета сгенерирован с именем блока из строки плана");
            var pages = TemplatePouLayout.BuildPages(gen.PousXml);
            Check(pages.Error.Length == 0 && pages.Pages.Count >= 1 &&
                  pages.Pages[0].Blocks.Any(b => b.IsMaster),
                $"F137: мастер-блок открывается в предпросмотре POU (ошибка: «{pages.Error}»)");
            Check(gen.PousXml.Contains("<IV>7</IV>"),
                "F137: значение входа SlaveId подставлено из строки плана (7)");

            // —— data-цепочки: весь пакет и одно поле ——
            var rules = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                StringComparer.OrdinalIgnoreCase)
            { ["T_AUTO"] = new() { ("TWO_TPL", "", "") } };
            var vars = new Dictionary<string, IReadOnlyDictionary<string,
                (string IoColumn, string Literal, string BitMode, string BitNo)>>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["TWO_TPL"] = new Dictionary<string, (string, string, string, string)>
                {
                    ["BOOL_TAG"] = ("", "MARK_BOOL", "", ""),
                    ["INT_TAG"] = ("", "MARK_INT", "", "")
                }
            };
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["TWO_TPL"] = TwoExemplarTemplateXml() };
            var dataSvc = new ScadaDataOutXmlService();
            string tpl = TwoExemplarTemplateXml();

            string packetData = dataSvc.WriteMulti(new[] { main }, tpl, gen.MasterMeta,
                new ScadaMbGenSettings(), new List<string>(), rules, named, null, vars, "TWO_TPL");
            Check(packetData.Contains("MARK_BOOL") && packetData.Contains("MARK_INT"),
                "F137: предпросмотр data-цепочек пакета показывает оба поля");

            string fieldData = dataSvc.WriteMulti(
                new[] { MbPreviewScope.ScopeToBinding(a, packets) }, tpl, gen.MasterMeta,
                new ScadaMbGenSettings(), new List<string>(), rules, named, null, vars, "TWO_TPL",
                allowDefaultTemplate: false);
            Check(fieldData.Contains("MARK_BOOL") && !fieldData.Contains("MARK_INT"),
                "F137: предпросмотр поля data — только цепочка выбранной привязки");
            Check(Regex.Matches(fieldData, "<OnePOU ").Count == 1,
                "F137: у поля data один POU (как в файле привязок)");
            Check(fieldData.Contains("_MB_P_MAIN.DataOut[0]") &&
                  !fieldData.Contains("_MB_P_MAIN.DataOut[1]"),
                "F137: в цепочке подставлен путь именно этого поля (DataOut[0])");
            Check(TemplatePouLayout.BuildPages(fieldData).Error.Length == 0,
                "F137: data-цепочка поля открывается в предпросмотре POU");
            Check(main.Bindings.Count == 2 && main.PointCount == 2,
                "F137: после предпросмотра план не изменён (2 привязки/точки)");
        }

        /// <summary>F137: «мастер + data» одним документом — публичная склейка Merge
        /// (T11 уникальны, один POUS, пустой BindingsXml не роняет разбор).</summary>
        private static void MergeChecks()
        {
            var packets = PreviewPackets2();
            var main = packets[0];
            var svc = new ScadaTemplateXmlService();
            var gen = svc.WriteProtocolSplit(new[] { main },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                MasterTemplateXml(), null, new ScadaMbGenSettings(),
                templateByPacket: new Dictionary<MbPacketPlan, string> { [main] = MasterTemplateXml() });
            string masterXml = gen.PousXml;

            Check(ReferenceEquals(svc.Merge(gen, null!), gen) && gen.PousXml == masterXml,
                "F137: склейка без второй части возвращает мастер-блок без изменений");

            string dataXml = new ScadaDataOutXmlService().WriteMulti(SimpleLogicPackets(),
                SimpleLogicTemplateXml(), new Dictionary<string, (int CardId, string Iv)>(),
                new ScadaMbGenSettings(), new List<string>());
            Check(dataXml.Length > 0 && dataXml.Contains("BufScadaPOUS"),
                "F137: data-документ для склейки сформирован");
            Check(!dataXml.Contains("DataOut["),
                "F137: логический шаблон не содержит адресных привязок (склейка проверяет POU)");

            var merged = svc.Merge(
                svc.WriteProtocolSplit(new[] { main },
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    MasterTemplateXml(), null, new ScadaMbGenSettings(),
                    templateByPacket: new Dictionary<MbPacketPlan, string> { [main] = MasterTemplateXml() }),
                new ScadaTemplateXmlService.GeneratedXml { PousXml = dataXml });
            var doc = System.Xml.Linq.XDocument.Parse(merged.PousXml);
            Check(doc.Root?.Name == "BufScadaPOUS" && doc.Root!.Elements("POUS").Count() == 1,
                "F137: «мастер + data» — один документ BufScadaPOUS/POUS");
            var t11 = doc.Descendants("Block").Select(b => (string?)b.Attribute("T11ID")).ToList();
            Check(t11.Count > 0 && t11.Count == t11.Distinct().Count(),
                $"F137: после склейки T11ID уникальны (блоков {t11.Count})");
            int mBlocks = System.Xml.Linq.XDocument.Parse(masterXml).Descendants("Block").Count();
            int dBlocks = System.Xml.Linq.XDocument.Parse(dataXml).Descendants("Block").Count();
            Check(doc.Descendants("OnePOU").Count() == 1 && t11.Count == mBlocks + dBlocks,
                $"F137: блоки обоих документов в одном POU ({mBlocks}+{dBlocks}={t11.Count})");
        }

        /// <summary>F137: предпросмотр без плана/строки — понятная причина, а не исключение.</summary>
        private static void GuardChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                var vm = new ScadaModbusBlocksViewModel(app);
                var r = vm.BuildPreview(MbPreviewKind.Master, PreviewPackets2()[0]);
                Check(!r.Ok && r.Error.Contains("Построить превью"),
                    $"F137: без построенного плана предпросмотр отказывает с подсказкой («{r.Error}»)");
                var r2 = vm.BuildPreview(MbPreviewKind.Data, null, null);
                Check(!r2.Ok && r2.Error.Length > 0 && r2.Kind == MbPreviewKind.Data &&
                      r2.Title.Length > 0,
                    "F137: без выбранной строки предпросмотр отказывает (исключения нет)");
                Check(MbPreviewResult.KindLabel(MbPreviewKind.Master) == "мастер-блок" &&
                      MbPreviewResult.KindLabel(MbPreviewKind.Data) == "data-цепочки" &&
                      MbPreviewResult.KindLabel(MbPreviewKind.Both).Contains("+"),
                    "F137: подписи видов предпросмотра для окна/журнала");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F137: интерфейс — контекстные меню обоих гридов, панели окна, вызовы VM.</summary>
        private static void UiChecks()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
            Check(xaml.Contains("Предпросмотр POU: мастер-блок пакета…") &&
                  xaml.Contains("Предпросмотр POU: data-цепочки пакета…") &&
                  xaml.Contains("Предпросмотр POU: мастер-блок + data…"),
                "F137: контекстное меню таблицы пакетов — три вида предпросмотра");
            Check(xaml.Contains("Предпросмотр POU: цепочка сигнала…"),
                "F137: контекстное меню таблицы data-привязок — предпросмотр цепочки поля");
            Check(Regex.IsMatch(xaml,
                    @"<DataGrid x:Name=""PreviewGrid""[\s\S]{0,1200}?PreviewMouseRightButtonDown=""SelectRowOnRightClick"""),
                "F137: правый клик по таблице пакетов выделяет строку");
            Check(Regex.IsMatch(xaml,
                    @"<DataGrid x:Name=""BindingsGrid""[\s\S]{0,1500}?PreviewMouseRightButtonDown=""SelectRowOnRightClick"""),
                "F137: правый клик по таблице привязок выделяет строку");

            string code = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml.cs");
            Check(code.Contains("vm.BuildPreview(kind, packet)") &&
                  code.Contains("vm.BuildPreview(kind, binding.Packet, binding)"),
                "F137: обработчики меню вызывают BuildPreview для пакета и для привязки");
            Check(code.Contains("result.Xml, result.Summary, result.Warnings"),
                "F137: окно получает XML, сводку и предупреждения генерации");

            string wndXaml = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml");
            Check(wndXaml.Contains("x:Name=\"SummaryPanel\"") &&
                  wndXaml.Contains("x:Name=\"WarningsPanel\""),
                "F137: в окне предпросмотра есть панели «что показано» и предупреждений");
            string wndCode = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml.cs");
            Check(wndCode.Contains("string? summary") && wndCode.Contains("SetWarnings") &&
                  wndCode.Contains("Предупреждения генерации"),
                "F137: конструктор окна принимает summary/warnings и рисует красную панель");
            Check(wndCode.Contains("TemplatePouPreviewWindow(string templateName, string body)"),
                "F137: старый конструктор F128 сохранён (перечни шаблонов не изменились)");

            string vmCode = ReadRepoFile(@"IO_PJT\ViewModels\ScadaModbusBlocksViewModel.cs");
            Check(vmCode.Contains("public MbPreviewResult BuildPreview(") &&
                  vmCode.Contains("MbPreviewScope.ScopeToBinding") &&
                  vmCode.Contains("allowDefaultTemplate: false") &&
                  vmCode.Contains("_s.ModbusBlocksXml.Merge"),
                "F137: предпросмотр использует те же генераторы и правила, что экспорт");
            Check(vmCode.Contains("ID условные (Base T11"),
                "F137: сводка предпросмотра предупреждает об условных ID (Base T11/card)");
        }
    }
}
