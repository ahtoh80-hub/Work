using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Text;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: хранение скалярных настроек окна «Обновление шкал и уставок» в
    /// SCADA_TEHOBJ_SETTINGS. Одна строка на профиль (Name = «ObjParam.Settings»,
    /// Value = MEMO «Ключ=Значение» построчно): состав настроек расширяется без миграций,
    /// профили — общие с окном F12 (F57).</summary>
    public sealed partial class ScadaTechObjectParamService
    {
        /// <summary>Имя строки настроек в SCADA_TEHOBJ_SETTINGS.</summary>
        public const string SettingsRowName = "ObjParam.Settings";

        /// <summary>Гарантия таблиц (идемпотентно).</summary>
        public void EnsureTables()
        {
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return;
            new TableCreator(_dbPath).EnsureServiceTables();
        }

        private static string EffectiveProfile(string? profile) =>
            string.IsNullOrWhiteSpace(profile) ? ScadaTechObjectService.DefaultProfile : profile.Trim();

        private static bool ProfileMatches(string? rowProfile, string effective) =>
            string.Equals((rowProfile ?? "").Trim(), effective, StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(effective, ScadaTechObjectService.DefaultProfile, StringComparison.OrdinalIgnoreCase) &&
             string.IsNullOrWhiteSpace(rowProfile));

        /// <summary>Прочитать настройки профиля (нет строки/ошибка — значения по умолчанию).</summary>
        public ScadaObjParamSettings LoadSettings(string? profile = null)
        {
            var s = new ScadaObjParamSettings();
            string effective = EffectiveProfile(profile);
            try
            {
                EnsureTables();
                using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
                cn.Open();
                using var cmd = new OleDbCommand(
                    $"SELECT [Profile], [Name], [Value] FROM [{Schema.ScadaSettingsTable}] " +
                    $"WHERE [Name] = '{SettingsRowName}'", cn);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    if (!ProfileMatches(rd.IsDBNull(0) ? "" : rd.GetString(0), effective)) continue;
                    string body = rd.IsDBNull(2) ? "" : rd.GetString(2);
                    foreach (string line in body.Split('\n'))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        ApplySetting(s, line[..eq].Trim(), line[(eq + 1)..].TrimEnd('\r'));
                    }
                }
            }
            catch
            {
                // чтение настроек не должно ломать открытие окна
            }
            return s;
        }

        private static void ApplySetting(ScadaObjParamSettings s, string key, string value)
        {
            switch (key)
            {
                case "MarkaField": s.MarkaField = value; break;
                case "MatchMode": s.MatchMode = value; break;
                case "MarkaMask": s.MarkaMask = value; break;
                case "TypeCatalogPath": s.TypeCatalogPath = value; break;
                case "OnlyChanged": s.OnlyChanged = IsTrue(value, true); break;
                case "OverwriteOutput": s.OverwriteOutput = IsTrue(value, false); break;
                case "OutputSuffix": s.OutputSuffix = value; break;
                case "DefaultScaleMin": s.DefaultScaleMin = value; break;
                case "DefaultScaleMax": s.DefaultScaleMax = value; break;
                case "DefaultAlarms": s.DefaultAlarms = value; break;
                case "GisPercent": s.GisPercent = value; break;
                case "WsigMask": s.WsigMask = value; break;
                case "WsigAuto": s.WsigAuto = IsTrue(value, true); break;
                case "WsigRateControl": s.WsigRateControl = IsTrue(value, false); break;
                case "MarkaFilter": s.MarkaFilter = value; break;
                case "TemplateFilter": s.TemplateFilter = value; break;
            }
        }

        private static bool IsTrue(string value, bool fallback)
        {
            string v = (value ?? "").Trim();
            if (v.Length == 0) return fallback;
            return v is "1" or "-1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   v.Equals("да", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Сериализация настроек в MEMO (Ключ=Значение построчно).</summary>
        public static string SerializeSettings(ScadaObjParamSettings s)
        {
            var sb = new StringBuilder();
            void Add(string key, string? value) => sb.Append(key).Append('=').Append(value ?? "").Append('\n');
            Add("MarkaField", s.MarkaField);
            Add("MatchMode", s.MatchMode);
            Add("MarkaMask", s.MarkaMask);
            Add("TypeCatalogPath", s.TypeCatalogPath);
            Add("OnlyChanged", s.OnlyChanged ? "1" : "0");
            Add("OverwriteOutput", s.OverwriteOutput ? "1" : "0");
            Add("OutputSuffix", s.OutputSuffix);
            Add("DefaultScaleMin", s.DefaultScaleMin);
            Add("DefaultScaleMax", s.DefaultScaleMax);
            Add("DefaultAlarms", s.DefaultAlarms);
            Add("GisPercent", s.GisPercent);
            Add("WsigMask", s.WsigMask);
            Add("WsigAuto", s.WsigAuto ? "1" : "0");
            Add("WsigRateControl", s.WsigRateControl ? "1" : "0");
            Add("MarkaFilter", s.MarkaFilter);
            Add("TemplateFilter", s.TemplateFilter);
            return sb.ToString();
        }

        /// <summary>Удалить данные профиля F164 (строка «ObjParam.Settings» и правила).</summary>
        public void DeleteProfileData(string? profile)
        {
            if (string.IsNullOrEmpty(_dbPath)) return;
            EnsureTables();
            string effective = EffectiveProfile(profile);
            using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
            cn.Open();
            using (var delSettings = new OleDbCommand(
                $"DELETE FROM [{Schema.ScadaSettingsTable}] WHERE [Name] = ? AND [Profile] = ?", cn))
            {
                delSettings.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(delSettings, SettingsRowName);
                OleDbArgs.Add(delSettings, effective);
                delSettings.ExecuteNonQuery();
            }
            using var delRules = new OleDbCommand(
                $"DELETE FROM [{Schema.ScadaObjParamRulesTable}] WHERE [Profile] = ?", cn);
            delRules.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(delRules, effective);
            delRules.ExecuteNonQuery();
        }

        /// <summary>Сохранить настройки в профиль (строка «ObjParam.Settings» — заменяется).</summary>
        public void SaveSettings(ScadaObjParamSettings settings, string? profile = null)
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
                    $"DELETE FROM [{Schema.ScadaSettingsTable}] WHERE [Name] = '{SettingsRowName}' AND " +
                    $"[Profile] = ?{(isDefault ? " OR [Profile] IS NULL OR [Profile] = ''" : "")}", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, effective);
                    del.ExecuteNonQuery();
                }
                using var ins = new OleDbCommand(
                    $"INSERT INTO [{Schema.ScadaSettingsTable}] ([Profile], [Name], [Value]) VALUES (?, ?, ?)",
                    cn, tr);
                ins.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(ins, effective);
                OleDbArgs.Add(ins, SettingsRowName);
                OleDbArgs.Add(ins, SerializeSettings(settings));
                ins.ExecuteNonQuery();
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* откат мог не понадобиться */ }
                throw;
            }
        }
    }
}
