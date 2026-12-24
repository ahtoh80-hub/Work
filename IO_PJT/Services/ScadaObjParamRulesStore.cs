using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using ClosedXML.Excel;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: правила правки параметров (SCADA_TEHOBJ_PARAM_RULES), сид правил по
    /// шаблону AD3, запись XML и отчёт Excel.</summary>
    public sealed partial class ScadaTechObjectParamService
    {
        /// <summary>Прочитать правила профиля (нет таблицы/ошибка — пустой список).</summary>
        public List<ScadaObjParamRule> LoadRules(string? profile = null)
        {
            var list = new List<ScadaObjParamRule>();
            string effective = EffectiveProfile(profile);
            try
            {
                EnsureTables();
                using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
                cn.Open();
                using var cmd = new OleDbCommand(
                    $"SELECT [Profile], [Template], [Param], [Target], [Source], [Field], [Literal], " +
                    $"[DefaultValue], [Enabled], [Priority], [Note] FROM [{Schema.ScadaObjParamRulesTable}] " +
                    "ORDER BY [Priority], [ID]", cn);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    if (!ProfileMatches(rd.IsDBNull(0) ? "" : rd.GetString(0), effective)) continue;
                    list.Add(new ScadaObjParamRule
                    {
                        Profile = effective,
                        Template = rd.IsDBNull(1) ? "" : rd.GetString(1),
                        Param = rd.IsDBNull(2) ? "" : rd.GetString(2),
                        Target = rd.IsDBNull(3) ? "" : rd.GetString(3),
                        Source = rd.IsDBNull(4) ? ScadaObjParamSources.IoList : rd.GetString(4),
                        Field = rd.IsDBNull(5) ? "" : rd.GetString(5),
                        Literal = rd.IsDBNull(6) ? "" : rd.GetString(6),
                        DefaultValue = rd.IsDBNull(7) ? "" : rd.GetString(7),
                        Enabled = rd.IsDBNull(8) || Convert.ToBoolean(rd.GetValue(8)),
                        Priority = rd.IsDBNull(9) ? 100 : Convert.ToInt32(rd.GetValue(9)),
                        Note = rd.IsDBNull(10) ? "" : rd.GetString(10)
                    });
                }
            }
            catch
            {
                // правила не критичны для открытия окна
            }
            return list;
        }

        /// <summary>Сохранить правила профиля (полная замена строк профиля).</summary>
        public void SaveRules(IEnumerable<ScadaObjParamRule> rules, string? profile = null)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            EnsureTables();
            string effective = EffectiveProfile(profile);
            bool isDefault = string.Equals(effective, ScadaTechObjectService.DefaultProfile,
                StringComparison.OrdinalIgnoreCase);
            using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaObjParamRulesTable}] WHERE [Profile] = ?" +
                    (isDefault ? " OR [Profile] IS NULL OR [Profile] = ''" : ""), cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, effective);
                    del.ExecuteNonQuery();
                }
                int priority = 10;
                foreach (var rule in rules)
                {
                    using var ins = new OleDbCommand(
                        $"INSERT INTO [{Schema.ScadaObjParamRulesTable}] ([Profile], [Template], [Param], " +
                        "[Target], [Source], [Field], [Literal], [DefaultValue], [Enabled], [Priority], [Note]) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)", cn, tr);
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, effective);
                    OleDbArgs.Add(ins, (rule.Template ?? "").Trim());
                    OleDbArgs.Add(ins, (rule.Param ?? "").Trim());
                    OleDbArgs.Add(ins, (rule.Target ?? "").Trim());
                    OleDbArgs.Add(ins, (rule.Source ?? "").Trim());
                    OleDbArgs.Add(ins, (rule.Field ?? "").Trim());
                    OleDbArgs.Add(ins, rule.Literal ?? "");
                    OleDbArgs.Add(ins, (rule.DefaultValue ?? "").Trim());
                    ins.Parameters.AddWithValue("?", rule.Enabled);
                    ins.Parameters.AddWithValue("?", rule.Priority > 0 ? rule.Priority : priority);
                    OleDbArgs.Add(ins, (rule.Note ?? "").Trim());
                    ins.ExecuteNonQuery();
                    priority += 10;
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* откат мог не понадобиться */ }
                throw;
            }
        }

        /// <summary>Сид правил по образцу AD3 (шкала + предупредительные/аварийные уставки).
        /// Gis/Wsig и паспорт канала (PARAM:S0/S100) — выключены: правило расчёта задаётся позже.</summary>
        public static List<ScadaObjParamRule> SeedRules(string template)
        {
            string t = string.IsNullOrWhiteSpace(template) ? "*" : template.Trim();
            var list = new List<ScadaObjParamRule>();
            void Add(string param, string target, string field, bool enabled, string note, string source = ScadaObjParamSources.IoList)
                => list.Add(new ScadaObjParamRule
                {
                    Template = t,
                    Param = param,
                    Target = target,
                    Source = source,
                    Field = field,
                    Enabled = enabled,
                    Priority = 10 * (list.Count + 1),
                    Note = note
                });

            Add("[]AD_ШкН", ScadaObjParamTargets.Isa("IN0"), "Range_MIN", true, "низ шкалы блока");
            Add("[]AD_ШкВ", ScadaObjParamTargets.Isa("IN100"), "Range_MAX", true, "верх шкалы блока");
            Add("[]AD_АН", ScadaObjParamTargets.Isa("An"), "LL", true, "аварийная нижняя (LL)");
            Add("[]AD_ПАН", ScadaObjParamTargets.Isa("PAn"), "L", true, "предупредительная нижняя (L)");
            Add("[]AD_ПАВ", ScadaObjParamTargets.Isa("PAv"), "H", true, "предупредительная верхняя (H)");
            Add("[]AD_АВ", ScadaObjParamTargets.Isa("Av"), "HH", true, "аварийная верхняя (HH)");
            Add("[]AD_Нниж", ScadaObjParamTargets.Isa("Valid_down"), "Range_MIN", false, "граница недостоверности (низ)");
            Add("[]AD_Нврх", ScadaObjParamTargets.Isa("Valid_up"), "Range_MAX", false, "граница недостоверности (верх)");
            Add("[]AD_Гис", ScadaObjParamTargets.Calc("Gis"), "", false, "гистерезис (формула — позже)",
                ScadaObjParamSources.Calc);
            Add("[]AD_Wсиг", ScadaObjParamTargets.Calc("Wsig"), "", false, "маска включения уставок (формула — позже)",
                ScadaObjParamSources.Calc);
            Add("[]AD_ШкН", ScadaObjParamTargets.Param("S0"), "Range_MIN", false, "низ шкалы канала (паспорт)");
            Add("[]AD_ШкВ", ScadaObjParamTargets.Param("S100"), "Range_MAX", false, "верх шкалы канала (паспорт)");
            return list;
        }

        /// <summary>Имена профилей настроек (общие с окном F12, F57).</summary>
        public List<string> LoadProfiles() => new ScadaTechObjectService(_dbPath).LoadProfiles();

        /// <summary>Каталог типов → кэш SCADA_ISA_TYPES (после импорта файла TACSfbl).</summary>
        public void SaveCatalog(ScadaIsaTypeCatalog catalog) => catalog.SaveToDb(_dbPath);

        /// <summary>Записать план в XML (структура не меняется; исходник по умолчанию не трогаем).</summary>
        public ScadaObjParamWriteResult WriteXml(string sourcePath, string targetPath,
            ScadaObjParamResult result) =>
            ScadaTechObjectXmlWriter.Write(sourcePath, targetPath, result.Plans);

        /// <summary>Отчёт проверки в Excel: марка, шаблон, тип, параметр, куда, было/стало, состояние.</summary>
        public void ExportReport(ScadaObjParamResult result, string path)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Изменения");
            var headers = new[]
            {
                "Марка", "Шаблон", "Тип ISA", "Параметр", "Куда", "Поле / значение",
                "Было", "Стало", "Состояние"
            };
            for (int c = 0; c < headers.Length; c++)
                ws.Cell(1, c + 1).Value = headers[c];
            int r = 2;
            foreach (var row in result.Rows)
            {
                ws.Cell(r, 1).Value = row.Marka;
                ws.Cell(r, 2).Value = row.Template;
                ws.Cell(r, 3).Value = row.TypeName;
                ws.Cell(r, 4).Value = row.Param;
                ws.Cell(r, 5).Value = row.Target;
                ws.Cell(r, 6).Value = string.IsNullOrEmpty(row.Field) ? row.NewValue : row.Field;
                ws.Cell(r, 7).Value = row.OldValue;
                ws.Cell(r, 8).Value = row.NewValue;
                ws.Cell(r, 9).Value = row.State;
                r++;
            }
            var used = ws.Range(1, 1, Math.Max(1, r - 1), headers.Length);
            ws.Range(1, 1, 1, headers.Length).Style.Font.Bold = true;
            ws.SheetView.FreezeRows(1);
            if (used.RowCount() > 1) used.SetAutoFilter();
            ws.Columns().AdjustToContents();
            wb.SaveAs(path);
        }
    }
}
