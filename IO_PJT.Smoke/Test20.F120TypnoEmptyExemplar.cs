using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 20. F120: пустой «Эталон» в SCADA_TYPNO_MAP ============

        /// <summary>F120: эталон BOOL — источник .DataOut[0] → простой тег BOOL_TAG.</summary>
        private static string BoolExemplarPouXml() => (
            "<OnePOU ID='9301' NAME='BOOL' Disc='BOOL'><PARAMS WIDTH='600' HEIGHT='300'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='93101' GROBJTYPE='31' Info='MB.DataOut[0]'>" +
            "<Graphics X='40' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='.DataOut[0]' CI='1' CO='1' cardId='93201'><IV/></Params></Block>" +
            "<Block T11ID='93102' GROBJTYPE='31' Info='BOOL_TAG'>" +
            "<Graphics X='400' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='1' cardId='93202'><IV/></Params></Block>" +
            "</Blocks><Links>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(200,50);(400,50);'/><FirstPoint FP='93101|False|0|0,0,100,20'/>" +
            "<LastPoint LP='93102|True||0,0,100,20'/></Link>" +
            "</Links></ISAGraf></OnePOU>").Replace('\'', '"');

        /// <summary>F120: эталон INT — источник .DataOut[0] → простой тег INT_TAG.</summary>
        private static string IntExemplarPouXml() => (
            "<OnePOU ID='9401' NAME='INT' Disc='INT'><PARAMS WIDTH='600' HEIGHT='300'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='94101' GROBJTYPE='31' Info='MB.DataOut[0]'>" +
            "<Graphics X='40' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='.DataOut[0]' CI='1' CO='1' cardId='94201'><IV/></Params></Block>" +
            "<Block T11ID='94102' GROBJTYPE='31' Info='INT_TAG'>" +
            "<Graphics X='400' Y='40' WIDTH='160' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='1' cardId='94202'><IV/></Params></Block>" +
            "</Blocks><Links>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(200,50);(400,50);'/><FirstPoint FP='94101|False|0|0,0,100,20'/>" +
            "<LastPoint LP='94102|True||0,0,100,20'/></Link>" +
            "</Links></ISAGraf></OnePOU>").Replace('\'', '"');

        /// <summary>F120: data-шаблон с двумя эталонами (BOOL и INT) — по маркерам
        /// значений доказываем, какой эталон выбран при пустом «Эталонe» правила.</summary>
        private static string TwoExemplarTemplateXml() =>
            "<?xml version='1.0' encoding='UTF-8'?><BufScadaPOUS><Common/><POUS>" +
            BoolExemplarPouXml() + IntExemplarPouXml() +
            "</POUS><ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>";

        /// <summary>F120: один пакет, две привязки ОДНОГО Typno разных типов (BOOL и
        /// 16-Bit Signed) — пустой «Эталон» правила должен выбрать BOOL/INT по типу.</summary>
        private static List<MbPacketPlan> TwoTypePackets()
        {
            var p = new MbPacketPlan
            {
                No = 1, MasterName = "_MB_F120",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 20, Port = 502,
                SlaveId = 5, FuncCode = 3, Address = 0, Count = 5, TimeoutMs = 200
            };
            p.Bindings.Add(new MbBinding
            {
                Tag = "1130-MXA-B01", Address = 0, Offset = 0, BlockName = "_MB_F120",
                DataType = "BOOL", Typno = "T_AUTO",
                ColumnValues = new Dictionary<string, string> { ["M_Marka"] = "TAG_BOOL" }
            });
            p.Bindings.Add(new MbBinding
            {
                Tag = "1130-MXA-W01", Address = 1, Offset = 1, BlockName = "_MB_F120",
                DataType = "16-Bit Signed", Typno = "T_AUTO",
                ColumnValues = new Dictionary<string, string> { ["M_Marka"] = "TAG_INT" }
            });
            return new List<MbPacketPlan> { p };
        }


        /// <summary>F120: «Эталон» правила Typno можно не задавать — при генерации он
        /// выбирается по типу сигнала (M_DataType: BOOL/bit → BOOL, Floating → REAL,
        /// 32-/64-Bit → DINT, иначе INT); правило с пустым эталоном не теряется при
        /// сохранении и считается сопоставленным в статусе F98.</summary>
        private static void Test20_F120TypnoEmptyExemplar()
        {
            Log("=== Тест 20: F120 — пустой эталон Typno (тип по M_DataType) ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                string tpl = TwoExemplarTemplateXml();
                var svc = new ScadaDataOutXmlService();

                Check(ScadaDataOutXmlService.MapTypeKey("BOOL") == "BOOL" &&
                      ScadaDataOutXmlService.MapTypeKey("Bit") == "BOOL" &&
                      ScadaDataOutXmlService.MapTypeKey("16-Bit Signed") == "INT" &&
                      ScadaDataOutXmlService.MapTypeKey("32-Bit Floating") == "REAL" &&
                      ScadaDataOutXmlService.MapTypeKey("32-Bit Signed") == "DINT",
                    "F120: тип сигнала → ключ эталона (BOOL/Bit→BOOL, 16-Bit→INT, Floating→REAL, 32-Bit→DINT)");

                // 1) сохранение правил: пустой эталон допустим, без Typno — отбрасывается
                int n = app.ModbusBlocks.SaveTypnoMap(new[]
                {
                    new MbTypnoMapRule { Typno = "T_AUTO", Template = "TWO_TPL", Exemplar = "" },
                    new MbTypnoMapRule { Typno = "T_MAIN", Template = "", Exemplar = "" },
                    new MbTypnoMapRule { Typno = "", Template = "NO_TYPNO", Exemplar = "BOOL" }
                });
                var saved = app.ModbusBlocks.LoadTypnoMap();
                Check(n == 2 && saved.Count == 2 &&
                      saved.Any(r => r.Typno == "T_AUTO" && r.Exemplar.Length == 0 &&
                                     r.Template == "TWO_TPL") &&
                      saved.Any(r => r.Typno == "T_MAIN" && r.Exemplar.Length == 0 &&
                                     r.Template.Length == 0),
                    "F120: пустой «Эталон» сохраняется в SCADA_TYPNO_MAP (строка без Typno отброшена)");


                // 2) генерация: пустой эталон → эталон по типу КАЖДОЙ привязки
                var map = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["T_AUTO"] = new() { ("TWO_TPL", "", "") }
                };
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
                { ["TWO_TPL"] = tpl };
                var warnings = new List<string>();
                string xml = svc.WriteMulti(TwoTypePackets(), tpl,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    warnings, map, named, null, vars, "TWO_TPL");
                Check(xml.Contains("MARK_BOOL") && xml.Contains("MARK_INT"),
                    "F120: пустой эталон → BOOL-привязка по эталону BOOL, INT-привязка по эталону INT");
                Check(!warnings.Any(w => w.Contains("не сопоставлен")) &&
                      !warnings.Any(w => w.Contains("нет эталона")),
                    $"F120: правило с пустым эталоном не даёт ошибок генерации ({warnings.Count} предупр.)");

                // 3) явный эталон по-прежнему приоритетен (регресс F51)
                var mapExplicit = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["T_AUTO"] = new() { ("TWO_TPL", "BOOL", "") }
                };
                string xmlExplicit = svc.WriteMulti(TwoTypePackets(), tpl,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    new List<string>(), mapExplicit, named, null, vars, "TWO_TPL");
                Check(xmlExplicit.Contains("MARK_BOOL") && !xmlExplicit.Contains("MARK_INT"),
                    "F120: явный эталон правила (BOOL) приоритетнее типа привязки (регресс F51)");

                // 4) статус F98: правило с пустым эталоном — не «без правила»
                string status = ScadaModbusBlocksViewModel.BuildDataTemplatesText(
                    new[] { "T_AUTO" },
                    new[]
                    {
                        new MbTypnoMapRule { Typno = "T_AUTO", Template = "TWO_TPL", Exemplar = "" }
                    },
                    new[] { new MbDataOutTemplate { Name = "TWO_TPL", Body = tpl, Version = 1, SavedAt = "" } },
                    "шаблон ок");
                Check(status.Contains("T_AUTO → TWO_TPL") &&
                      status.Contains("(эталон по типу)") &&
                      !status.Contains("без правила Typno: T_AUTO"),
                    $"F120: статус F98 показывает правило с пустым эталоном ({status})");
            }
            finally
            {
                DeleteDb(db);
            }
        }
    }
}

