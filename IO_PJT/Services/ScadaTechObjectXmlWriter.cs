using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: результат записи XML (сколько объектов/значений изменено, предупреждения).</summary>
    public sealed class ScadaObjParamWriteResult
    {
        public int ObjectsTouched { get; set; }
        public int ValuesChanged { get; set; }
        public string OutputPath { get; set; } = "";
        public List<string> Warnings { get; } = new();
    }

    /// <summary>F164: запись изменённых значений в XML тех. объектов. Структура файла НЕ меняется:
    /// правится только текст значения атрибута (<c>IsaCard/@INITIALVALUE</c> и, при включённых
    /// правилах PARAM:, атрибуты <c>PARAM</c>); остальные байты, отступы и порядок узлов — как
    /// в исходном файле (текстовая правка найденных тегов, кодировка UTF-8 и BOM сохраняются).</summary>
    public static class ScadaTechObjectXmlWriter
    {
        private static readonly Regex ObjectRx = new(@"<TEHOBJ\s", RegexOptions.Compiled);
        private static readonly Regex IsaCardRx = new(@"<IsaCard\b[^>]*/>", RegexOptions.Compiled);
        private static readonly Regex ParamRx = new(@"<PARAM\b[^>]*/>", RegexOptions.Compiled);

        public static ScadaObjParamWriteResult Write(string sourcePath, string targetPath,
            IReadOnlyList<ScadaObjParamObjectPlan> plans)
        {
            var result = new ScadaObjParamWriteResult { OutputPath = targetPath };
            if (!File.Exists(sourcePath))
            {
                result.Warnings.Add($"файл не найден: {sourcePath}");
                return result;
            }
            byte[] bytes = File.ReadAllBytes(sourcePath);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var enc = new UTF8Encoding(bom);
            string text = bom
                ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
                : Encoding.UTF8.GetString(bytes);

            // правки по индексу объекта: индекс — позиция TEHOBJ в файле (порядок не меняется,
            // смещения пересчитываются после каждой замены, т.к. длина значения может измениться)
            for (int i = 0; ; i++)
            {
                var starts = ObjectRx.Matches(text).Select(m => m.Index).ToList();
                if (i >= starts.Count) break;
                var plan = plans.FirstOrDefault(p => p.Index == i && p.Changed);
                if (plan == null) continue;
                int start = starts[i];
                int end = i + 1 < starts.Count ? starts[i + 1] : text.Length;
                string segment = text[start..end];
                string updated = ApplyPlan(segment, plan, result);
                if (updated == segment) continue;
                text = text[..start] + updated + text[end..];
                result.ObjectsTouched++;
            }

            File.WriteAllText(targetPath, text, enc);
            return result;
        }

        private static string ApplyPlan(string segment, ScadaObjParamObjectPlan plan,
            ScadaObjParamWriteResult result)
        {
            foreach (var card in plan.Cards)
            {
                if (!card.Changed) continue;
                var m = IsaCardRx.Matches(segment).Cast<Match>().FirstOrDefault(x =>
                    string.Equals(AttrValue(x.Value, "TYPENAME"), card.TypeName,
                        StringComparison.OrdinalIgnoreCase));
                if (m == null)
                {
                    result.Warnings.Add($"{plan.Marka}: не найдена IsaCard типа {card.TypeName}");
                    continue;
                }
                if (TryReplaceAttr(m.Value, "INITIALVALUE", card.OldValue, card.NewValue, out string updated))
                {
                    segment = segment[..m.Index] + updated + segment[(m.Index + m.Length)..];
                    result.ValuesChanged++;
                }
                else
                {
                    result.Warnings.Add($"{plan.Marka}/{card.TypeName}: значение INITIALVALUE не совпало " +
                                        "с прочитанным — правка пропущена (файл менялся?)");
                }
            }

            foreach (var edit in plan.AttrEdits)
            {
                var m = ParamRx.Matches(segment).Cast<Match>().FirstOrDefault(x =>
                    string.Equals(AttrValue(x.Value, "PARAMNAME"), edit.Param,
                        StringComparison.OrdinalIgnoreCase));
                if (m == null)
                {
                    result.Warnings.Add($"{plan.Marka}: не найден параметр {edit.Param}");
                    continue;
                }
                if (TryReplaceAttr(m.Value, edit.Attribute, edit.OldValue, edit.NewValue, out string updated))
                {
                    segment = segment[..m.Index] + updated + segment[(m.Index + m.Length)..];
                    result.ValuesChanged++;
                }
                else
                {
                    result.Warnings.Add(
                        $"{plan.Marka}/{edit.Param}.{edit.Attribute}: значение не совпало — правка пропущена");
                }
            }
            return segment;
        }

        /// <summary>Значение атрибута в тексте тега (null — атрибута нет).</summary>
        public static string? AttrValue(string tag, string attribute)
        {
            string token = attribute + "=\"";
            int i = tag.IndexOf(token, StringComparison.Ordinal);
            if (i < 0) return null;
            int vs = i + token.Length;
            int ve = tag.IndexOf('"', vs);
            return ve < 0 ? null : tag[vs..ve];
        }

        /// <summary>Заменить значение атрибута, если оно совпадает с ожидаемым (защита от
        /// рассинхронизации «прочитали ↔ пишем»).</summary>
        public static bool TryReplaceAttr(string tag, string attribute, string expectedOld,
            string newValue, out string updated)
        {
            updated = tag;
            string token = attribute + "=\"";
            int i = tag.IndexOf(token, StringComparison.Ordinal);
            if (i < 0) return false;
            int vs = i + token.Length;
            int ve = tag.IndexOf('"', vs);
            if (ve < 0) return false;
            string current = tag[vs..ve];
            if (!string.Equals(current, expectedOld, StringComparison.Ordinal)) return false;
            updated = tag[..vs] + EscapeAttr(newValue) + tag[ve..];
            return true;
        }

        /// <summary>Экранирование значения атрибута XML.</summary>
        public static string EscapeAttr(string? value) => (value ?? "")
            .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }
}
