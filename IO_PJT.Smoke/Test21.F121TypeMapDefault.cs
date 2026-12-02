using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 21. F121: тип по умолчанию в SCADA_TYPE_MAP ============

        /// <summary>F121: строка SCADA_TYPE_MAP с ПУСТЫМ «Тип в IO List» (Source = null) задаёт
        /// тип SCADA по умолчанию для точек с незаполненным M_DataType; при заполненном типе
        /// работают обычные правила (без соответствия — исходный тип + UnmappedTypes).</summary>
        private static void Test21_F121TypeMapDefault()
        {
            Log("=== Тест 21: F121 — тип по умолчанию в SCADA_TYPE_MAP (пустой M_DataType) ===");
            var map = new List<ScadaTypeMapping>
            {
                new() { Source = "BOOL", Target = "BOOL" },
                new() { Source = "", Target = "INT" },      // F121: тип по умолчанию
                new() { Source = "32-Bit Floating", Target = "REAL" },
                new() { Source = "", Target = "WORD" },     // дубль по умолчанию — игнорируется
                new() { Source = "16-Bit Signed", Target = "" } // без Target — не правило
            };
            Check(ScadaTechObjectService.MapDataType("", map, null) == "INT" &&
                  ScadaTechObjectService.MapDataType(null, map, null) == "INT" &&
                  ScadaTechObjectService.MapDataType("   ", map, null) == "INT",
                "F121: пустой M_DataType → тип по умолчанию из строки с пустым Source (INT)");
            Check(ScadaTechObjectService.MapDataType("BOOL", map, null) == "BOOL" &&
                  ScadaTechObjectService.MapDataType("32-Bit Floating", map, null) == "REAL",
                "F121: заполненный M_DataType — обычное соответствие (тип по умолчанию не мешает)");
            Check(ScadaTechObjectService.MapDataType("16-Bit Signed", map, null) == "16-Bit Signed" &&
                  ScadaTechObjectService.MapDataType("Unknown-Type", map, null) == "Unknown-Type",
                "F121: нет соответствия (в т.ч. Target пуст) — исходный тип (регресс)");

            var noDefault = new List<ScadaTypeMapping> { new() { Source = "BOOL", Target = "BOOL" } };
            var emptyResult = new ScadaBuildResult();
            Check(ScadaTechObjectService.MapDataType("", noDefault, emptyResult) == "" &&
                  emptyResult.UnmappedTypes == 0,
                "F121: без строки по умолчанию пустой M_DataType остаётся пустым (прежнее поведение)");

            var unmapped = new ScadaBuildResult();
            Check(ScadaTechObjectService.MapDataType("No-Such", noDefault, unmapped) == "No-Such" &&
                  unmapped.UnmappedTypes == 1,
                "F121: несопоставленный непустой тип считается UnmappedTypes (регресс)");


            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var svc = new ScadaTechObjectService(db);

                // BuildRows: точка без M_DataType получает тип по умолчанию
                static IoPoint Pt(string tag, string? dataType) => new()
                {
                    Identification = new Identification { Tag = tag },
                    Modbus = new Modbus { PlcTag = tag + "_PLC", DataType = dataType }
                };
                var build = svc.BuildRows(
                    new[] { Pt("TAG_EMPTY", null), Pt("TAG_BOOL", "BOOL"), Pt("TAG_UNMAPPED", "No-Such") },
                    new ScadaGenSettings(), map);
                var rowEmpty = build.Rows.FirstOrDefault(r => r.SourceTag == "TAG_EMPTY");
                var rowBool = build.Rows.FirstOrDefault(r => r.SourceTag == "TAG_BOOL");
                Check(rowEmpty != null && rowEmpty.ObjType == "INT" &&
                      rowBool != null && rowBool.ObjType == "BOOL" &&
                      build.UnmappedTypes == 1,
                    $"F121: BuildRows — пустой M_DataType → тип по умолчанию (INT), BOOL → BOOL, несопоставленный учтён ({rowEmpty?.ObjType}/{rowBool?.ObjType}/{build.UnmappedTypes})");

                // сохранение/чтение: строка по умолчанию одна, без Target — отбрасывается
                int n = svc.SaveTypeMappings(new[]
                {
                    new ScadaTypeMapping { Source = "BOOL", Target = "BOOL" },
                    new ScadaTypeMapping { Source = "", Target = "INT" },
                    new ScadaTypeMapping { Source = " ", Target = "WORD" },        // дубль по умолчанию
                    new ScadaTypeMapping { Source = "8-Bit Signed", Target = "" }  // без Target
                });
                var loaded = svc.LoadTypeMappings();
                Check(n == 2 && loaded.Count == 2 &&
                      loaded.Any(m => m.Source.Length == 0 && m.Target == "INT") &&
                      loaded.Count(m => m.Source.Length == 0) == 1,
                    $"F121: тип по умолчанию сохраняется в SCADA_TYPE_MAP (строк {loaded.Count}, по умолчанию {loaded.Count(m => m.Source.Length == 0)})");
                Check(ScadaTechObjectService.MapDataType(null, loaded, null) == "INT",
                    "F121: после перезагрузки пустой M_DataType получает тип по умолчанию (INT)");
            }
            finally
            {
                DeleteDb(db);
            }
        }
    }
}
