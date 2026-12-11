using System;
using System.Collections.Generic;
using System.Linq;

namespace IO_PJT.Models
{
    /// <summary>
    /// F141: набор полей, участвующих в аудите импорта («Импорт с аудитом» → «Поля аудита…»).
    /// Данные в таблицу пишутся всегда и полностью (фильтр не влияет на upsert) — набор
    /// ограничивает только записи истории IO_LIST_Audit: изменения полей без галочки в историю
    /// не попадают. Служебные события аудита (CriticalError, MarkedDelete, Restore, Duplicate,
    /// TagCleaned, «(все записи)», «Строка карты» и т.п.) не являются колонками профиля
    /// (Known) и записываются всегда — иначе история теряла бы критичные записи.
    /// F147.1: генерируемые программой колонки (PTag_*, REV_FileName/Sheet/RowNumber/Author/
    /// DateEntered/DateModified — Schema.AutoColumns) в набор не входят (их нет в профиле) и в
    /// историю изменений не пишутся никогда: аудируется Tag и поля данных.
    /// </summary>
    public sealed class AuditFieldSet
    {
        /// <summary>Префикс формата хранения в APP_SETTINGS: позволяет отличить «не настроено» (нет
        /// строки) от «сняты все галочки» (строка с пустым хвостом) и менять формат в будущем.</summary>
        public const string SerializationPrefix = "v1:";

        private readonly List<string> _known;
        private readonly HashSet<string> _knownSet;
        private readonly HashSet<string> _selected;

        /// <summary>Набор полей: known — все колонки профиля (порядок сохраняется для UI),
        /// selected — включённые в аудит (неизвестные имена отбрасываются).</summary>
        public AuditFieldSet(IEnumerable<string> known, IEnumerable<string> selected)
        {
            _known = new List<string>();
            _knownSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in known ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(k) && _knownSet.Add(k.Trim()))
                    _known.Add(k.Trim());

            _selected = new HashSet<string>(selected ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            _selected.IntersectWith(_knownSet); // миграция: колонки, исчезнувшие из профиля, не хранятся
        }

        /// <summary>Все колонки профиля (порядок — как в списке колонок таблицы).</summary>
        public IReadOnlyList<string> Known => _known;

        /// <summary>Включённые в аудит колонки.</summary>
        public IReadOnlyCollection<string> Selected => _selected;

        /// <summary>Количество колонок профиля.</summary>
        public int KnownCount => _known.Count;

        /// <summary>Количество колонок в аудите.</summary>
        public int SelectedCount => _selected.Count;

        /// <summary>Количество исключённых колонок.</summary>
        public int ExcludedCount => _known.Count - _selected.Count;

        /// <summary>Включены все колонки профиля (эквивалентно «фильтр не нужен»).</summary>
        public bool IsAllSelected => _known.Count > 0 && _selected.Count == _known.Count;

        /// <summary>Ни одна колонка не аудируется (история только по служебным событиям).</summary>
        public bool IsNoneSelected => _selected.Count == 0;

        /// <summary>
        /// Участвует ли поле в аудите. Поле, которого нет в колонках профиля, — служебное
        /// событие (Blocked/DEleted/«Строка карты»/REV_FileName и т.п.): пишется всегда.
        /// </summary>
        public bool IsAudited(string? field)
        {
            if (string.IsNullOrWhiteSpace(field)) return true;
            string f = field.Trim();
            if (!_knownSet.Contains(f))
                return true; // не колонка профиля — служебная запись, фильтром не отключается
            return _selected.Contains(f);
        }

        /// <summary>«в аудите 40 из 120, исключено 80» — для подписи в окне импорта и журнала.</summary>
        public string Summary => _known.Count == 0
            ? "поля не заданы"
            : ExcludedCount == 0
                ? $"в аудите все {_known.Count} полей"
                : $"в аудите {_selected.Count} из {_known.Count} полей (исключено {ExcludedCount})";

        /// <summary>Перечень исключённых полей (для журнала/отчёта; max — ограничение длины).</summary>
        public string ExcludedList(int max = 12)
        {
            var excluded = _known.Where(k => !_selected.Contains(k)).ToList();
            if (excluded.Count == 0) return "";
            return excluded.Count <= max
                ? string.Join(", ", excluded)
                : string.Join(", ", excluded.Take(max)) + $", … (+{excluded.Count - max})";
        }

        /// <summary>Набор со всеми колонками профиля (поведение по умолчанию, обратная совместимость).</summary>
        public static AuditFieldSet All(IEnumerable<string> known)
        {
            var list = (known ?? Enumerable.Empty<string>()).ToList();
            return new AuditFieldSet(list, list);
        }

        /// <summary>Набор без колонок (аудит только служебных событий).</summary>
        public static AuditFieldSet None(IEnumerable<string> known) => new(known, Array.Empty<string>());

        /// <summary>Сериализация для APP_SETTINGS: «v1:Tag;Title;…» (порядок — как в профиле).</summary>
        public string Serialize() =>
            SerializationPrefix + string.Join(";", _known.Where(k => _selected.Contains(k)));

        /// <summary>Разбор значения APP_SETTINGS. null/пусто/чужой формат → null («не настроено» —
        /// аудит по всем полям). Префикс без значений → пустой набор (сняты все галочки).</summary>
        public static AuditFieldSet? Parse(string? raw, IEnumerable<string> known)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string text = raw.Trim();
            if (!text.StartsWith(SerializationPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            string tail = text.Substring(SerializationPrefix.Length);
            var selected = tail.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0);
            return new AuditFieldSet(known, selected);
        }
    }
}
