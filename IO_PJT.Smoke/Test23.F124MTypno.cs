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
        // ============ 23. F124: M_Typno для Modbus ============

        /// <summary>F124: генерация Modbus использует M_Typno; поле Typno оставлено для логики.</summary>
        private static void Test23_F124MTypnoModbus()
        {
            Log("=== Тест 23: F124 — M_Typno для Modbus ===");
            Check(FieldRegistry.HasColumn("M_Typno") &&
                  Schema.DataColumns.Contains("M_Typno") &&
                  FieldRegistry.Columns.Length == Schema.DataColumns.Length,
                "F124: M_Typno есть в FieldRegistry и Schema.DataColumns (длины совпадают)");

            static IoPoint Pt(string tag, string? typno, string? mtypno) => new()
            {
                Identification = new Identification { Tag = tag, Typno = typno, IoType = "AI-COM" },
                Modbus = new Modbus
                {
                    PlcTag = tag + "_PLC", Address = "10", FuncCode = "03",
                    DataType = "16-Bit Unsigned", SlaveStation = "ST100",
                    SlaveIdMain = "192.168.4.10", MTypno = mtypno
                }
            };
            var svc = new ModbusBlockPlannerService(NewDbPath());
            var plan = svc.BuildPlan(new[]
            {
                Pt("T-MB", "LOGIC_ONLY", "MB_A"),
                Pt("T-NONE", "LOGIC_ONLY", null)
            }, new ScadaMbGenSettings { DefaultPort = 502 }, new List<MbSlaveIdRule>(), "MB_TCP_MASTER_1");
            var bindings = plan.Packets.Where(p => !p.IsReserve).SelectMany(p => p.Bindings).ToList();
            Check(bindings.Count == 1 && bindings[0].Typno == "MB_A",
                $"F124: Modbus-привязка берёт Typno из M_Typno (факт {bindings.Count}/{bindings.FirstOrDefault()?.Typno})");
            Check(plan.SkippedNoTypno == 1,
                $"F124: точка без M_Typno вне Modbus-генерации (факт {plan.SkippedNoTypno})");

            // логика по-прежнему по Typno (не M_Typno)
            var logicPts = new[] { Pt("T-MB", "LOGIC_ONLY", "MB_A") };
            var mapTypno = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
            { ["LOGIC_ONLY"] = new() { ("LOGIC", "", "") } };
            var mapM = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
            { ["MB_A"] = new() { ("LOGIC", "", "") } };
            var byTypno = ScadaModbusBlocksViewModel.BuildLogicPackets(logicPts, mapTypno, new[] { "LOGIC" });
            var byM = ScadaModbusBlocksViewModel.BuildLogicPackets(logicPts, mapM, new[] { "LOGIC" });
            Check(byTypno.Count == 1 && byM.Count == 0,
                "F124: логика по-прежнему использует Typno (M_Typno её не включает)");

            // миграция: старая таблица без M_Typno получает колонку и копию Typno
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                string cs = "Provider=Microsoft.ACE.OLEDB.12.0;Data Source=" + db + ";";
                using (var cn = new OleDbConnection(cs))
                {
                    cn.Open();
                    using (var c = new OleDbCommand("ALTER TABLE [IO_LIST] DROP COLUMN [M_Typno]", cn))
                        c.ExecuteNonQuery();
                    using (var c = new OleDbCommand("INSERT INTO [IO_LIST] ([Tag],[Typno]) VALUES (?,?)", cn))
                    {
                        c.Parameters.AddWithValue("?", "F124-OLD");
                        c.Parameters.AddWithValue("?", "OLD_TYPNO");
                        c.ExecuteNonQuery();
                    }
                }
                new TableCreator(db).EnsureColumns(Schema.DefaultTable);
                string? mt = null;
                using (var cn = new OleDbConnection(cs))
                {
                    cn.Open();
                    using var c = new OleDbCommand("SELECT [M_Typno] FROM [IO_LIST] WHERE [Tag]=\u0027F124-OLD\u0027", cn);
                    object? v = c.ExecuteScalar();
                    mt = v == null || v is DBNull ? null : Convert.ToString(v);
                }
                Check(mt == "OLD_TYPNO",
                    $"F124: миграция копирует Typno → M_Typno (факт «{mt}»)");
            }
            finally
            {
                DeleteDb(db);
            }
        }
    }
}
