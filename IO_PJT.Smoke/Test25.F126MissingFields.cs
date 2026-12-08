using System;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 25. F126: минимальная достаточность данных ============

        /// <summary>F126: при пустом превью показываются незаполненные обязательные поля.</summary>
        private static void Test25_F126MissingFields()
        {
            Log("=== Тест 25: F126 — минимальная достаточность данных ===");
            var p1 = new IoPoint(); // нет Modbus
            var p2 = new IoPoint { Modbus = new Modbus { PlcTag = "A", FuncCode = "03", Address = "10", SlaveIdMain = "192.168.4.10" } };
            var p3 = new IoPoint { Modbus = new Modbus { PlcTag = "B", MTypno = "T", FuncCode = "", Address = "", SlaveIdMain = "" } };
            var miss = ScadaModbusBlocksViewModel.MissingModbusFields(new[] { p1, p2, p3 });
            bool Has(string f, int n) => miss.Any(m => m.Field == f && m.Count == n);
            Check(Has("M_PlcTag", 1) && Has("M_Typno", 1) && Has("M_FuncCode", 1) &&
                  Has("M_Address", 1) && Has("M_SlaveIdMain (IP)", 1),
                "F126: найдены незаполненные обязательные поля (M_Typno, M_FuncCode, M_Address, IP)");
            string msg = ScadaModbusBlocksViewModel.BuildMissingFieldsMessage(miss, 3);
            Check(msg.Contains("M_FuncCode") && msg.Contains("---") == false, msg);
            string ok = ScadaModbusBlocksViewModel.BuildMissingFieldsMessage(Array.Empty<(string, int)>(), 5);
            Check(ok.Contains("обязательные поля заполнены"), ok);
        }
    }
}
