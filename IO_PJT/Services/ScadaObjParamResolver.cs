using System;
using System.Collections.Generic;
using System.Globalization;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: значения правил — источник (IO LIST / литерал / умолчание / вычисление),
    /// подстановки {Колонка} и {Marka}, приведение к типу поля ISA. Формат числа сохраняется
    /// как в IO LIST (0.00/0.000): запятая → точка, число знаков не теряется; REAL без дробной
    /// части получает «.0» (как пишет SCADA).</summary>
    public static class ScadaObjParamResolver
    {
        /// <summary>Получить значение правила. false — значение не получено (state: почему).
        /// <paramref name="calcValue"/> — вычисленное значение для цели Calc: (Wsig — маска
        /// использования пределов, собирается по включённым уставкам).</summary>
        public static bool TryResolve(ScadaObjParamRule rule, IoPoint? point, string marka,
            ScadaObjParamSettings settings, out string value, out string state, out string? error,
            string? calcValue = null)
        {
            value = "";
            state = "";
            error = null;

            if (rule.Source == ScadaObjParamSources.Keep)
            {
                state = ScadaObjParamStates.NoField;
                return false;
            }

            if (rule.Source == ScadaObjParamSources.Default)
            {
                string def = rule.DefaultValue.Length > 0 ? rule.DefaultValue : GlobalDefault(rule, settings);
                value = Expand(def, point, marka, out error);
                state = ScadaObjParamStates.DefaultUsed;
                if (value.Length == 0)
                {
                    state = ScadaObjParamStates.NoField;
                    error ??= "не задано значение по умолчанию";
                    return false;
                }
                return true;
            }

            if (rule.Source == ScadaObjParamSources.Calc)
            {
                string calc = ScadaObjParamTargets.CalcName(rule.Target);
                string formula = calc.Equals("Gis", StringComparison.OrdinalIgnoreCase)
                    ? settings.GisPercent
                    : calc.Equals("Wsig", StringComparison.OrdinalIgnoreCase) ? settings.WsigMask : "";
                if (calc.Equals("Wsig", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(calcValue))
                    formula = calcValue;
                if (string.IsNullOrWhiteSpace(formula))
                {
                    state = ScadaObjParamStates.CalcPending;
                    error = $"формула {calc} не задана (настройки «Gis»/«Wsig»)";
                    return false;
                }
                value = Expand(formula.Trim(), point, marka, out error);
                if (value.Length == 0) { state = ScadaObjParamStates.NoField; return false; }
                return true;
            }

            if (rule.Source == ScadaObjParamSources.Literal)
            {
                if (string.IsNullOrWhiteSpace(rule.Literal))
                {
                    state = ScadaObjParamStates.NoField;
                    error = "литерал не задан";
                    return false;
                }
                value = Expand(rule.Literal, point, marka, out error);
                if (value.Length == 0) { state = ScadaObjParamStates.NoField; return false; }
                return true;
            }

            // IO_LIST
            string field = (rule.Field ?? "").Trim();
            if (point != null && field.Length > 0 && FieldRegistry.HasColumn(field))
            {
                string v = ScadaTechObjectService.ResolveSource(point, field).Trim();
                if (v.Length > 0)
                {
                    value = v;
                    return true;
                }
            }
            string fallback = rule.DefaultValue.Length > 0 ? rule.DefaultValue : GlobalDefault(rule, settings);
            if (fallback.Length > 0)
            {
                value = Expand(fallback, point, marka, out error);
                if (value.Length > 0)
                {
                    state = ScadaObjParamStates.DefaultUsed;
                    return true;
                }
            }
            state = point == null ? ScadaObjParamStates.NoPoint : ScadaObjParamStates.NoField;
            error = field.Length == 0 ? "поле IO LIST не задано" : $"поле {field} пусто";
            return false;
        }

        /// <summary>Подстановки {ИмяКолонки} и {Marka} (как структуры F12).</summary>
        public static string Expand(string? template, IoPoint? point, string marka, out string? error)
        {
            error = null;
            string t = (template ?? "").Trim();
            if (t.Length == 0) return "";
            t = t.Replace("{Marka}", marka ?? "", StringComparison.OrdinalIgnoreCase);
            if (t.IndexOf('{') < 0) return t;
            if (point == null)
            {
                error = "нет точки IO_LIST для подстановок";
                return "";
            }
            return ScadaTechObjectService.RenderValue(point, t, null, "параметр").Trim();
        }

        /// <summary>Умолчание по цели правила: шкала низ/верх → DefaultScaleMin/Max, уставки → DefaultAlarms.</summary>
        public static string GlobalDefault(ScadaObjParamRule rule, ScadaObjParamSettings settings)
        {
            string field = ScadaObjParamTargets.IsaField(rule.Target);
            string attr = ScadaObjParamTargets.ParamAttribute(rule.Target);
            bool isMin = field.Equals("IN0", StringComparison.OrdinalIgnoreCase) ||
                         field.Equals("Valid_down", StringComparison.OrdinalIgnoreCase) ||
                         attr.Equals("S0", StringComparison.OrdinalIgnoreCase);
            bool isMax = field.Equals("IN100", StringComparison.OrdinalIgnoreCase) ||
                         field.Equals("Valid_up", StringComparison.OrdinalIgnoreCase) ||
                         attr.Equals("S100", StringComparison.OrdinalIgnoreCase);
            if (isMin) return (settings.DefaultScaleMin ?? "").Trim();
            if (isMax) return (settings.DefaultScaleMax ?? "").Trim();
            return (settings.DefaultAlarms ?? "").Trim();
        }

        /// <summary>Привести значение к типу поля ISA/PARAM. Формат чисел — как в источнике.</summary>
        public static bool TryNormalizeValue(string? raw, string? type, out string value, out string? error)
        {
            value = (raw ?? "").Trim();
            error = null;
            if (value.Length == 0)
            {
                error = "пустое значение";
                return false;
            }
            string t = (type ?? "").Trim().ToUpperInvariant();
            string num = value.Replace(" ", "").Replace("\u00A0", "").Replace(',', '.');
            switch (t)
            {
                case "REAL":
                case "LREAL":
                    if (!decimal.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    {
                        error = $"не число: «{value}»";
                        return false;
                    }
                    value = num.Contains('.') ? num : num + ".0";
                    return true;
                case "DINT":
                case "INT":
                case "SINT":
                case "USINT":
                case "UINT":
                case "UDINT":
                case "WORD":
                case "DWORD":
                case "BYTE":
                case "M":
                    if (long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    {
                        value = num;
                        return true;
                    }
                    if (decimal.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec))
                    {
                        value = ((long)decimal.Round(dec, 0, MidpointRounding.AwayFromZero))
                            .ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                    error = $"не целое число: «{value}»";
                    return false;
                case "BOOL":
                    string u = value.ToUpperInvariant();
                    if (u == "TRUE" || u == "1" || u == "ДА") { value = "TRUE"; return true; }
                    if (u == "FALSE" || u == "0" || u == "НЕТ") { value = "FALSE"; return true; }
                    error = $"не BOOL: «{value}»";
                    return false;
                case "TIME":
                    if (value.StartsWith("T#", StringComparison.OrdinalIgnoreCase)) return true;
                    if (decimal.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    {
                        value = "T#" + num + "ms";
                        return true;
                    }
                    error = $"не TIME: «{value}»";
                    return false;
                case "DATE":
                    if (value.StartsWith("D#", StringComparison.OrdinalIgnoreCase)) return true;
                    if (DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date) ||
                        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    {
                        value = "D#" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        return true;
                    }
                    error = $"не DATE: «{value}»";
                    return false;
                default:
                    return true; // ED_IZM/текстовые атрибуты PARAM
            }
        }
    }
}
