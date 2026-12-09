using System;
using System.Collections.Generic;
using IO_PJT.Models;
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

                // 3) F135: «основного» data-шаблона больше нет — шаблон привязок задаётся
                // правилом «Typno → шаблон привязок»; настройка удалена из SCADA_MB_SETTINGS
                Check(vm.DataOutTemplateNames.Any(n =>
                        string.Equals(n, "TPL_FB_TEST", StringComparison.OrdinalIgnoreCase)),
                    "F135: data-шаблон из БД доступен правилу Typno (список имён)");
                Check(!vm.DataTemplates.Any(r => r.Name == "TPL_FB_WRITE" && !r.IsWrite),
                    "F135: шаблон записи остаётся записью (в правилах Typno он применяется как DataIn)");

                // 4) «Проверить» выбранной строки — разбор тела тем же парсером, без «основного»
                vm.SelectedDataTemplate = vm.DataTemplates.First(r =>
                    !r.IsWrite && string.Equals(r.Name, "TPL_FB_TEST", StringComparison.OrdinalIgnoreCase));
                vm.CheckSelectedDataTemplateCommand.Execute(null);
                string stCheck = vm.DataCheckText ?? "";
                Log($"data-шаблон (Проверить): {stCheck}");
                Check(stCheck.Contains("Проверка «TPL_FB_TEST»") && !stCheck.Contains("ОШИБКА"),
                    $"F135: «Проверить» разбирает выбранный data-шаблон ({stCheck})");

                // 5) генерация: шаблон берётся ТОЛЬКО из правила Typno — правило без шаблона
                // цепочек не строит: привязка остаётся простой (предупреждение F135)
                var svcGen = new ScadaDataOutXmlService();
                var warnNoTpl = new List<string>();
                var rulesNoTpl = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
                {
                    ["ANY_T"] = new List<(string, string, string)> { ("", "", "") }
                };
                svcGen.WriteMulti(SimpleLogicPackets(), body,
                    new Dictionary<string, (int CardId, string Iv)>(), new ScadaMbGenSettings(),
                    warnNoTpl, typnoMap: rulesNoTpl, dataVarsTemplateKey: "",
                    allowDefaultTemplate: false);
                Log($"без шаблона в правиле: {string.Join("; ", warnNoTpl)}");
                Check(warnNoTpl.Any(w => w.StartsWith("F135:", StringComparison.Ordinal)),
                    "F135: правило Typno без шаблона — привязка без шаблона (предупреждение в журнал)");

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
