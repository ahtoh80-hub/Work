using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// F147: сопоставление переименованных тегов — сравнение удалённых сигналов (архив IO_LIST_DEL)
    /// с добавленными этим импортом по связанным (не ключевым) полям. Процент совпадения =
    /// «совпало / сравнено × 100», где сравнено — замаппленные поля, заполненные хотя бы с одной
    /// стороны. Логика чистая (без БД и UI) — проверяется смоук-тестом.
    /// </summary>
    public static class TagRenameMatcher
    {
        /// <summary>Поля, которые не участвуют в сравнении: ключ (Tag), производный код строки (Code),
        /// вычисляемые из Tag поля (PTag_*) и служебные метаданные документа/аудита (REV_*).</summary>
        private static readonly string[] ExcludedPrefixes = { "PTag_", "REV_" };

        private static readonly string[] ExcludedColumns = { "Tag", "Code" };

        /// <summary>Ограничение полного перебора (нет совпадений по «сильным» полям): пар old×new.</summary>
        private const long FallbackPairLimit = 40000;

        /// <summary>Максимум кандидатов на одну добавленную строку (защита от «блокировки в ноль»).</summary>
        private const int MaxCandidatesPerNew = 400;

        /// <summary>Участвует ли колонка в сравнении (F147): Tag/Code/PTag_*/REV_* — нет.</summary>
        public static bool IsComparableColumn(string? column)
        {
            if (string.IsNullOrWhiteSpace(column)) return false;
            string c = column.Trim();
            if (ExcludedColumns.Contains(c, StringComparer.OrdinalIgnoreCase)) return false;
            foreach (var p in ExcludedPrefixes)
                if (c.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>Сравниваемые колонки из набора замаппленных импортом (порядок сохраняется,
        /// дубликаты убираются). Пусто — сравнивать нечего (пары не строятся).</summary>
        public static List<string> ComparableColumns(IEnumerable<string>? mappedColumns)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in mappedColumns ?? Enumerable.Empty<string>())
                if (IsComparableColumn(c) && FieldRegistry.HasColumn(c.Trim()) && seen.Add(c.Trim()))
                    list.Add(c.Trim());
            return list;
        }

        /// <summary>Нормализация значения для сравнения: пробелы (включая NBSP) сжимаются в один,
        /// регистр не важен. null/пусто → null.</summary>
        public static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var sb = new StringBuilder(value.Length);
            bool pendingSpace = false;
            foreach (char ch in value.Trim())
            {
                if (char.IsWhiteSpace(ch)) { pendingSpace = true; continue; }
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                pendingSpace = false;
                sb.Append(char.ToUpperInvariant(ch));
            }
            return sb.ToString();
        }

        /// <summary>Похожесть тегов 0..100 (Левенштейн по нормализованным строкам): «2202-EZY-10002» →
        /// «2202-EZY-10003» = 92. Вспомогательная метрика окна анализа, на порог не влияет.</summary>
        public static int Similarity(string? a, string? b)
        {
            string? x = Normalize(a);
            string? y = Normalize(b);
            if (x == null && y == null) return 100;
            if (x == null || y == null) return 0;
            if (string.Equals(x, y, StringComparison.Ordinal)) return 100;
            int distance = Levenshtein(x, y);
            int length = Math.Max(x.Length, y.Length);
            if (length == 0) return 100;
            return (int)Math.Round(100.0 * (length - distance) / length);
        }

        /// <summary>Расстояние Левенштейна (по символам; строки короткие — теги).</summary>
        private static int Levenshtein(string a, string b)
        {
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }

        /// <summary>«Скелет» тега для блокировки: площадка + класс прибора + номер петли (PTag_* —
        /// при переименовании меняется номер прибора/суффикс, скелет обычно остаётся).</summary>
        public static string Skeleton(IoPoint p)
        {
            string area = Str(p, "PTag_TagArea") ?? "";
            string device = Str(p, "PTag_DeviceClass") ?? "";
            string loop = Str(p, "PTag_LoopNumber") ?? "";
            string key = (area + "|" + device + "|" + loop).Trim('|');
            if (key.Replace("|", "").Length == 0)
            {
                // PTag_* не заполнены — грубый скелет из самого тега (первые два сегмента)
                string? tag = Normalize(p.Tag);
                if (tag == null) return "";
                var parts = tag.Split(new[] { '-', '/', '_' }, StringSplitOptions.RemoveEmptyEntries);
                key = string.Join("|", parts.Take(2));
            }
            return key;
        }

        private static string? Str(IoPoint p, string column) =>
            Normalize(FieldRegistry.GetValue(p, column)?.ToString());

        /// <summary>Сравнение одной пары «удалённый ↔ добавленный» по набору колонок (F147).
        /// null — сравнивать нечего (меньше MinFields заполненных полей или те же теги).
        /// Поля с пустыми значениями с обеих сторон не участвуют; заполненное с одной стороны —
        /// считается отличием (данные потеряны/добавлены при переименовании).</summary>
        public static TagRenameCandidate? Compare(IoPoint oldPoint, IoPoint newPoint,
            IReadOnlyList<string> columns, int minFields = 1)
        {
            if (oldPoint == null || newPoint == null) return null;
            string oldTag = (oldPoint.Tag ?? "").Trim();
            string newTag = (newPoint.Tag ?? "").Trim();
            if (oldTag.Length == 0 || newTag.Length == 0) return null;
            if (string.Equals(oldTag, newTag, StringComparison.OrdinalIgnoreCase)) return null;

            var diffs = new List<TagRenameFieldDiff>();
            int matched = 0, compared = 0;
            foreach (var column in columns)
            {
                string? o = Str(oldPoint, column);
                string? n = Str(newPoint, column);
                if (o == null && n == null) continue;
                compared++;
                bool same = string.Equals(o, n, StringComparison.Ordinal);
                if (same) matched++;
                diffs.Add(new TagRenameFieldDiff
                {
                    Column = column,
                    OldValue = FieldRegistry.GetValue(oldPoint, column)?.ToString(),
                    NewValue = FieldRegistry.GetValue(newPoint, column)?.ToString(),
                    Matched = same
                });
            }
            if (compared < Math.Max(1, minFields)) return null;

            return new TagRenameCandidate
            {
                OldTag = oldTag,
                NewTag = newTag,
                DeletedRowId = oldPoint.Id,
                OldId = oldPoint.Id,
                NewId = newPoint.Id,
                Percent = (int)Math.Round(100.0 * matched / compared),
                MatchedFields = matched,
                ComparedFields = compared,
                TagSimilarity = Similarity(oldTag, newTag),
                System = newPoint.Identification?.System ?? oldPoint.Identification?.System,
                NewFileName = newPoint.Revision?.FileName,
                NewSheet = newPoint.Revision?.Sheet,
                OldFileName = oldPoint.Revision?.FileName,
                Diffs = diffs,
                OldPoint = oldPoint,
                NewPoint = newPoint
            };
        }


        /// <summary>
        /// Построение пар «удалённый → добавленный» (F147): блокировка кандидатов по «сильным» полям
        /// (Title, Service, скелет тега), точный процент по связанным полям, затем ЖАДНОЕ назначение
        /// один-к-одному по убыванию процента. Пары с отрывом меньше Margin помечаются спорными
        /// (авторежим их не применяет — решение в окне анализа). Системы (System) разных значений
        /// не сопоставляются. Список отсортирован по убыванию процента.
        /// </summary>
        public static List<TagRenameCandidate> Build(IReadOnlyList<IoPoint> deleted,
            IReadOnlyList<IoPoint> added, IReadOnlyList<string> columns, TagRenameSettings? settings = null)
        {
            settings ??= new TagRenameSettings();
            var accepted = new List<TagRenameCandidate>();
            if (deleted == null || added == null || deleted.Count == 0 || added.Count == 0) return accepted;
            if (columns == null || columns.Count == 0) return accepted;

            var byTitle = new Dictionary<string, List<IoPoint>>(StringComparer.Ordinal);
            var byService = new Dictionary<string, List<IoPoint>>(StringComparer.Ordinal);
            var bySkeleton = new Dictionary<string, List<IoPoint>>(StringComparer.Ordinal);
            foreach (var d in deleted)
            {
                AddKey(byTitle, Str(d, "Title"), d);
                AddKey(byService, Str(d, "Service"), d);
                string sk = Skeleton(d);
                if (sk.Length > 0) AddKey(bySkeleton, sk, d);
            }

            var scored = new List<TagRenameCandidate>();
            long pairs = (long)deleted.Count * added.Count;
            foreach (var n in added)
            {
                var pool = new List<IoPoint>();
                var seen = new HashSet<IoPoint>(); // ссылки: ID тестовых строк могут совпадать
                void Take(Dictionary<string, List<IoPoint>> index, string? key)
                {
                    if (key == null || !index.TryGetValue(key, out var list)) return;
                    foreach (var d in list)
                    {
                        if (pool.Count >= MaxCandidatesPerNew) return;
                        if (seen.Add(d)) pool.Add(d);
                    }
                }
                Take(byTitle, Str(n, "Title"));
                Take(byService, Str(n, "Service"));
                string sk = Skeleton(n);
                if (sk.Length > 0) Take(bySkeleton, sk);

                // «Сильные» поля не дали блокировки (разреженный файл): допускаем полный перебор,
                // только если объём пар умеренный — иначе O(n²) на 1700×1700 недопустим.
                if (pool.Count == 0 && pairs <= FallbackPairLimit) pool.AddRange(deleted);

                foreach (var d in pool)
                {
                    if (!SameSystem(d, n)) continue;
                    var c = Compare(d, n, columns, settings.MinFields);
                    if (c != null) scored.Add(c);
                }
            }
            if (scored.Count == 0) return accepted;

            var ordered = scored
                .OrderByDescending(c => c.Percent)
                .ThenByDescending(c => c.TagSimilarity)
                .ThenBy(c => c.OldId)
                .ThenBy(c => c.NewId)
                .ToList();

            // Один удалённый — один добавленный (и наоборот): жадно с лучших пар
            var usedOld = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedNew = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in ordered)
            {
                if (usedOld.Contains(c.OldTag) || usedNew.Contains(c.NewTag)) continue;
                usedOld.Add(c.OldTag);
                usedNew.Add(c.NewTag);
                accepted.Add(c);
            }

            // Неоднозначность: у того же старого (или нового) тега есть почти такой же вариант
            var secondByOld = SecondPercent(ordered, c => c.OldTag);
            var secondByNew = SecondPercent(ordered, c => c.NewTag);
            int margin = Math.Max(0, settings.Margin);
            foreach (var c in accepted)
            {
                int altOld = secondByOld.TryGetValue(c.OldTag, out int a) ? a : -1;
                int altNew = secondByNew.TryGetValue(c.NewTag, out int b) ? b : -1;
                int bestAlt = Math.Max(altOld, altNew);
                if (bestAlt >= 0 && c.Percent - bestAlt < margin) c.IsAmbiguous = true;
            }
            return accepted;
        }


        /// <summary>Процент ближайшей альтернативы для каждой группы (ключ — тег). Кандидаты уже
        /// отсортированы по убыванию процента: первый в группе — лучшая пара, второй — альтернатива.
        /// Нет альтернативы — ключа в словаре нет.</summary>
        private static Dictionary<string, int> SecondPercent(List<TagRenameCandidate> ordered,
            Func<TagRenameCandidate, string> key)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in ordered)
            {
                string k = key(c);
                if (groups.TryGetValue(k, out int seen))
                {
                    if (seen == 1) result[k] = c.Percent; // первая альтернатива после лучшей
                    groups[k] = seen + 1;
                }
                else
                {
                    groups[k] = 1;
                }
            }
            return result;
        }

        /// <summary>Индекс «ключ → строки» (пустой ключ не индексируется).</summary>
        private static void AddKey(Dictionary<string, List<IoPoint>> index, string? key, IoPoint point)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (!index.TryGetValue(key, out var list))
            {
                list = new List<IoPoint>();
                index[key] = list;
            }
            list.Add(point);
        }

        /// <summary>Обе системы заданы и различаются — пару не рассматриваем (разные системы не
        /// переименовываются друг в друга). Незаполненная система ограничение не накладывает.</summary>
        private static bool SameSystem(IoPoint oldPoint, IoPoint newPoint)
        {
            string? a = Normalize(oldPoint.Identification?.System);
            string? b = Normalize(newPoint.Identification?.System);
            if (a == null || b == null) return true;
            return string.Equals(a, b, StringComparison.Ordinal);
        }
    }
}

