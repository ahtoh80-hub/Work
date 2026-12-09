using System;
using System.Linq;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 33. F134: шаблоны только из БД, выбор активного в перечнях ============

        /// <summary>F134: инлайн-редакторы XML удалены — активный мастер/data-шаблон выбирается
        /// в перечнях («Сделать основным»), тело правится только в окне «Код»; легаси-строки
        /// SCADA_MB_TEMPLATE один раз переносятся в именованные шаблоны; разобранное тело
        /// активного шаблона не «залипает» (кэш сбрасывается, генерация читает БД).</summary>
        private static void Test33_F134TemplateLibrary()
        {
            Log("=== Тест 33: F134 — выбор активных шаблонов в перечнях, легаси-миграция ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                string masterBody = MasterTemplateXml();

                // 1) легаси-строки SCADA_MB_TEMPLATE → именованные шаблоны
                app.ModbusBlocks.SaveInlineTemplate(masterBody);
                app.ModbusBlocks.SaveInlineTemplate(
                    ModbusBlockPlannerService.InlineDataOutTemplateName, SimpleLogicTemplateXml());
                var vm = new ScadaModbusBlocksViewModel(app);
                var migratedMaster = vm.MasterTemplates.FirstOrDefault(t =>
                    t.Name.StartsWith("Из_редактора_", StringComparison.Ordinal) && t.Protocol == "TCP");
                Check(migratedMaster != null && migratedMaster.Body.Contains("NAME_PACK_TCP_MAINE"),
                    $"F134: код редактора мастера перенесён в шаблон «{migratedMaster?.Name}» (TCP)");
                Check(string.Equals(vm.Settings.MasterTcpTemplateName, migratedMaster?.Name,
                          StringComparison.OrdinalIgnoreCase),
                    $"F134: перенесённый мастер-шаблон назначен основным TCP ({vm.Settings.MasterTcpTemplateName})");
                Check(string.IsNullOrWhiteSpace(app.ModbusBlocks.LoadInlineTemplate()),
                    "F134: легаси-строка SCADA_MB_TEMPLATE «current» очищена после переноса");
                var migratedData = vm.AlgoTemplates.FirstOrDefault(t =>
                    t.Name.StartsWith("Из_редактора_data_", StringComparison.Ordinal));
                Check(migratedData != null,
                    $"F134: логическое тело редактора перенесено в ALGO «{migratedData?.Name}»");
                Check(string.Equals(vm.Settings.DataOutTemplateName, migratedData?.Name,
                          StringComparison.OrdinalIgnoreCase),
                    $"F134: перенесённый data-шаблон назначен основным ({vm.Settings.DataOutTemplateName})");
                Check(string.IsNullOrWhiteSpace(app.ModbusBlocks.LoadInlineTemplate(
                          ModbusBlockPlannerService.InlineDataOutTemplateName)),
                    "F134: легаси-строка SCADA_MB_TEMPLATE «dataout» очищена после переноса");

                // 2) повторное открытие окна не создаёт дублей (миграция идемпотентна)
                int mastersBefore = app.ModbusBlocks.LoadMasterTemplates().Count;
                int algoBefore = app.AlgoTemplates.LoadTemplates().Count;
                _ = new ScadaModbusBlocksViewModel(app);
                Check(app.ModbusBlocks.LoadMasterTemplates().Count == mastersBefore &&
                      app.AlgoTemplates.LoadTemplates().Count == algoBefore,
                    $"F134: повторная миграция идемпотентна (мастеров {mastersBefore}, логики {algoBefore})");

                // 3) «Сделать основным» — мастер-шаблон по своему протоколу, настройка сразу в БД
                app.ModbusBlocks.SaveMasterTemplate("TPL_RTU_1", masterBody, "RTU", "");
                vm = new ScadaModbusBlocksViewModel(app);
                vm.SelectedMasterTemplate = vm.MasterTemplates.First(t => t.Name == "TPL_RTU_1");
                vm.MakePrimaryMasterCommand.Execute(null);
                Check(string.Equals(vm.Settings.MasterRtuTemplateName, "TPL_RTU_1", StringComparison.OrdinalIgnoreCase),
                    "F134: «Сделать основным» назначает RTU-шаблон для протокола RTU");
                Check(string.Equals(app.ModbusBlocks.LoadSettings().MasterRtuTemplateName, "TPL_RTU_1",
                          StringComparison.OrdinalIgnoreCase),
                    "F134: выбор основного шаблона сохранён в SCADA_MB_SETTINGS сразу");
                Check((vm.ActiveMasterTemplatesText ?? "").Contains("TPL_RTU_1"),
                    $"F134: подпись активных мастер-шаблонов показывает выбор ({vm.ActiveMasterTemplatesText})");

                // 4) шаблон записи не может стать основным data-шаблоном
                app.ModbusBlocks.SaveDataInTemplate("TPL_WRITE_1", BitWriteDataTemplateXml(), "");
                app.ModbusBlocks.SaveDataOutTemplate("TPL_READ_1", BitDataTemplateXml(), "");
                vm = new ScadaModbusBlocksViewModel(app);
                string beforeName = vm.Settings.DataOutTemplateName ?? "";
                var writeRow = vm.DataTemplates.First(r => r.IsWrite && r.Name == "TPL_WRITE_1");
                Check(!ScadaModbusBlocksViewModel.CanMakePrimaryData(writeRow),
                    "F134: у шаблона записи «Сделать основным» недоступно");
                vm.SelectedDataTemplate = writeRow;
                vm.MakePrimaryDataTemplateCommand.Execute(null);
                Check(string.Equals(vm.Settings.DataOutTemplateName, beforeName, StringComparison.Ordinal) &&
                      (vm.StatusText ?? "").Contains("записи"),
                    $"F134: попытка сделать шаблон записи основным отклонена ({vm.StatusText})");

                // 5) «Сделать основным» — data-шаблон чтения
                var readRow = vm.DataTemplates.First(r => !r.IsWrite && !r.IsLogic && r.Name == "TPL_READ_1");
                vm.SelectedDataTemplate = readRow;
                vm.MakePrimaryDataTemplateCommand.Execute(null);
                Check(string.Equals(vm.Settings.DataOutTemplateName, "TPL_READ_1", StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(app.ModbusBlocks.LoadSettings().DataOutTemplateName, "TPL_READ_1",
                          StringComparison.OrdinalIgnoreCase),
                    "F134: основной data-шаблон выбран в перечне и сохранён в настройках");
                Check((vm.ActiveDataTemplateText ?? "").Contains("TPL_READ_1"),
                    $"F134: подпись основного data-шаблона показывает выбор ({vm.ActiveDataTemplateText})");

                // 6) кэш разобранного тела сбрасывается: правка в окне «Код» сразу видна генерации
                app.ModbusBlocks.SaveMasterTemplate("TPL_CACHE", masterBody, "TCP", "");
                vm = new ScadaModbusBlocksViewModel(app);
                vm.SelectedMasterTemplate = vm.MasterTemplates.First(t => t.Name == "TPL_CACHE");
                vm.MakePrimaryMasterCommand.Execute(null);
                Check((vm.TemplateStatus ?? "").Contains("блоков: 6"),
                    $"F134: активный шаблон разобран ({vm.TemplateStatus})");
                string bodyPlusBlock = masterBody.Replace("</Blocks>",
                    "<Block T11ID='761007' GROBJTYPE='34' Info='MARKER_EXTRA'>" +
                    "<Graphics X='180' Y='420' WIDTH='190' HEIGHT='20'/>" +
                    "<Params T11Text='' CI='1' CO='1' IsaObjId='-13' cardId='761016'><IV>1</IV></Params></Block>" +
                    "</Blocks>");
                vm.SaveMasterTemplateCode(bodyPlusBlock, "TPL_CACHE");
                Check((vm.TemplateStatus ?? "").Contains("блоков: 7"),
                    $"F134: после правки кода тело активного шаблона перечитано ({vm.TemplateStatus})");
                vm.BuildCommand.Execute(null); // F134: генерация всегда читает тело из БД
                Check((vm.TemplateStatus ?? "").Contains("блоков: 7"),
                    $"F134: построение превью не использует устаревшее тело ({vm.TemplateStatus})");

                // 7) контекст генерации без основного шаблона — только логика/чтение
                var ctx = ScadaModbusBlocksViewModel.PickDataTemplateContext(
                    null, "", vm.AlgoTemplates, vm.DataOutTemplates);
                Check(ctx == null || ctx.Value.Source.Contains("логика") || ctx.Value.Source.Contains("чтение"),
                    $"F134: контекст генерации — только логика/чтение ({ctx?.Source})");

                // 8) F134: «Проверить» не подменяет статус активного шаблона (отдельная подпись)
                string statusBefore = vm.TemplateStatus ?? "";
                string dataStatusBefore = vm.DataOutTemplateStatus ?? "";
                vm.SelectedMasterTemplate = vm.MasterTemplates.First(t => t.Name == "TPL_CACHE");
                vm.CheckSelectedMasterTemplateCommand.Execute(null);
                Check((vm.MasterCheckText ?? "").Contains("Проверка «TPL_CACHE»") &&
                      string.Equals(vm.TemplateStatus, statusBefore, StringComparison.Ordinal),
                    $"F134: «Проверить» мастера — отдельная подпись, статус активного не подменён ({vm.MasterCheckText})");
                vm.SelectedDataTemplate = vm.DataTemplates.First(r => !r.IsWrite && r.Name == "TPL_READ_1");
                vm.CheckSelectedDataTemplateCommand.Execute(null);
                Check((vm.DataCheckText ?? "").Contains("Проверка «TPL_READ_1»") &&
                      string.Equals(vm.DataOutTemplateStatus, dataStatusBefore, StringComparison.Ordinal),
                    $"F134: «Проверить» data — отдельная подпись, статус основного не подменён ({vm.DataCheckText})");

                // 9) F134: перенос легаси НЕ переключает уже выбранный основной TCP-шаблон
                var s9 = app.ModbusBlocks.LoadSettings();
                app.ModbusBlocks.SaveMasterTemplate("TPL_TCP_MAIN", masterBody, "TCP", "");
                s9.MasterTcpTemplateName = "TPL_TCP_MAIN";
                app.ModbusBlocks.SaveSettings(s9);
                string legacyBody = masterBody.Replace("NAME_PACK_TCP_MAINE", "NAME_PACK_TCP_LEGACY");
                app.ModbusBlocks.SaveInlineTemplate(legacyBody);
                var vm9 = new ScadaModbusBlocksViewModel(app);
                Check(string.Equals(vm9.Settings.MasterTcpTemplateName, "TPL_TCP_MAIN",
                          StringComparison.OrdinalIgnoreCase),
                    $"F134: перенос легаси не переключает основной TCP-шаблон ({vm9.Settings.MasterTcpTemplateName})");
                Check(vm9.MasterTemplates.Any(t => t.Name.StartsWith("Из_редактора_", StringComparison.Ordinal) &&
                                                   t.Body.Contains("NAME_PACK_TCP_LEGACY")),
                    "F134: тело редактора всё равно сохранено отдельным мастер-шаблоном");
                Check(string.IsNullOrWhiteSpace(app.ModbusBlocks.LoadInlineTemplate()),
                    "F134: легаси-строка очищена и при наличии основного шаблона");
                Check((vm9.TemplateMigrationNote ?? "").Contains("не менялся"),
                    $"F134: перенос отражён в строке состояния окна ({vm9.TemplateMigrationNote})");

                // 10) F134: ручная правка имени в настройках сразу обновляет подпись основного
                vm9.Settings.DataOutTemplateName = "TPL_READ_1";
                Check((vm9.ActiveDataTemplateText ?? "").Contains("TPL_READ_1"),
                    $"F134: подпись основного data-шаблона реагирует на ручной ввод имени ({vm9.ActiveDataTemplateText})");
                vm9.Settings.MasterTcpTemplateName = "TPL_TCP_MAIN";
                Check((vm9.ActiveMasterTemplatesText ?? "").Contains("TPL_TCP_MAIN"),
                    $"F134: подпись активных мастер-шаблонов реагирует на ручной ввод имени ({vm9.ActiveMasterTemplatesText})");

                // 11) интерфейс: инлайн-редакторов XML нет, управление — в перечнях
                string xaml = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml");
                Check(xaml.Length > 0, "F134: XAML окна генерации блоков Modbus найден");
                Check(!xaml.Contains("InlineTemplateText") && !xaml.Contains("InlineDataOutText"),
                    "F134: инлайн-редакторы XML удалены из XAML");
                Check(!xaml.Contains("XML-шаблон (структура одного запроса)") &&
                      !xaml.Contains("XML-шаблон привязок (Data_Out"),
                    "F134: группы «XML-шаблон…» удалены из окна");
                Check(xaml.Contains("Command=\"{Binding MakePrimaryMasterCommand}\"") &&
                      xaml.Contains("Command=\"{Binding MakePrimaryDataTemplateCommand}\""),
                    "F134: в перечнях есть «Сделать основным» (мастер и data)");
                Check(xaml.Contains("Command=\"{Binding CheckSelectedMasterTemplateCommand}\"") &&
                      xaml.Contains("Command=\"{Binding CheckSelectedDataTemplateCommand}\""),
                    "F134: в перечнях есть «Проверить» для выбранной строки");
                Check(!xaml.Contains("LoadMasterTemplateCommand") && !xaml.Contains("LoadDataTemplateCommand") &&
                      !xaml.Contains("SaveMasterTemplateAsCommand") && !xaml.Contains("SaveDataOutTemplateAsCommand"),
                    "F134: кнопки «В редактор»/«Сохранить под именем…» убраны");
                Check(xaml.Contains("{Binding MasterCheckText}") && xaml.Contains("{Binding DataCheckText}"),
                    "F134: подписи результатов «Проверить» показаны отдельно от статуса активных шаблонов");
                Check(xaml.Contains("{Binding ActiveMasterTemplatesText}") &&
                      xaml.Contains("{Binding ActiveDataTemplateText}"),
                    "F134: подписи активных шаблонов показаны под перечнями");

                // 12) окно «Код» — единственное место правки: есть «Проверить» с валидатором
                string codeXaml = ReadRepoFile(@"IO_PJT\Views\TemplateCodeWindow.xaml");
                string codeCs = ReadRepoFile(@"IO_PJT\Views\TemplateCodeWindow.xaml.cs");
                Check(codeXaml.Contains("Check_Click") && codeCs.Contains("_validator"),
                    "F134: окно «Код» умеет проверять тело (валидатор вызывающего окна)");
                string windowCs = ReadRepoFile(@"IO_PJT\Views\ScadaModbusBlocksWindow.xaml.cs");
                Check(!windowCs.Contains("OpenMasterTemplateFromFile_Click"),
                    "F134: мёртвый обработчик «Из файла…» (окно кода) удалён");
                Check(windowCs.Contains("vm.ValidateMasterTemplateText") &&
                      windowCs.Contains("vm.ValidateDataTemplateText"),
                    "F134: окно «Код» получает валидаторы мастер/data-шаблонов");
            }
            finally { DeleteDb(db); }
        }
    }
}

