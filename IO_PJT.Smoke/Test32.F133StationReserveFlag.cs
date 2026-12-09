using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 32. F133: станции slave — признак резервирования, интерфейс ============

        /// <summary>F133: в таблице станций slave колонка «Мастер шаблона» (F29) заменена
        /// признаком резервирования «Резерв. master» (SCADA_MB_SLAVE_RULES.Reserve): мастер-шаблон
        /// выбирается по Typno (F123, M_Typno), иначе по протоколу (F125). У «Таблицы data
        /// привязок» убран внешний ползунок (F131) — остаётся штатная полоса прокрутки.</summary>
        private static void Test32_F133StationReserveFlag()
        {
            Log("=== Тест 32: F133 — резервирование станции вместо мастер-шаблона, ползунок ===");

            // 1) DDL, колонка и миграция старой таблицы
            Check(Schema.CreateScadaMbSlaveRulesTable.Contains("[Reserve] YESNO"),
                "F133: DDL SCADA_MB_SLAVE_RULES содержит [Reserve] YESNO");
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                var cols = creator.GetColumns(Schema.ScadaMbSlaveRulesTable);
                Check(cols.Contains("Reserve"), "F133: колонка Reserve создана в SCADA_MB_SLAVE_RULES");

                // 2) миграция старой базы: строки уже есть, колонки Reserve нет → добавляется,
                // у существующих строк значение NULL (читается как «резервирование включено»)
                creator.ExecuteSql($"ALTER TABLE [{Schema.ScadaMbSlaveRulesTable}] DROP COLUMN [Reserve]");
                bool dropped = !creator.GetColumns(Schema.ScadaMbSlaveRulesTable).Contains("Reserve");
                creator.ExecuteSql($"INSERT INTO [{Schema.ScadaMbSlaveRulesTable}] " +
                                   "([Station], [SlaveId]) VALUES ('ST_OLD', 9)");
                creator.EnsureServiceTables();
                Check(dropped && creator.GetColumns(Schema.ScadaMbSlaveRulesTable).Contains("Reserve"),
                    "F133: миграция старой БД — колонка Reserve добавляется автоматически");
                var app = new AppServices(db);
                var old = app.ModbusBlocks.LoadSlaveRules();
                Check(old.Any(r => r.Station == "ST_OLD" && r.Reserve),
                    $"F133: у старой строки (NULL в Reserve) резервирование включено " +
                    $"(строк {old.Count})");

                // 3) сохранение/чтение признака
                app.ModbusBlocks.SaveSlaveRules(new[]
                {
                    new MbSlaveIdRule { Station = "ST_OFF", SlaveId = 5, Reserve = false },
                    new MbSlaveIdRule { Station = "ST_ON", SlaveId = 6, Reserve = true }
                });
                var loaded = app.ModbusBlocks.LoadSlaveRules();
                Check(loaded.Count == 2 &&
                      loaded.First(r => r.Station == "ST_OFF").Reserve == false &&
                      loaded.First(r => r.Station == "ST_ON").Reserve == true,
                    "F133: признак резервирования сохраняется и читается в SCADA_MB_SLAVE_RULES");
                Check(new MbSlaveIdRule().Reserve && new MbSlaveIdRule().MasterTemplate == "",
                    "F133: у нового правила Reserve = true (резервирование по умолчанию)");
            }
            finally { DeleteDb(db); }

            // 3) планировщик: выключенный признак → резервные пакеты не создаются
            var svc = new ModbusBlockPlannerService(NewDbPath()); // БД для BuildPlan не нужна
            var points = new List<IoPoint>
            {
                MbPoint("T-1", "PLC_A", "10", "TYP1", Ip12),
                MbPoint("T-2", "PLC_B", "11", "TYP1", Ip12)
            };
            var settings = new ScadaMbGenSettings { DefaultPort = 502 };
            var offPlan = svc.BuildPlan(points, settings, new List<MbSlaveIdRule>
            {
                new() { Station = "ST100", SlaveId = 8, Reserve = false }
            }, "MB_TCP_MASTER_1");
            Check(offPlan.ReservePackets == 0 &&
                  offPlan.Packets.Count(p => !p.IsReserve) >= 1 &&
                  offPlan.Packets.All(p => p.ReserveTwin == null),
                $"F133: резервирование off — только main-пакеты (reserve {offPlan.ReservePackets})");
            Check(offPlan.Warnings.Any(w => w.Contains("F133") && w.Contains("резервирование отключено")),
                "F133: предупреждение «резервирование отключено, хотя резервный IP заполнен»");
            var onPlan = svc.BuildPlan(points, settings, new List<MbSlaveIdRule>
            {
                new() { Station = "ST100", SlaveId = 8, Reserve = true }
            }, "MB_TCP_MASTER_1");
            Check(onPlan.ReservePackets == 1 && onPlan.Packets.Any(p => p.ReserveTwin != null),
                $"F133: регресс — с включённым признаком создаётся пара main+RESERVE (reserve {onPlan.ReservePackets})");

            // 4) интерфейс: колонки станций и ползунок таблицы привязок
            string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
            Check(xaml.Length > 0, "F133: XAML окна генерации блоков Modbus найден");
            int stStart = xaml.IndexOf("Станции slave", StringComparison.Ordinal);
            int stEnd = xaml.IndexOf("Сопоставление Typno", StringComparison.Ordinal);
            string stationGrid = stStart >= 0 && stEnd > stStart
                ? xaml.Substring(stStart, stEnd - stStart) : "";
            Check(stationGrid.Length > 0 && !stationGrid.Contains("Tpl&#10;packet") &&
                  !stationGrid.Contains("{Binding MasterTemplate,"),
                "F133: колонка «Мастер шаблона» убрана из таблицы станций slave");
            Check(xaml.Contains("Header=\"Резерв.&#10;master\"") &&
                  xaml.Contains("Binding=\"{Binding Reserve, UpdateSourceTrigger=PropertyChanged}\""),
                "F133: в таблице станций есть признак «Резерв. master» (Binding Reserve)");
            Check(!xaml.Contains("BindingsHSlider") && !xaml.Contains("GridScrollSync"),
                "F133: внешний ползунок под таблицей привязок убран (остался один — штатный)");
            Check(xaml.Contains("x:Name=\"BindingsGrid\"") &&
                  xaml.Contains("HorizontalScrollBarVisibility=\"Auto\""),
                "F133: у таблицы привязок штатная горизонтальная прокрутка (Auto)");
            string code = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml.cs");
            Check(!code.Contains("GridScrollSync"), "F133: код окна не подключает GridScrollSync");

            // 5) экспорт больше не выбирает шаблон по станции (F29 отменён)
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaModbusBlocksViewModel.cs");
            Check(vm.Contains("F133: F29 отменён") && !vm.Contains("rule?.MasterTemplate"),
                "F133: экспорт не строит «станция → мастер-шаблон» (только Typno/протокол)");
        }
    }
}
