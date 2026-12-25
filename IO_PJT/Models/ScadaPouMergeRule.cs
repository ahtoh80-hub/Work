using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace IO_PJT.Models
{
    /// <summary>F165: признак объединения строк тех.объектов в один POU (общий атрибут строк
    /// классификатора). Значения — коды, по которым правило хранится в настройке; в интерфейсе
    /// показывается русское название (<see cref="ScadaPouMergeKeyFields.TitleOf"/>).</summary>
    public static class ScadaPouMergeKeyField
    {
        /// <summary>Описание строки (DISC, колонка G TEHOBJ) — режим по умолчанию.</summary>
        public const string Disc = "DISC";

        /// <summary>Наименование (NAME, колонка F).</summary>
        public const string Name = "NAME";

        /// <summary>Марка (MARKA, колонка D).</summary>
        public const string Marka = "MARKA";

        /// <summary>ККС (KKS, колонка M).</summary>
        public const string Kks = "KKS";

        /// <summary>Доп. параметр (OBJDPARAM, колонка N).</summary>
        public const string ObjDParam = "OBJDPARAM";

        /// <summary>Все признаки в порядке выпадающего списка.</summary>
        public static readonly string[] All = { Disc, Name, Marka, Kks, ObjDParam };

        /// <summary>Канонический код признака (пустое/неизвестное — «Описание», DISC).</summary>
        public static string Normalize(string? code)
        {
            string v = (code ?? "").Trim();
            return All.FirstOrDefault(a => string.Equals(a, v, StringComparison.OrdinalIgnoreCase)) ?? Disc;
        }
    }

    /// <summary>F165: пункт выпадающего списка «Признак объединения» — код + русское название.</summary>
    public sealed class ScadaPouMergeKeyFieldOption
    {
        public ScadaPouMergeKeyFieldOption(string code, string title)
        {
            Code = code;
            Title = title;
        }

        /// <summary>Код признака (<see cref="ScadaPouMergeKeyField"/>).</summary>
        public string Code { get; }

        /// <summary>Название для интерфейса: «Описание (DISC)».</summary>
        public string Title { get; }

        public override string ToString() => Title;
    }

    /// <summary>F165: список признаков объединения для выпадающего списка окна.</summary>
    public static class ScadaPouMergeKeyFields
    {
        /// <summary>Признаки с названиями (порядок — как в таблице TEHOBJ).</summary>
        public static readonly IReadOnlyList<ScadaPouMergeKeyFieldOption> Options = new[]
        {
            new ScadaPouMergeKeyFieldOption(ScadaPouMergeKeyField.Disc, "Описание (DISC)"),
            new ScadaPouMergeKeyFieldOption(ScadaPouMergeKeyField.Name, "Наименование (NAME)"),
            new ScadaPouMergeKeyFieldOption(ScadaPouMergeKeyField.Marka, "Марка (MARKA)"),
            new ScadaPouMergeKeyFieldOption(ScadaPouMergeKeyField.Kks, "ККС (KKS)"),
            new ScadaPouMergeKeyFieldOption(ScadaPouMergeKeyField.ObjDParam, "Доп. параметр (OBJDPARAM)")
        };

        /// <summary>Название признака по коду (неизвестный — код как есть).</summary>
        public static string TitleOf(string? code)
        {
            string v = (code ?? "").Trim();
            var found = Options.FirstOrDefault(o =>
                string.Equals(o.Code, v, StringComparison.OrdinalIgnoreCase));
            return found?.Title ?? v;
        }
    }

    /// <summary>F165: правило объединения строк тех.объектов ОДНОГО классификатора (например
    /// <c>SAI1000-01R</c>) в один POU, даже если строки ссылаются на РАЗНЫЕ шаблоны библиотеки
    /// (<c>1120-PZIA-22104</c> = ADR + AD3 + HLB + …_main + …_reserve).
    /// Хранится строкой в настройке <c>Pou.MergeRules</c> (SCADA_TEHOBJ_SETTINGS, MEMO):
    /// <c>Классификатор|1|Горизонтально|DISC|main;reserve|0</c> — одна строка на правило.
    /// Классификатор сравнивается с сегментами USERGROUP (последний сегмент — имя классификатора),
    /// допускаются маски <c>*</c>/<c>?</c> и подстрока.</summary>
    public sealed class ScadaPouMergeRule : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool SetText(ref string field, string? value, [CallerMemberName] string? name = null)
        {
            string text = (value ?? "").Trim();
            if (string.Equals(field, text, StringComparison.Ordinal)) return false;
            field = text;
            OnChanged(name);
            OnChanged(nameof(IsActive));
            OnChanged(nameof(Display));
            OnChanged(nameof(KeyFieldTitle));
            OnChanged(nameof(LayoutText));
            OnChanged(nameof(OrderHint));
            OnChanged(nameof(PreviewText));
            return true;
        }

        // ================== поля правила ==================

        private string _classifier = "";

        /// <summary>Классификатор (последний сегмент USERGROUP, допускаются маска/подстрока).</summary>
        public string Classifier
        {
            get => _classifier;
            set => SetText(ref _classifier, value, nameof(Classifier));
        }

        private bool _enabled;

        /// <summary>«Объединять на одном POU» — главный выключатель правила.</summary>
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                OnChanged(nameof(Enabled));
                OnChanged(nameof(IsActive));
                OnChanged(nameof(Display));
            }
        }

        private string _layout = ScadaInstanceLayout.Horizontal;

        /// <summary>Раскладка объектов в объединённом POU: «Горизонтально» (в ряд) или
        /// «Вертикально» (друг под другом); «Сетка» использует общее «Столбцов».</summary>
        public string Layout
        {
            get => _layout;
            set
            {
                string v = ScadaInstanceLayout.Normalize(value);
                if (string.Equals(_layout, v, StringComparison.Ordinal)) return;
                _layout = v;
                OnChanged(nameof(Layout));
                OnChanged(nameof(LayoutText));
                OnChanged(nameof(Display));
            }
        }

        /// <summary>Раскладка в терминах модели (для списка окна).</summary>
        public string LayoutText => _layout;

        /// <summary>Раскладка для сборки POU (каноническое значение).</summary>
        public string EffectiveLayout => ScadaInstanceLayout.Normalize(_layout);


        private string _keyField = ScadaPouMergeKeyField.Disc;

        /// <summary>Признак объединения (код <see cref="ScadaPouMergeKeyField"/>, по умолчанию DISC).</summary>
        public string KeyField
        {
            get => _keyField;
            set
            {
                string v = ScadaPouMergeKeyField.Normalize(value);
                if (string.Equals(_keyField, v, StringComparison.Ordinal)) return;
                _keyField = v;
                OnChanged(nameof(KeyField));
                OnChanged(nameof(KeyFieldTitle));
                OnChanged(nameof(Display));
            }
        }

        /// <summary>Название признака для грида/подсказки.</summary>
        public string KeyFieldTitle => ScadaPouMergeKeyFields.TitleOf(_keyField);

        private string _order = "";

        /// <summary>Порядок объектов в POU: подстроки марок через «;» (<c>main;reserve</c>) —
        /// первое совпадение задаёт позицию, остальные строки идут в порядке таблицы. Пусто —
        /// порядок строк перечня.</summary>
        public string Order
        {
            get => _order;
            set => SetText(ref _order, value, nameof(Order));
        }

        /// <summary>Подсказка по порядку (видно, что будет при пустом значении).</summary>
        public string OrderHint => Order.Length == 0
            ? "порядок строк перечня"
            : "порядок: " + Order;

        private string _capPerPouText = "0";

        /// <summary>Объектов в одном POU (0 — все строки одного признака в один POU).</summary>
        public string CapPerPouText
        {
            get => _capPerPouText;
            set
            {
                if (!SetText(ref _capPerPouText, value, nameof(CapPerPouText))) return;
                OnChanged(nameof(CapPerPou));
            }
        }

        /// <summary>Ограничение объектов на POU (0 — без ограничения).</summary>
        public int CapPerPou
        {
            get
            {
                long v = ParseLong(_capPerPouText, 0);
                return v <= 0 ? 0 : (int)Math.Min(64, v);
            }
        }

        // ================== счётчики (заполняет ViewModel по открытому перечню) ==================

        private int _rowCount;

        /// <summary>Сколько строк перечня подходит под классификатор правила.</summary>
        public int RowCount
        {
            get => _rowCount;
            set
            {
                if (_rowCount == value) return;
                _rowCount = value;
                OnChanged(nameof(RowCount));
                OnChanged(nameof(PreviewText));
            }
        }

        private int _keyCount;

        /// <summary>Сколько разных значений признака (сколько POU будет при включении).</summary>
        public int KeyCount
        {
            get => _keyCount;
            set
            {
                if (_keyCount == value) return;
                _keyCount = value;
                OnChanged(nameof(KeyCount));
                OnChanged(nameof(PreviewText));
            }
        }

        /// <summary>Прогноз правила: «строк 6 → POU 2 (было 6)» или «строк нет».</summary>
        public string PreviewText => _rowCount <= 0
            ? "строк нет"
            : _keyCount <= 0
                ? $"строк {_rowCount}: пустой признак — объединять нечего"
                : $"строк {_rowCount} → POU {_keyCount}" +
                  (_keyCount != _rowCount ? $" (было {_rowCount})" : "");

        /// <summary>Правило включено и классификатор задан — участвует в плане.</summary>
        public bool IsActive => Enabled && Classifier.Length > 0;

        /// <summary>Строка грида: «SAI1000-01R · Описание (DISC) · выкл».</summary>
        public string Display => (Classifier.Length > 0 ? Classifier : "(классификатор не задан)") +
                                 (IsActive ? "" : " — выкл") +
                                 " · " + KeyFieldTitle +
                                 (Layout.Length > 0 ? " · " + Layout : "");

        // ================== сопоставление и ключи ==================

        /// <summary>Последний сегмент классификатора: «[ВСЕ]\ПАЗ\EBSM\SAI1000-01R» → «SAI1000-01R».
        /// Именно этот сегмент считают классификатором в перечне тех.объектов.</summary>
        public static string ClassifierOf(string? userGroup)
        {
            var parts = SplitUserGroup(userGroup);
            return parts.Count > 0 ? parts[parts.Count - 1] : "";
        }

        /// <summary>Полный путь классификатора без корня «[ВСЕ]» (для маски по всему пути).</summary>
        public static string ClassifierPathOf(string? userGroup)
        {
            var parts = SplitUserGroup(userGroup);
            if (parts.Count > 1 && IsAllRoot(parts[0])) parts.RemoveAt(0);
            return string.Join("\\", parts);
        }

        /// <summary>Подходит ли строка перечня под правило: сравнение с последним сегментом,
        /// полным путём и любым сегментом USERGROUP; маски <c>*</c>/<c>?</c> и подстрока.</summary>
        public bool Matches(string? userGroup)
        {
            string pattern = Classifier.Trim();
            if (pattern.Length == 0) return false;
            var parts = SplitUserGroup(userGroup);
            if (parts.Count == 0) return false;
            var candidates = new List<string> { parts[parts.Count - 1], string.Join("\\", parts) };
            candidates.AddRange(parts);
            foreach (string candidate in candidates)
                if (MaskMatch(pattern, candidate)) return true;
            return false;
        }

        /// <summary>Значение признака объединения у строки (пустое — строку не объединяем:
        /// иначе в один POU попали бы все строки с пустым полем).</summary>
        public string KeyOf(ScadaTechObjectRow? row)
        {
            if (row == null) return "";
            string value = _keyField switch
            {
                ScadaPouMergeKeyField.Name => row.Name,
                ScadaPouMergeKeyField.Marka => row.Marka,
                ScadaPouMergeKeyField.Kks => row.Kks,
                ScadaPouMergeKeyField.ObjDParam => row.ObjDParam,
                _ => row.Disc
            };
            return (value ?? "").Trim();
        }

        /// <summary>Строки без совпадения в «Порядок» идут после настроенных, в порядке таблицы.</summary>
        public const int NoOrder = 1000;

        /// <summary>Позиция строки в настроенном порядке: индекс первой подстроки из «Порядок»,
        /// которая входит в марку (без учёта регистра); нет совпадения — <see cref="NoOrder"/>.</summary>
        public int OrderIndexOf(ScadaTechObjectRow? row)
        {
            string marka = (row?.Marka ?? "").Trim();
            if (marka.Length == 0 || Order.Length == 0) return NoOrder;
            var parts = Order.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();
            for (int i = 0; i < parts.Count; i++)
                if (marka.IndexOf(parts[i], StringComparison.OrdinalIgnoreCase) >= 0) return i;
            return NoOrder;
        }

        // ================== проверка и текст настройки ==================

        /// <summary>Проверка значений правила (для статуса вкладки и предупреждений генерации).</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            string who = "правило объединения «" + (Classifier.Length > 0 ? Classifier : "(без классификатора)") + "»";
            if (Classifier.Length == 0) problems.Add(who + ": не задан классификатор");
            if (Classifier.IndexOf('|') >= 0)
                problems.Add(who + ": символ «|» в классификаторе недопустим (разделитель полей настройки)");
            if (CapPerPouText.Length > 0)
            {
                if (!long.TryParse(CapPerPouText, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out long cap))
                    problems.Add(who + ": объектов в POU = «" + CapPerPouText + "» — не число");
                else if (cap < 0 || cap > 64)
                    problems.Add(who + ": объектов в POU = " + cap + " — допустимо 0…64 (0 — все)");
            }
            if (ScadaInstanceLayout.All.All(l =>
                    !string.Equals(l, Layout, StringComparison.OrdinalIgnoreCase)))
                problems.Add(who + ": раскладка «" + Layout + "» неизвестна — будет «Вертикально»");
            return problems;
        }

        /// <summary>Строка настройки: «Классификатор|1|Горизонтально|DISC|main;reserve|0».</summary>
        public string ToSettingText() =>
            Classifier + "|" + (Enabled ? "1" : "0") + "|" + Layout + "|" +
            ScadaPouMergeKeyField.Normalize(KeyField) + "|" + Order + "|" + CapPerPouText;

        /// <summary>Разобрать строку настройки (неизвестные поля — по умолчанию).</summary>
        public static bool TryParse(string? text, out ScadaPouMergeRule rule, out string error)
        {
            rule = new ScadaPouMergeRule();
            error = "";
            string src = (text ?? "").Trim();
            if (src.Length == 0)
            {
                error = "пустая строка";
                return false;
            }
            var parts = src.Split('|');
            rule.Classifier = parts.Length > 0 ? parts[0] : "";
            if (rule.Classifier.Length == 0)
            {
                error = "не задан классификатор";
                return false;
            }
            rule.Enabled = parts.Length > 1 && ParseBool(parts[1]);
            rule.Layout = parts.Length > 2 ? ScadaInstanceLayout.Normalize(parts[2]) : ScadaInstanceLayout.Horizontal;
            rule.KeyField = parts.Length > 3 ? ScadaPouMergeKeyField.Normalize(parts[3]) : ScadaPouMergeKeyField.Disc;
            rule.Order = parts.Length > 4 ? (parts[4] ?? "").Trim() : "";
            rule.CapPerPouText = parts.Length > 5 ? (parts[5] ?? "").Trim() : "0";
            // совместимость: строка только с классификатором — правило включено (короткая запись)
            if (parts.Length == 1) rule.Enabled = true;
            return true;
        }

        /// <summary>Разобрать список правил из настройки <c>Pou.MergeRules</c> (по строке на
        /// правило); кривые строки попадают в предупреждения, остальные читаются.</summary>
        public static List<ScadaPouMergeRule> ParseList(string? text, ICollection<string>? warnings = null)
        {
            var rules = new List<ScadaPouMergeRule>();
            foreach (string line in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                if (!TryParse(trimmed, out var rule, out string error))
                {
                    warnings?.Add($"F165: строка правил объединения «{trimmed}» не разобрана — {error}");
                    continue;
                }
                // одно правило на классификатор: повтор заменяет предыдущее
                rules.RemoveAll(r => string.Equals(r.Classifier, rule.Classifier,
                    StringComparison.OrdinalIgnoreCase));
                rules.Add(rule);
            }
            return rules;
        }

        /// <summary>Сериализовать правила для настройки (только правила с классификатором).</summary>
        public static string SerializeAll(IEnumerable<ScadaPouMergeRule>? rules) =>
            string.Join("\r\n", (rules ?? Array.Empty<ScadaPouMergeRule>())
                .Where(r => r.Classifier.Length > 0)
                .Select(r => r.ToSettingText()));

        /// <summary>Первое включённое правило, подходящее строке (порядок правил — порядок списка).</summary>
        public static ScadaPouMergeRule? Find(IEnumerable<ScadaPouMergeRule>? rules, string? userGroup)
        {
            foreach (var rule in rules ?? Array.Empty<ScadaPouMergeRule>())
                if (rule.IsActive && rule.Matches(userGroup)) return rule;
            return null;
        }


        // ================== помощники ==================

        /// <summary>Сравнение с маской: <c>*</c> — любое число символов, <c>?</c> — один символ;
        /// без масок — равенство без учёта регистра либо вхождение (подстрока).</summary>
        public static bool MaskMatch(string? pattern, string? value)
        {
            string p = (pattern ?? "").Trim();
            string v = (value ?? "").Trim();
            if (p.Length == 0 || v.Length == 0) return false;
            if (p.IndexOf('*') < 0 && p.IndexOf('?') < 0)
                return string.Equals(p, v, StringComparison.OrdinalIgnoreCase) ||
                       v.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0;
            var sb = new StringBuilder("^");
            foreach (char c in p)
                sb.Append(c switch
                {
                    '*' => ".*",
                    '?' => ".",
                    _ => Regex.Escape(c.ToString())
                });
            sb.Append('$');
            return Regex.IsMatch(v, sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Сегменты USERGROUP (разделители «\» и «/»).</summary>
        private static List<string> SplitUserGroup(string? userGroup) =>
            (userGroup ?? "")
                .Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();

        private static bool IsAllRoot(string segment)
        {
            string t = segment.Trim().Trim('[', ']').Trim();
            return string.Equals(t, "ВСЕ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, "Все технологические", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ParseBool(string? text)
        {
            string v = (text ?? "").Trim();
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "да", StringComparison.OrdinalIgnoreCase);
        }

        private static long ParseLong(string? text, long fallback) =>
            long.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out long value) ? value : fallback;

        public override string ToString() => Display;
    }
}

