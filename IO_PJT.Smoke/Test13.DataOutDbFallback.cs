using System;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 13. F108: шаблоны только из БД/редактора (внешних путей нет) ============

        /// <summary>F108/F134: генерация шаблонов работает только от данных БД: тело активного
        /// шаблона = именованный шаблон из SCADA_MASTER_TEMPLATES / SCADA_ALGO_+DATAOUT_TEMPLATES
        /// по имени в настройках; внешние файлы и пути (TemplateFilePath/DataOutTemplateFilePath)
        /// не читаются и не сохраняются, инлайн-редактора кода в окне больше нет.</summary>
        private static void Test13_TemplatesFromDb()
        {
            Log("=== Тест 13: F108/F134 — шаблоны только из БД (без инлайн-редактора) ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);

                // 1) шаблоны в БД: dataout + мастер + запись (тела — встроенные тестовые)
                string body = BitDataTemplateXml();
                string writeBody = BitWriteDataTemplateXml();
                app.ModbusBlocks.SaveDataOutTemplate("TPL_FB_TEST", body, "");
                app.ModbusBlocks.SaveDataInTemplate("TPL_FB_WRITE", writeBody, "");
                app.ModbusBlocks.SaveMasterTemplate("TPL_MST", MasterTemplateXml(), "TCP", "");
                Check(app.ModbusBlocks.LoadDataOutTemplates().Count > 0,
                    "F108: dataout-шаблон сохранён в SCADA_DATAOUT_TEMPLATES");
                Check(app.ModbusBlocks.LoadMasterTemplates().Count > 0,
                    "F108: мастер-шаблон сохранён в SCADA_MASTER_TEMPLATES");

                // 2) VM от этой БД (инлайн-редактора нет — тела берутся только из перечней)
                var vm = new ScadaModbusBlocksViewModel(app);
                Check(vm.DataOutTemplates.Count > 0 && vm.MasterTemplates.Count > 0,
                    "F108: перечни dataout/мастер-шаблонов подгружены из БД");

                // 3) dataout: активный шаблон — по имени в настройках
                vm.Settings.DataOutTemplateName = "TPL_FB_TEST";
                vm.CheckDataTemplateCommand.Execute(null);
                string st = vm.DataOutTemplateStatus ?? "";
                Log($"dataout (по имени): {st}");
                Check(st.Contains("БД «TPL_FB_TEST»"),
                    "F108: шаблон привязок взят из БД по имени активного шаблона");
                Check(!st.Contains("ОШИБКА"),
                    "F108: шаблон из БД провалидировался (эталоны разобраны)");

                // 4) F134: шаблон ЗАПИСИ не может быть основным для генерации чтения
                vm.Settings.DataOutTemplateName = "TPL_FB_WRITE";
                vm.CheckDataTemplateCommand.Execute(null);
                string stWrite = vm.DataOutTemplateStatus ?? "";
                Log($"dataout (запись как основной): {stWrite}");
                Check(stWrite.Contains("ЗАПИСИ") && !stWrite.Contains("TPL_FB_WRITE»: "),
                    $"F134: шаблон записи не подставляется как основной ({stWrite})");
                var writeRow = vm.DataTemplates.FirstOrDefault(r => r.IsWrite && r.Name == "TPL_FB_WRITE");
                Check(writeRow != null && !ScadaModbusBlocksViewModel.CanMakePrimaryData(writeRow),
                    "F134: «Сделать основным» недоступно для шаблона записи");

                // 5) регресс: ни имени, ни шаблона → понятное сообщение (внешние пути не читаются)
                vm.Settings.DataOutTemplateName = "";
                vm.CheckDataTemplateCommand.Execute(null);
                string st3 = vm.DataOutTemplateStatus ?? "";
                Check(st3.Contains("не выбран"),
                    "F108: без шаблона — понятное сообщение вместо чтения внешних файлов");

                // 6) мастер: имя в настройках → тело из SCADA_MASTER_TEMPLATES
                vm.Settings.MasterTcpTemplateName = "TPL_MST";
                vm.CheckMasterTemplateCommand.Execute(null);
                string stM = vm.TemplateStatus ?? "";
                Log($"мастер (по имени): {stM}");
                Check(stM.Contains("БД «TPL_MST»") && !stM.Contains("ОШИБКА"),
                    "F108: мастер-шаблон взят из БД по имени (внешние пути не используются)");

                // 6.1) F134: удалённое имя — понятная подсказка действия
                vm.Settings.MasterTcpTemplateName = "TPL_GONE";
                vm.CheckMasterTemplateCommand.Execute(null);
                Check((vm.TemplateStatus ?? "").Contains("не найден") &&
                      (vm.TemplateStatus ?? "").Contains("Сделать основным"),
                    $"F134: удалённое имя шаблона — подсказка «Сделать основным» ({vm.TemplateStatus})");
                vm.Settings.MasterTcpTemplateName = "TPL_MST";

                // 7) ключи путей убраны из настроек (в ObsoleteSettingKeys → удалятся из БД)
                Check(Array.IndexOf(ModbusBlockPlannerService.SettingKeys, "TemplateFilePath") < 0 &&
                      Array.IndexOf(ModbusBlockPlannerService.SettingKeys, "DataOutTemplateFilePath") < 0 &&
                      Array.IndexOf(ModbusBlockPlannerService.SettingKeys, "TemplateMode") < 0 &&
                      Array.IndexOf(ModbusBlockPlannerService.SettingKeys, "DataOutTemplateMode") < 0,
                    "F108: ключи путей/режимов исключены из SettingKeys");
                Check(Array.IndexOf(ModbusBlockPlannerService.ObsoleteSettingKeys, "TemplateFilePath") >= 0 &&
                      Array.IndexOf(ModbusBlockPlannerService.ObsoleteSettingKeys, "DataOutTemplateFilePath") >= 0,
                    "F108: ключи путей в ObsoleteSettingKeys (вычищаются при сохранении настроек)");
            }
            finally { DeleteDb(db); }
        }
    }
}
