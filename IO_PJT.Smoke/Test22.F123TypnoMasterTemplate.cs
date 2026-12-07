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
        // ============ 22. F123: мастер-шаблон Modbus по Typno ============

        /// <summary>F123: правило SCADA_TYPNO_MAP.MasterTemplate задаёт мастер-шаблон
        /// Modbus-блока для пакетов этого Typno (приоритетнее шаблона станции F29).</summary>
        private static void Test22_F123TypnoMasterTemplate()
        {
            Log("=== Тест 22: F123 — мастер-шаблон Modbus по Typno ===");
            string bodyA = MasterTemplateXml().Replace("SLAVEID", "MASTER_A");
            string bodyB = MasterTemplateXml().Replace("SLAVEID", "MASTER_B");

            // 1) правило Typno → тело мастер-шаблона (+ предупреждения)
            var rules = new List<MbTypnoMapRule>
            {
                new() { Typno = "T_A", MasterTemplate = "TPL_A" },
                new() { Typno = "T_B", MasterTemplate = "TPL_B" },
                new() { Typno = "T_MISS", MasterTemplate = "NO_SUCH" },
                new() { Typno = "T_A", MasterTemplate = "TPL_B" }
            };
            var bodies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["TPL_A"] = bodyA, ["TPL_B"] = bodyB };
            var warns = new List<string>();
            var byTypno = ScadaModbusBlocksViewModel.MasterTemplateByTypno(rules, bodies, warns);
            Check(byTypno.Count == 2 &&
                  byTypno.TryGetValue("T_A", out var a1) && a1 == bodyA &&
                  byTypno.TryGetValue("T_B", out var b1) && b1 == bodyB,
                "F123: Typno → тело мастер-шаблона (T_A→A, T_B→B)");
            Check(warns.Any(w => w.Contains("NO_SUCH")) &&
                  warns.Any(w => w.Contains("несколько разных")),
                "F123: предупреждения — шаблон не найден / конфликт шаблонов одного Typno");


            // 2) пакет с одним Typno → его шаблон; смешанный — fallback
            var p1 = MasterPackets()[0];
            p1.Station = "STX";
            p1.Bindings[0].Typno = "T_A";
            var p2 = new MbPacketPlan
            {
                No = 2, MasterName = "_MB_Y_MAIN", Station = "STY",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 12, Port = 502,
                SlaveId = 9, FuncCode = 3, Address = 0, Count = 2, TimeoutMs = 200
            };
            p2.Bindings.Add(new MbBinding { Tag = "T_B_TAG", Address = 0, Offset = 0,
                BlockName = p2.MasterName, DataType = "INT", Typno = "T_B" });
            var p3 = new MbPacketPlan
            {
                No = 3, MasterName = "_MB_Z_MAIN", Station = "STZ",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 13, Port = 502,
                SlaveId = 10, FuncCode = 3, Address = 0, Count = 2, TimeoutMs = 200
            };
            p3.Bindings.Add(new MbBinding { Tag = "MIX_A", Address = 0, Offset = 0,
                BlockName = p3.MasterName, DataType = "BOOL", Typno = "T_A" });
            p3.Bindings.Add(new MbBinding { Tag = "MIX_B", Address = 1, Offset = 1,
                BlockName = p3.MasterName, DataType = "INT", Typno = "T_B" });
            var packetWarns = new List<string>();
            var byPacket = ScadaModbusBlocksViewModel.MasterTemplateByPacket(
                new[] { p1, p2, p3 }, byTypno, packetWarns);
            Check(byPacket.Count == 2 && byPacket[p1] == bodyA && byPacket[p2] == bodyB,
                "F123: пакет с одним Typno получает свой мастер-шаблон (p1→A, p2→B)");
            Check(!byPacket.ContainsKey(p3) &&
                  packetWarns.Any(w => w.Contains("разные мастер-шаблоны")),
                "F123: смешанный пакет (разные шаблоны) — предупреждение, fallback станции/протокола");

            // 3) генерация: шаблон по Typno пакета приоритетнее шаблона станции
            var svc = new ScadaTemplateXmlService();
            var stationMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["STX"] = bodyB };
            var packetMap = new Dictionary<MbPacketPlan, string> { [p1] = bodyA };
            var gen = svc.WriteProtocolSplit(new[] { p1 }, stationMap, bodyB, null,
                new ScadaMbGenSettings(), templateByPacket: packetMap);
            Check(gen.PousXml.Contains("MASTER_A") && !gen.PousXml.Contains("MASTER_B"),
                "F123: генерация берёт мастер-шаблон по Typno пакета (приоритетнее станции)");

            // 4) сохранение/чтение MasterTemplate в SCADA_TYPNO_MAP
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                int n = app.ModbusBlocks.SaveTypnoMap(new[]
                {
                    new MbTypnoMapRule { Typno = "T_A", Template = "READ", MasterTemplate = "TPL_A" },
                    new MbTypnoMapRule { Typno = "T_B", MasterTemplate = "TPL_B" }
                });
                var loaded = app.ModbusBlocks.LoadTypnoMap();
                Check(n == 2 &&
                      loaded.Any(r => r.Typno == "T_A" && r.MasterTemplate == "TPL_A") &&
                      loaded.Any(r => r.Typno == "T_B" && r.MasterTemplate == "TPL_B"),
                    "F123: мастер-шаблон по Typno сохраняется и читается в SCADA_TYPNO_MAP");
            }
            finally
            {
                DeleteDb(db);
            }
        }
    }
}
