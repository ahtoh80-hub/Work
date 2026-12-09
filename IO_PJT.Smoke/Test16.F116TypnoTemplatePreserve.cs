using System;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 16. F116: шаблоны Typno не теряются при сохранении настроек ============
        private static void Test16_F116TypnoTemplatePreserve()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.ModbusBlocks.SaveDataOutTemplate("TPL_KNOWN", BitDataTemplateXml(), "");
                app.ModbusBlocks.SaveTypnoMap(new[]
                {
                    new MbTypnoMapRule
                    {
                        Typno = "DOR16_BIT",
                        Template = "MISSING_TPL",
                        Exemplar = "MB_DO_WORD16_HOLDING_RES",
                        Size = "32bit"
                    }
                });

                var vm = new ScadaModbusBlocksViewModel(app);
                Check(vm.DataOutTemplateNames.Any(n =>
                        string.Equals(n, "MISSING_TPL", StringComparison.OrdinalIgnoreCase)),
                    "F116: имя шаблона из правила Typno осталось в DataOutTemplateNames");
                Check(vm.TypnoRules.Any(r =>
                        string.Equals(r.Template, "MISSING_TPL", StringComparison.OrdinalIgnoreCase)),
                    "F116: Template правила Typno загружен из SCADA_TYPNO_MAP");

                // Имитация поведения редактируемого ComboBox: при любом изменении
                // ItemsSource WPF может очистить Text и через TwoWay-привязку обнулить
                // Template у правил. Это и было причиной потери данных.
                vm.DataOutTemplateNames.CollectionChanged += (_, _) =>
                {
                    foreach (var rule in vm.TypnoRules) rule.Template = "";
                };

                // Новый шаблон в БД заставит SaveSettings перечитать ItemsSource
                // (в коллекции vm его ещё нет) и запустить имитацию очистки ComboBox.
                app.ModbusBlocks.SaveDataOutTemplate("TPL_NEW", BitDataTemplateXml(), "");
                // F135: настройки «основного data-шаблона» больше нет — сохранение только
                // перечитывает перечни (имитация очистки ComboBox остаётся в силе)
                vm.SaveAllSettingsCommand.Execute(null);

                var saved = app.ModbusBlocks.LoadTypnoMap()
                    .FirstOrDefault(r => string.Equals(r.Typno, "DOR16_BIT",
                        StringComparison.OrdinalIgnoreCase));
                Check(saved != null &&
                      string.Equals(saved.Template, "MISSING_TPL", StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(saved.Exemplar, "MB_DO_WORD16_HOLDING_RES",
                          StringComparison.OrdinalIgnoreCase),
                    "F116: после «Сохранить настройки» Template и Exemplar сохранены в БД");
                Check(vm.DataOutTemplateNames.Any(n =>
                        string.Equals(n, "MISSING_TPL", StringComparison.OrdinalIgnoreCase)),
                    "F116: после перечитывания шаблонов имя MISSING_TPL не пропало из списка");
            }
            finally { DeleteDb(db); }
        }
    }
}
