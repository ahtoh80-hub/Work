using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 43. F145: токен {M_BusBlock} в объектах data-шаблонов ============

        /// <summary>F145: имена блоков/объектов data-шаблонов резолвятся по ПЛАНУ, а не по
        /// колонкам IO_LIST. Колонки M_BusBlock/M_BusDataOut/M_BusBlockRes/M_BusDataOutRes
        /// пишутся только кнопкой «Записать привязки в IO_LIST» и могут отставать от плана
        /// (смена BlockNamePattern) — из-за этого «{M_BusBlock}_LINK» получал имя блока от
        /// прежней настройки («_MB_2622_PK_102_AI32_LINK» вместо
        /// «_MB_2622_PK_102_AI32_M_LINK»). Проверяются: приоритет плана, предупреждение
        /// F145 о расхождении, удаление пустых план-колонок, неизменность {M_Marka}.</summary>
        private static void Test43_F145BusBlockToken()
        {
            Log("=== Тест 43: F145 — {M_BusBlock} в объектах data-шаблонов ===");
            Test43PlanColumns();
            Test43Generation();
            Test43Docs();
        }

        // ---------- 1. PlanColumns: план приоритетнее IO_LIST ----------

        private static void Test43PlanColumns()
        {
            var b = new MbBinding
            {
                Tag = "2622-PK-102-01",
                BlockName = "_B_M",
                DataOutExpr = "_B_M.DataOut[4]",
                ReserveBlockName = "_B_R",
                ReserveDataOutExpr = "_B_R.DataOut[4]",
                ColumnValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["M_Marka"] = "MK",
                    ["M_BusBlock"] = "_B_OLD",
                    ["M_BusBlockRes"] = "_B_OLD_R",
                    ["M_BusDataOut"] = "_B_OLD.DataOut[4]"
                }
            };
            var p = new MbPacketPlan { No = 1, MasterName = "_B_M" };
            var warnings = new List<string>();
            var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cols = ModbusBlockPlannerService.PlanColumns(b, p, null, warnings, warned);
            Check(cols["M_BusBlock"] == "_B_M", "F145: M_BusBlock — имя блока из плана");
            Check(cols["M_BusBlockRes"] == "_B_R", "F145: M_BusBlockRes — резервный блок из плана");
            Check(cols["M_BusDataOut"] == "_B_M.DataOut[4]",
                "F145: M_BusDataOut — путь DataOut из плана");
            Check(cols["M_BusDataOutRes"] == "_B_R.DataOut[4]",
                "F145: M_BusDataOutRes — путь резерва из плана");
            Check(cols["M_Marka"] == "MK", "F145: прочие колонки не изменяются (M_Marka)");
            Check(warnings.Count(w => w.StartsWith("F145", StringComparison.Ordinal)) == 3,
                $"F145: расхождение по трём plan-колонкам — 3 предупреждения ({warnings.Count})");
            Check(warnings.Any(w => w.Contains("«_B_OLD»") && w.Contains("«_B_M»")),
                "F145: предупреждение показывает значение IO_LIST и плана");

            // повторный вызов с тем же набором warned — без дублей
            int first = warnings.Count;
            ModbusBlockPlannerService.PlanColumns(b, p, null, warnings, warned);
            Check(warnings.Count == first, "F145: предупреждение не дублируется (пакет+колонка)");

            // пусто в плане — колонка убирается (токен не разрешается, чужая ссылка не подставляется)
            var bNoRes = new MbBinding
            {
                Tag = "T2", BlockName = "_B_M", DataOutExpr = "_B_M.DataOut[0]",
                ColumnValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["M_BusBlockRes"] = "_B_OLD_R", ["M_BusDataOutRes"] = "_B_OLD_R.DataOut[0]"
                }
            };
            var cols2 = ModbusBlockPlannerService.PlanColumns(bNoRes,
                new MbPacketPlan { No = 2, MasterName = "_B_M" });
            Check(!cols2.ContainsKey("M_BusBlockRes") && !cols2.ContainsKey("M_BusDataOutRes"),
                "F145: без резерва plan-колонки убраны (устаревшее имя не подставляется)");
            Check(cols2["M_BusBlock"] == "_B_M", "F145: main-блок остаётся плановым");

            // колонки привязки пусты — fallback на колонки пакета (F23/F35)
            var bEmpty = new MbBinding
            {
                Tag = "T3", BlockName = "_B_M", DataOutExpr = "_B_M.DataOut[0]",
                ColumnValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };
            var pCols = new MbPacketPlan { No = 3, MasterName = "_B_M" };
            pCols.ColumnValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["M_Marka"] = "PKT_MK"
            };
            var cols3 = ModbusBlockPlannerService.PlanColumns(bEmpty, pCols);
            Check(cols3.TryGetValue("M_Marka", out var pktMk) && pktMk == "PKT_MK",
                "F145: пустые колонки привязки — fallback на колонки пакета");
        }

        // ---------- 2. Генерация data-файла ----------

        /// <summary>Миниатюрный data-шаблон AIR32: источник MB.DataOut[0] → LINK-объект,
        /// REQ-объект резерва и приёмник TAG_IN (структура как в MB_AIR_REAL32).</summary>
        private static string Air32DataTemplateXml() => (
            "<?xml version='1.0' encoding='UTF-8'?><BufScadaPOUS><Common/>" +
            "<POUS><OnePOU ID='9501' NAME='AIR32' Disc='REAL'><PARAMS WIDTH='600' HEIGHT='300'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='95001' GROBJTYPE='31' Info='MB.DataOut[0]'>" +
            "<Graphics X='40' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='.DataOut[0]' CI='1' CO='1' cardId='95101'><IV/></Params></Block>" +
            "<Block T11ID='95002' GROBJTYPE='31' Info='NAME_PACK_TCP_MAINE_LINK'>" +
            "<Graphics X='400' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='0' cardId='95102'><IV/></Params></Block>" +
            "<Block T11ID='95003' GROBJTYPE='31' Info='NAME_PACK_TCP_RESERVE_REQ'>" +
            "<Graphics X='400' Y='100' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='0' cardId='95103'><IV/></Params></Block>" +
            "<Block T11ID='95004' GROBJTYPE='31' Info='TAG_IN'>" +
            "<Graphics X='400' Y='160' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='1' cardId='95104'><IV/></Params></Block>" +
            "</Blocks><Links>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(200,50);(400,50);'/><FirstPoint FP='95001|False|0|0,0,100,20'/>" +
            "<LastPoint LP='95002|True||0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(200,50);(400,110);'/><FirstPoint FP='95001|False|0|0,0,100,20'/>" +
            "<LastPoint LP='95003|True||0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(200,50);(400,170);'/><FirstPoint FP='95001|False|0|0,0,100,20'/>" +
            "<LastPoint LP='95004|True||0,0,100,20'/></Link>" +
            "</Links></ISAGraf></OnePOU>" +
            "</POUS><ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>").Replace('\'', '"');

        /// <summary>Пакет чтения AI32: main-блок «_MB_ST_AI32_M» + резерв «_MB_ST_AI32_R»;
        /// columns — колонки IO_LIST точки (снимок «Записать привязки…»).</summary>
        private static MbPacketPlan Air32Packet(Dictionary<string, string> columns)
        {
            var p = new MbPacketPlan
            {
                No = 7, MasterName = "_MB_ST_AI32_M",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 20, Port = 502,
                SlaveId = 5, FuncCode = 3, Address = 0, Count = 72, TimeoutMs = 200
            };
            p.Bindings.Add(new MbBinding
            {
                Tag = "2622-PK-102-01", Address = 0, Offset = 0,
                BlockName = "_MB_ST_AI32_M",
                DataOutExpr = "_MB_ST_AI32_M.DataOut[0]",
                ReserveBlockName = "_MB_ST_AI32_R",
                ReserveDataOutExpr = "_MB_ST_AI32_R.DataOut[0]",
                DataType = "Floating", Typno = "AI32",
                ColumnValues = columns
            });
            return p;
        }

        private static Dictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>
            Air32Mapping() => new(StringComparer.OrdinalIgnoreCase)
        {
            ["NAME_PACK_TCP_MAINE_LINK"] = ("{M_BusBlock}_LINK", "", "", ""),
            ["NAME_PACK_TCP_RESERVE_REQ"] = ("{M_BusBlockRes}_REQ", "", "", ""),
            ["TAG_IN"] = ("{M_Marka}", "", "", "")
        };

        private static string Air32Write(MbPacketPlan packet, out List<string> warnings)
        {
            string tpl = Air32DataTemplateXml();
            var svc = new ScadaDataOutXmlService();
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MB_AIR_REAL32"] = tpl
            };
            var vars = new Dictionary<string, IReadOnlyDictionary<string,
                (string IoColumn, string Literal, string BitMode, string BitNo)>>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["MB_AIR_REAL32"] = Air32Mapping()
            };
            warnings = new List<string>();
            return svc.WriteMulti(new List<MbPacketPlan> { packet }, tpl,
                new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(), warnings,
                typnoMap: null, namedTemplates: named, dataVars: vars,
                dataVarsTemplateKey: "MB_AIR_REAL32");
        }

        private static void Test43Generation()
        {
            // --- A. в IO_LIST лежат УСТАРЕВШИЕ имена (прежний BlockNamePattern) ---
            var stale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["M_Marka"] = "TAG_AIR32",
                ["M_BusBlock"] = "_MB_ST_AI32",
                ["M_BusBlockRes"] = "_MB_ST_AI32_OLD_R",
                ["M_BusDataOut"] = "_MB_ST_AI32.DataOut[0]",
                ["M_BusDataOutRes"] = "_MB_ST_AI32_OLD_R.DataOut[0]"
            };
            string x = Air32Write(Air32Packet(stale), out var warnings);
            Check(x.Contains("Info=\"_MB_ST_AI32_M_LINK\""),
                "F145: LINK-объект получил имя блока ПЛАНА (_MB_ST_AI32_M_LINK)");
            Check(!x.Contains("_MB_ST_AI32_LINK"),
                "F145: устаревшего имени _MB_ST_AI32_LINK в файле нет");
            Check(HasCard(x, "_MB_ST_AI32_M_LINK") && !HasCard(x, "_MB_ST_AI32_LINK"),
                "F145: карточка LINK-объекта создана с плановым именем");
            Check(x.Contains("Info=\"_MB_ST_AI32_R_REQ\""),
                "F145: REQ-объект резерва — имя из плана (_MB_ST_AI32_R_REQ)");
            Check(!x.Contains("_MB_ST_AI32_OLD_R"),
                "F145: устаревшего имени резерва в файле нет");
            Check(x.Contains("Info=\"_TAG_AIR32\""),
                "F145: {M_Marka} разрешается как раньше (приёмник)");
            Check(x.Contains("_MB_ST_AI32_M.DataOut[0]"),
                "F145: путь источника — из плана (DataOut[0] блока _M)");
            Check(warnings.Count(w => w.StartsWith("F145", StringComparison.Ordinal)) == 4,
                $"F145: все четыре plan-колонки разошлись с IO_LIST — 4 предупреждения ({string.Join(" | ", warnings)})");
            Check(!warnings.Any(w => w.StartsWith("F33", StringComparison.Ordinal)),
                "F145: неразрешённых токенов нет (F33 отсутствует)");

            // --- B. IO_LIST ещё не обновлён (plan-колонок нет) — имена всё равно плановые ---
            var empty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["M_Marka"] = "TAG_AIR32"
            };
            string x2 = Air32Write(Air32Packet(empty), out var warnings2);
            Check(x2.Contains("Info=\"_MB_ST_AI32_M_LINK\""),
                "F145: пустые plan-колонки IO_LIST — имя LINK всё равно из плана");
            Check(!warnings2.Any(w => w.StartsWith("F145", StringComparison.Ordinal)) &&
                  !warnings2.Any(w => w.StartsWith("F33", StringComparison.Ordinal)),
                "F145: расхождения нет — предупреждений F145/F33 нет");
        }

        // ---------- 3. Документация и версия ----------

        private static void Test43Docs()
        {
            string tz = ReadRepoFile(@"Work\ТЗ.md");
            Check(tz.Contains("F145") && tz.Contains("PlanColumns"),
                "F145: ТЗ дополнено разделом про plan-колонки привязок");
            string io = ReadRepoFile(@"Work\IOclass.md");
            Check(io.Contains("F145") && io.Contains("PlanColumns"),
                "F145: журнал фич IOclass.md дополнен");
            string spec = ReadRepoFile(@"IO_PJT\AI_SPEC.md");
            Check(spec.Contains("PlanColumns"), "F145: AI_SPEC описывает PlanColumns");
            Check(AppInfo.Version == "1.55", $"F145: версия программы 1.55 — {AppInfo.Version}");
        }
    }
}
