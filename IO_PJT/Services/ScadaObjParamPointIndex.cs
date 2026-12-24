using System;
using System.Collections.Generic;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: индекс «Марка → точка IO_LIST» для сопоставления объектов SCADA.
    /// Ключи: Tag (через MakeMarka F12/F106), выбранное поле настроек (M_Marka — как есть),
    /// M_Marka и KKS. Режимы: «Точно» (без регистра), «Без «_»» (ведущие подчёркивания
    /// игнорируются), «Маска» (MaskPattern по маске с {Marka}).</summary>
    public sealed class ScadaObjParamPointIndex
    {
        private readonly Dictionary<string, IoPoint> _byKey = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IoPoint> _byTrimmed = new(StringComparer.OrdinalIgnoreCase);

        public int Count => _byKey.Count;

        public ScadaObjParamPointIndex(IEnumerable<IoPoint> points, ScadaObjParamSettings settings)
        {
            foreach (var p in points)
            {
                foreach (string key in Keys(p, settings))
                {
                    if (key.Length == 0) continue;
                    _byKey.TryAdd(key, p);
                    string trimmed = key.TrimStart('_');
                    if (trimmed.Length > 0) _byTrimmed.TryAdd(trimmed, p);
                }
            }
        }

        /// <summary>Ключи точки: Tag, поле настроек, M_Marka, KKS (в порядке приоритета).</summary>
        public static IEnumerable<string> Keys(IoPoint p, ScadaObjParamSettings settings)
        {
            string tag = ScadaTechObjectService.ResolveSource(p, "Tag");
            if (tag.Length > 0) yield return ScadaTechObjectService.MakeMarka(tag);

            string markaField = (settings.MarkaField ?? "").Trim();
            if (markaField.Length > 0)
            {
                string v = ScadaTechObjectService.ResolveSource(p, markaField).Trim();
                if (v.Length > 0)
                {
                    if (markaField.Equals("M_Marka", StringComparison.OrdinalIgnoreCase)) yield return v;
                    else
                    {
                        yield return ScadaTechObjectService.MakeMarka(v);
                        yield return v;
                    }
                }
            }

            string mMarka = ScadaTechObjectService.ResolveSource(p, "M_Marka").Trim();
            if (mMarka.Length > 0) yield return mMarka;

            string kks = ScadaTechObjectService.ResolveSource(p, "KKS").Trim();
            if (kks.Length > 0)
            {
                yield return ScadaTechObjectService.MakeMarka(kks);
                yield return kks;
            }
        }

        /// <summary>Найти точку по Марке объекта (режим сравнения — из настроек).</summary>
        public IoPoint? Find(string marka, ScadaObjParamSettings settings)
        {
            string key = (marka ?? "").Trim();
            if (key.Length == 0) return null;
            string mode = (settings.MatchMode ?? "").Trim();

            if (mode.StartsWith("Без", StringComparison.OrdinalIgnoreCase))
                return _byTrimmed.TryGetValue(key.TrimStart('_'), out var trimmed) ? trimmed : null;

            if (mode.StartsWith("Маска", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = MaskPatternFor(key, settings.MarkaMask);
                if (candidate == null) return _byKey.TryGetValue(key, out var exact) ? exact : null;
                IoPoint? best = null;
                int bestScore = int.MaxValue;
                foreach (var kv in _byKey)
                {
                    int? score = MaskPattern.Score(candidate, kv.Key);
                    if (score is int sc && sc < bestScore) { bestScore = sc; best = kv.Value; }
                }
                return best;
            }

            return _byKey.TryGetValue(key, out var point) ? point : null;
        }

        private static string? MaskPatternFor(string marka, string? mask)
        {
            string m = (mask ?? "").Trim();
            if (m.Length == 0) return null;
            try
            {
                var pattern = MaskPattern.Parse(m);
                if (pattern == null) return null;
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Marka"] = marka
                };
                string evaluated = pattern.Evaluate(row);
                return evaluated.Length > 0 ? evaluated : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
