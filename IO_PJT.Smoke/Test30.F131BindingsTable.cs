using System;
using System.IO;
using System.Linq;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 30. F131: таблица привязок — имя и опечатки ============

        private static void Test30_F131BindingsTable()
        {
            Log("=== Тест 30: F131 — «Таблица data привязок из IO List», опечатки ===");

            string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
            Check(xaml.Length > 0, "F131: XAML окна генерации блоков Modbus найден");
            if (xaml.Length == 0) return;

            Check(xaml.Contains("Header=\"Таблица data привязок из IO List\""),
                "F131: группа переименована в «Таблица data привязок из IO List»");
            Check(!xaml.Contains("Header=\"Привязки (DataOut)"),
                "F131: старый заголовок «Привязки (DataOut) — M_BusBlock…» убран");
            // F133: внешний ползунок убран (осталась штатная прокрутка таблицы) — см. тест 32
            Check(xaml.Contains("x:Name=\"BindingsGrid\""),
                "F131: у таблицы привязок есть имя BindingsGrid");
            Check(xaml.Contains("ui:GridColumnStretch.Proportional=\"False\""),
                "F131: широкая таблица привязок исключена из F130 (фиксированные ширины + прокрутка)");
            Check(xaml.Contains("Width=\"220\"") && !xaml.Contains("Header=\"Тег IO_LIST\" Binding=\"{Binding Tag}\" Width=\"*\""),
                "F131: колонка «Тег IO_LIST» получила фиксированную ширину (нет единственной тянущейся колонки)");

            // известные артефакты удвоенных/утроенных букв не должны вернуться в интерфейс
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaModbusBlocksViewModel.cs");
            string excel = ReadRepoFile(@"IO_PJT\Models\ExcelRowData.cs");
            string plan = ReadRepoFile(@"IO_PJT\Models\ModbusBlockPlan.cs");
            Check(!vm.Contains("ЗЗЗаписать") && !vm.Contains("ЗЗаписать"),
                "F131: нет опечаток «ЗЗЗаписать»/«ЗЗаписать» (кнопка «Записать привязки в IO_LIST»)");
            Check(!excel.Contains("параллленно") && !plan.Contains("иИмя"),
                "F131: исправлены однотипные опечатки («параллельно», «имя объекта»)");
        }

        /// <summary>Файл репозитория: сначала от корня, затем на уровень выше (запуск из bin).</summary>
        private static string ReadRepoFile(string relative)
        {
            if (File.Exists(relative)) return File.ReadAllText(relative);
            string up = Path.Combine("..", relative);
            return File.Exists(up) ? File.ReadAllText(up) : "";
        }
    }
}
