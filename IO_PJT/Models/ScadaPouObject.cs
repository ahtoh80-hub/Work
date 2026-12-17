using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace IO_PJT.Models
{
    /// <summary>F144: режим окна «Генерация технологических объектов на POU».
    /// «Технологические объекты» — генерация POU по перечню TEHOBJ: шаблон берётся из поля
    /// «Шаблон» строки, <c>{var}</c> заменяется Маркой. «IO_LIST» — генерация логики по данным
    /// IO_LIST: нужны привязки объектов шаблона и привязка TYPNO к шаблону библиотеки
    /// (сама генерация XML из IO_LIST — следующий шаг, F145).</summary>
    public static class ScadaPouMode
    {
        public const string TechObjects = "Технологические объекты";
        public const string IoList = "IO_LIST";

        /// <summary>Варианты для выпадающего списка режима.</summary>
        public static readonly string[] All = { TechObjects, IoList };
    }

    /// <summary>F155: раскладка нескольких марок (экземпляров одного шаблона) внутри одного POU:
    /// вертикально друг под другом, горизонтально в ряд или сеткой по «Столбцов».</summary>
    public static class ScadaInstanceLayout
    {
        public const string Vertical = "Вертикально";
        public const string Horizontal = "Горизонтально";
        public const string Grid = "Сетка";

        /// <summary>Варианты для выпадающего списка раскладки.</summary>
        public static readonly string[] All = { Vertical, Horizontal, Grid };

        /// <summary>Каноническое значение раскладки (пустое/неизвестное — «Вертикально»).</summary>
        public static string Normalize(string? value)
        {
            string v = (value ?? "").Trim();
            if (string.Equals(v, Horizontal, StringComparison.OrdinalIgnoreCase)) return Horizontal;
            if (string.Equals(v, Grid, StringComparison.OrdinalIgnoreCase)) return Grid;
            return Vertical;
        }
    }

    /// <summary>F144: источник значения/имени объекта шаблона в маппинге (scope <c>pouobj</c>
    /// таблицы SCADA_TEMPLATE_VARS, колонка <c>[Source]</c>).</summary>
    public static class ScadaPouObjectSource
    {
        /// <summary>Авто: имя объекта формируется из Марки тех.объекта (токен <c>{var}</c>
        /// и авто-префикс марки для каналов).</summary>
        public const string Var = "{var}";

        /// <summary>Значение берётся из колонки IO_LIST (или из строкового шаблона
        /// <c>{ИмяКолонки}</c> в поле «Литерал») — режим IO_LIST.</summary>
        public const string IoList = "IO_LIST";

        /// <summary>Фиксированный литерал.</summary>
        public const string Literal = "Литерал";

        public static readonly string[] All = { Var, IoList, Literal };

        /// <summary>Каноническое значение источника (пустое/неизвестное — «авто»).</summary>
        public static string Normalize(string? value)
        {
            string v = (value ?? "").Trim();
            if (string.Equals(v, IoList, StringComparison.OrdinalIgnoreCase)) return IoList;
            if (string.Equals(v, Literal, StringComparison.OrdinalIgnoreCase)) return Literal;
            return Var;
        }
    }


    /// <summary>F144: правила именования объектов шаблона библиотеки. В библиотечных шаблонах
    /// <c>{var}</c> — заполнитель марки тех.объекта: <c>{var}_FCOM</c> → <c>МАРКА_FCOM</c>.
    /// Остальные объекты «генерируются на основании {var}»: каналы без токена получают марку
    /// префиксом (<c>.IN0</c> → <c>МАРКА.IN0</c>), константы и вызовы ФБ/функции марку не
    /// используют (тип вызова от тех.объекта не зависит).</summary>
    public static class ScadaPouObjectRules
    {
        /// <summary>Токен марки тех.объекта в именах и значениях объектов шаблона.</summary>
        public const string VarToken = "{var}";

        /// <summary>Токен без учёта регистра: {var}, {Var}, {VAR}, допускаются пробелы.</summary>
        private static readonly Regex VarTokenRe = new(
            @"\{\s*var\s*\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Имя содержит заполнитель марки.</summary>
        public static bool HasVarToken(string? name) =>
            !string.IsNullOrEmpty(name) && VarTokenRe.IsMatch(name!);

        /// <summary>Заменить все заполнители марки на <paramref name="marka"/>; при пустой марке
        /// токен сохраняется (видно, что подстановка не выполнена).</summary>
        public static string Substitute(string? text, string? marka)
        {
            string src = text ?? "";
            string m = (marka ?? "").Trim();
            if (src.Length == 0 || m.Length == 0 || !HasVarToken(src)) return src;
            return VarTokenRe.Replace(src, _ => m);
        }

        /// <summary>Канал схемы (GROBJTYPE 31) — объект состава типа (ISA).</summary>
        public static bool IsChannel(string? groBjType) => (groBjType ?? "").Trim() == "31";

        /// <summary>Объект может получить значение: канал (31), константа (34), подпись (1).</summary>
        public static bool IsValueKind(string? groBjType)
        {
            string gt = (groBjType ?? "").Trim();
            return gt == "31" || gt == "34" || gt == "1";
        }

        /// <summary>Русское название вида объекта (как <see cref="ScadaSchemePrimitive.KindText"/>).</summary>
        public static string KindOf(string? groBjType) => (groBjType ?? "").Trim() switch
        {
            "1" => "подпись",
            "31" => "канал",
            "34" => "константа",
            "35" => "операция",
            "36" => "функция",
            "37" => "вызов ФБ",
            "" => "примитив",
            var gt => "примитив " + gt
        };

        /// <summary>Ключ шаблона в маппинге: «Тип|ID» (имя типа не меняется при перенумерации;
        /// ID — TEMPLATE/@ID, он же DEFPOUID типа).</summary>
        public static string TemplateKey(string? ownerTypeName, long templateId) =>
            (ownerTypeName ?? "").Trim() + "|" + templateId.ToString();

        /// <summary>Имя объекта после подстановки: токен <c>{var}</c> → марка; канал без токена
        /// получает марку префиксом (если включён авто-префикс); иначе — окончание из маппинга.</summary>
        public static string RenderName(string? name, string? groBjType, string? marka,
            bool autoPrefixChannels, string? suffix = "")
        {
            string src = (name ?? "").Trim();
            string m = (marka ?? "").Trim();
            string s = (suffix ?? "").Trim();
            if (HasVarToken(src))
            {
                string rendered = Substitute(src, m);
                return s.Length > 0 ? rendered + s : rendered;
            }
            if (m.Length > 0 && autoPrefixChannels && IsChannel(groBjType) && src.Length > 0)
                return m + src;
            return s.Length > 0 ? src + s : src;
        }

        /// <summary>Значение объекта после подстановки (марка в литерале: <c>{var}_IV</c>).</summary>
        public static string RenderValue(string? literal, string? marka) => Substitute(literal, marka);
    }

    /// <summary>F144: именованный объект шаблона библиотеки — канал (31), константа (34),
    /// вызов ФБ/функция/операция (37/36/35), подпись (1). Строка грида «Объекты шаблона»:
    /// правило имени (токен <c>{var}</c> / авто-префикс) и привязка значения (режим IO_LIST).
    /// Хранится в SCADA_TEMPLATE_VARS со <c>Scope = pouobj</c>, ключ — <see cref="TemplateKey"/>.</summary>
    public sealed class ScadaPouObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            OnChanged(nameof(NamePreview));
            OnChanged(nameof(ValuePreview));
            OnChanged(nameof(BindingText));
            return true;
        }

        /// <summary>Ключ шаблона-владельца «Тип|ID» (для сохранения маппинга).</summary>
        public string TemplateKey { get; set; } = "";

        /// <summary>Имя шаблона (TEMPLATE/@Name).</summary>
        public string TemplateName { get; set; } = "";

        /// <summary>Имя библиотечного типа-владельца.</summary>
        public string OwnerTypeName { get; set; } = "";

        /// <summary>Имя объекта в шаблоне (значение <c>[TEXT]</c> канала/подписи, тип константы,
        /// тип вызываемого блока) — как есть, возможно с токеном <c>{var}</c>.</summary>
        public string Var { get; set; } = "";

        /// <summary>Код графического объекта (31/34/35/36/37/1).</summary>
        public string GroBjType { get; set; } = "";

        /// <summary>Вид объекта по-русски: канал/константа/вызов ФБ/функция/операция/подпись.</summary>
        public string Kind => ScadaPouObjectRules.KindOf(GroBjType);

        /// <summary>Подпись строки грида: имя объекта; у безымянного канала — «канал #ID».</summary>
        public string Display => Var.Length > 0
            ? Var
            : CardId > 0 ? Kind + " #" + CardId : "—";

        /// <summary>Что вызывает объект: «TACSfbl.AD_v2» (LIBNAME.TYPENAME) или текстовый литерал.</summary>
        public string CallType { get; set; } = "";

        /// <summary>ID объекта состава (ISAOBJ) для каналов шаблона.</summary>
        public long CardId { get; set; }

        /// <summary>Страница схемы (PAGEID).</summary>
        public long PageId { get; set; }

        /// <summary>Координата X примитива в шаблоне (порядок строк грида).</summary>
        public int X { get; set; }

        /// <summary>Координата Y примитива в шаблоне (порядок строк грида).</summary>
        public int Y { get; set; }

        /// <summary>Сколько раз объект встречается в шаблоне.</summary>
        public int Occurrences { get; set; } = 1;

        /// <summary>Имя содержит заполнитель марки.</summary>
        public bool HasVarToken => ScadaPouObjectRules.HasVarToken(Var);

        /// <summary>Значение объекта можно задать привязкой (канал/константа/подпись).</summary>
        public bool IsBindable => ScadaPouObjectRules.IsValueKind(GroBjType);

        /// <summary>Канал схемы (авто-префикс марки применяется только к каналам).</summary>
        public bool IsChannel => ScadaPouObjectRules.IsChannel(GroBjType);

        /// <summary>Правило имени: явный токен <c>{var}</c>, авто-префикс канала или «как в шаблоне».</summary>
        public string RuleText => HasVarToken
            ? "{var} → марка"
            : IsChannel ? "марка + имя канала" : "как в шаблоне";

        private string _marka = "";

        /// <summary>Марка выбранной строки тех.объектов — для предпросмотра имени/значения.</summary>
        public string Marka
        {
            get => _marka;
            set => Set(ref _marka, value ?? "");
        }

        private string _source = ScadaPouObjectSource.Var;

        /// <summary>Источник привязки: «{var}» (авто), «IO_LIST» (колонка/шаблон), «Литерал».</summary>
        public string Source
        {
            get => _source;
            set
            {
                if (!Set(ref _source, ScadaPouObjectSource.Normalize(value))) return;
                OnChanged(nameof(IsIoListSource));
                OnChanged(nameof(IsLiteralSource));
            }
        }

        /// <summary>Источник — колонка IO_LIST (или строковый шаблон по колонкам).</summary>
        public bool IsIoListSource => Source == ScadaPouObjectSource.IoList;

        /// <summary>Источник — литерал.</summary>
        public bool IsLiteralSource => Source == ScadaPouObjectSource.Literal;

        private string _ioColumn = "";

        /// <summary>Колонка IO_LIST (FieldRegistry) — источник значения объекта.</summary>
        public string IoColumn
        {
            get => _ioColumn;
            set => Set(ref _ioColumn, value ?? "");
        }

        private string _literal = "";

        /// <summary>Литерал или строковый шаблон (<c>{M_DcsTag}</c>) — значение объекта.</summary>
        public string Literal
        {
            get => _literal;
            set => Set(ref _literal, value ?? "");
        }

        private string _nameSuffix = "";

        /// <summary>Окончание имени объекта (добавляется к имени после подстановки).</summary>
        public string NameSuffix
        {
            get => _nameSuffix;
            set => Set(ref _nameSuffix, value ?? "");
        }

        private bool _autoPrefixChannels = true;

        /// <summary>Авто-префикс марки для каналов без токена (переключатель окна).</summary>
        public bool AutoPrefixChannels
        {
            get => _autoPrefixChannels;
            set
            {
                if (!Set(ref _autoPrefixChannels, value)) return;
                OnChanged(nameof(NamePreview));
            }
        }

        /// <summary>Имя объекта после подстановки марки (предпросмотр строки).</summary>
        public string NamePreview =>
            ScadaPouObjectRules.RenderName(Var, GroBjType, Marka, AutoPrefixChannels, NameSuffix);

        /// <summary>Значение после подстановки: для IO_LIST видно правило (колонка или шаблон).</summary>
        public string ValuePreview
        {
            get
            {
                if (Source == ScadaPouObjectSource.IoList)
                {
                    string tpl = Literal.Trim();
                    if (tpl.Length > 0) return ScadaPouObjectRules.Substitute(tpl, Marka);
                    string col = IoColumn.Trim();
                    return col.Length > 0 ? "⟵ " + col : "";
                }
                return ScadaPouObjectRules.Substitute(Literal, Marka);
            }
        }

        /// <summary>Привязка одной строкой для статуса: «IO_LIST: M_DcsTag».</summary>
        public string BindingText => Source == ScadaPouObjectSource.IoList
            ? (IoColumn.Trim().Length > 0 ? "IO_LIST: " + IoColumn.Trim() : "IO_LIST")
            : Source == ScadaPouObjectSource.Literal
                ? "литерал: " + Literal.Trim()
                : "{var}";

        public override string ToString() => Kind + " " + Var;
    }

    /// <summary>F144: привязка TYPNO к шаблону библиотеки SCADA (таблица SCADA_POU_TYPNO_MAP) —
    /// обязательна для режима генерации логики по IO_LIST. <c>Template</c> — ключ шаблона
    /// «Тип|ID» либо имя шаблона/типа библиотеки (разрешается при генерации).</summary>
    public sealed class ScadaPouTypnoBinding : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        private string _typno = "";

        /// <summary>TYPNO из IO_LIST (ключ строки).</summary>
        public string Typno
        {
            get => _typno;
            set => Set(ref _typno, value ?? "");
        }

        private string _template = "";

        /// <summary>Шаблон библиотеки: «Тип|ID», имя шаблона или имя типа.</summary>
        public string Template
        {
            get => _template;
            set => Set(ref _template, value ?? "");
        }

        private string _note = "";

        /// <summary>Примечание (источник привязки, автор, дата).</summary>
        public string Note
        {
            get => _note;
            set => Set(ref _note, value ?? "");
        }

        public override string ToString() => Typno + " → " + Template;
    }
}

