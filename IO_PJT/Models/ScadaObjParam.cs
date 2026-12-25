using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IO_PJT.Models
{
    /// <summary>F164: куда писать значение параметра в XML тех. объектов.
    /// <c>Isa:Поле</c> — поле упакованного <c>IsaCard/@INITIALVALUE</c> (тип блока по каталогу
    /// TACSfbl); <c>PARAM:Атрибут</c> — атрибут паспорта канала
    /// (<c>S0</c> низа шкалы, <c>S100</c> верха, <c>M</c> точность, <c>ED_IZM</c>, <c>KA</c>, <c>KB</c>);
    /// <c>Calc:Имя</c> — вычисляемое значение (Gis/Wsig — формула задаётся настройкой).</summary>
    public static class ScadaObjParamTargets
    {
        public const string IsaPrefix = "Isa:";
        public const string ParamPrefix = "PARAM:";
        public const string CalcPrefix = "Calc:";

        public static string Isa(string field) => IsaPrefix + field;
        public static string Param(string attribute) => ParamPrefix + attribute;
        public static string Calc(string name) => CalcPrefix + name;

        public static bool IsIsa(string? target) =>
            !string.IsNullOrEmpty(target) && target.StartsWith(IsaPrefix, StringComparison.OrdinalIgnoreCase);
        public static bool IsParam(string? target) =>
            !string.IsNullOrEmpty(target) && target.StartsWith(ParamPrefix, StringComparison.OrdinalIgnoreCase);
        public static bool IsCalc(string? target) =>
            !string.IsNullOrEmpty(target) && target.StartsWith(CalcPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>Имя поля ISA (после «Isa:»); пусто — цель не этого вида.</summary>
        public static string IsaField(string? target) =>
            IsIsa(target) ? target![IsaPrefix.Length..].Trim() : "";

        /// <summary>Имя атрибута PARAM (после «PARAM:»); пусто — цель не этого вида.</summary>
        public static string ParamAttribute(string? target) =>
            IsParam(target) ? target![ParamPrefix.Length..].Trim() : "";

        /// <summary>Имя калькулятора (после «Calc:»); пусто — цель не этого вида.</summary>
        public static string CalcName(string? target) =>
            IsCalc(target) ? target![CalcPrefix.Length..].Trim() : "";
    }

    /// <summary>F164: источник значения параметра (как у F12 — строка, а не enum: значение
    /// хранится в SCADA_TEHOBJ_PARAM_RULES и переживает перезапуск).</summary>
    public static class ScadaObjParamSources
    {
        /// <summary>Поле IO LIST (Range_MIN, Range_MAX, LL, L, H, HH, Eng_Unit, …).</summary>
        public const string IoList = "IO_LIST";
        /// <summary>Литерал/структура {ИмяКолонки} (как у Доп.параметра F12).</summary>
        public const string Literal = "Литерал";
        /// <summary>«По умолчанию» — значение DefaultValue правила (или глобальный дефолт).</summary>
        public const string Default = "По умолчанию";
        /// <summary>Вычисляемое значение (Gis/Wsig) — формула берётся из настроек.</summary>
        public const string Calc = "Вычисление";
        /// <summary>Не менять (правило выключено по смыслу, но остаётся в таблице).</summary>
        public const string Keep = "Не менять";

        public static readonly string[] All = { IoList, Literal, Default, Calc, Keep };
    }

    /// <summary>F164: состояние строки превью (что сделано/почему пропущено).</summary>
    public static class ScadaObjParamStates
    {
        public const string Changed = "обновлено";
        public const string Unchanged = "без изменений";
        public const string DefaultUsed = "по умолчанию";
        public const string NoPoint = "нет точки в IO_LIST";
        public const string NoField = "поле не заполнено";
        public const string NoParam = "нет параметра/типа";
        public const string CalcPending = "вычисление не задано";
        public const string Error = "ошибка";
    }

    /// <summary>F164: правило «параметр шаблона SCADA → поле IO LIST / литерал / умолчание».
    /// Хранится в SCADA_TEHOBJ_PARAM_RULES (профиль + шаблон + параметр + цель);
    /// галочка <see cref="Enabled"/> — «этот параметр менять».</summary>
    public sealed class ScadaObjParamRule : INotifyPropertyChanged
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

        private long _id;
        public long Id { get => _id; set => Set(ref _id, value); }

        private string _profile = "";
        /// <summary>Профиль настроек (SCADA_TEHOBJ_SETTINGS.Profile); пусто — «по умолчанию».</summary>
        public string Profile { get => _profile; set => Set(ref _profile, value ?? ""); }

        private string _template = "*";
        /// <summary>TEMPLATENAME объекта SCADA («ADR+AD3+HLB», «AD3_v2_lite») либо «*» — все.</summary>
        public string Template { get => _template; set => Set(ref _template, value ?? ""); }

        private string _param = "";
        /// <summary>Имя параметра (PARAMNAME) — «[]AD_ШкВ»; для цели Isa: — справочно.</summary>
        public string Param { get => _param; set => Set(ref _param, value ?? ""); }

        private string _target = ScadaObjParamTargets.Isa("IN100");
        /// <summary>Куда писать: Isa:Поле, PARAM:Атрибут или Calc:Имя.</summary>
        public string Target { get => _target; set => Set(ref _target, value ?? ""); }

        private string _source = ScadaObjParamSources.IoList;
        /// <summary>Источник значения (IO_LIST / Литерал / По умолчанию / Вычисление / Не менять).</summary>
        public string Source { get => _source; set => Set(ref _source, value ?? ""); }

        private string _field = "Range_MAX";
        /// <summary>Колонка IO LIST (FieldRegistry) для источника IO_LIST.</summary>
        public string Field { get => _field; set => Set(ref _field, value ?? ""); }

        private string _literal = "";
        /// <summary>Литерал/структура {ИмяКолонки} для источника Литерал/По умолчанию.</summary>
        public string Literal { get => _literal; set => Set(ref _literal, value ?? ""); }

        private string _defaultValue = "";
        /// <summary>Значение, если поля/точки нет (пусто — глобальный дефолт настроек).</summary>
        public string DefaultValue { get => _defaultValue; set => Set(ref _defaultValue, value ?? ""); }

        private bool _enabled = true;
        /// <summary>Галочка «менять этот параметр».</summary>
        public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

        private int _priority = 100;
        public int Priority { get => _priority; set => Set(ref _priority, value); }

        private string _note = "";
        public string Note { get => _note; set => Set(ref _note, value ?? ""); }

        /// <summary>Копия правила (для «Заполнить по образцу» и сохранения).</summary>
        public ScadaObjParamRule Clone() => new()
        {
            Id = Id,
            Profile = Profile,
            Template = Template,
            Param = Param,
            Target = Target,
            Source = Source,
            Field = Field,
            Literal = Literal,
            DefaultValue = DefaultValue,
            Enabled = Enabled,
            Priority = Priority,
            Note = Note
        };
    }

    /// <summary>F164: скалярные настройки окна «Обновление шкал и уставок» (профиль
    /// SCADA_TEHOBJ_SETTINGS, ключи «ObjParam.*»): ключ привязки объекта к точке IO_LIST,
    /// режим сравнения марок, глобальные умолчания и путь каталога типов TACSfbl.</summary>
    public sealed class ScadaObjParamSettings : INotifyPropertyChanged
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

        /// <summary>Режимы сравнения Марки объекта с ключом точки IO_LIST.</summary>
        public static readonly string[] MatchModes = { "Точно", "Без «_»", "Маска" };

        private string _markaField = "Tag";
        /// <summary>Колонка IO_LIST, из которой строится Марка (Tag → MakeMarka; M_Marka — как есть).</summary>
        public string MarkaField { get => _markaField; set => Set(ref _markaField, value ?? ""); }

        private string _matchMode = "Точно";
        /// <summary>Точно / Без «_» / Маска (см. MaskPattern).</summary>
        public string MatchMode { get => _matchMode; set => Set(ref _matchMode, value ?? ""); }

        private string _markaMask = "";
        /// <summary>Маска сопоставления (режим «Маска»): «*{Marka}» — пример.</summary>
        public string MarkaMask { get => _markaMask; set => Set(ref _markaMask, value ?? ""); }

        private string _typeCatalogPath = "";
        /// <summary>Файл каталога типов TACSfbl (*_all_*.txt) для разбора полей IsaCard.</summary>
        public string TypeCatalogPath { get => _typeCatalogPath; set => Set(ref _typeCatalogPath, value ?? ""); }

        private bool _onlyChanged = true;
        /// <summary>В превью — только строки с изменениями (отчёт всегда полный).</summary>
        public bool OnlyChanged { get => _onlyChanged; set => Set(ref _onlyChanged, value); }

        private bool _overwriteOutput;
        /// <summary>Перезаписывать исходный XML (по умолчанию — новый файл «*_params.xml»).</summary>
        public bool OverwriteOutput { get => _overwriteOutput; set => Set(ref _overwriteOutput, value); }

        private string _outputSuffix = "_params";
        /// <summary>Суффикс имени выходного файла.</summary>
        public string OutputSuffix { get => _outputSuffix; set => Set(ref _outputSuffix, value ?? ""); }

        private string _defaultScaleMin = "";
        /// <summary>Глобальное умолчание низ шкалы (если поле IO LIST пусто/нет точки).</summary>
        public string DefaultScaleMin { get => _defaultScaleMin; set => Set(ref _defaultScaleMin, value ?? ""); }

        private string _defaultScaleMax = "";
        /// <summary>Глобальное умолчание верх шкалы.</summary>
        public string DefaultScaleMax { get => _defaultScaleMax; set => Set(ref _defaultScaleMax, value ?? ""); }

        private string _defaultAlarms = "";
        /// <summary>Глобальное умолчание уставок (LL/L/H/HH), если поле пусто.</summary>
        public string DefaultAlarms { get => _defaultAlarms; set => Set(ref _defaultAlarms, value ?? ""); }

        private string _gisPercent = "";
        /// <summary>Значение гистерезиса Gis (Calc:Gis); пусто — «вычисление не задано».</summary>
        public string GisPercent { get => _gisPercent; set => Set(ref _gisPercent, value ?? ""); }

        private string _wsigMask = "";
        /// <summary>Маска Wsig (Calc:Wsig); пусто — «вычисление не задано».</summary>
        public string WsigMask { get => _wsigMask; set => Set(ref _wsigMask, value ?? ""); }

        private bool _wsigAuto = true;
        /// <summary>F164.1: Wsig собирать автоматически — биты включённых уставок (An/PAn/Pn/Pv/PAv/Av);
        /// явно заданный <see cref="WsigMask"/> имеет приоритет.</summary>
        public bool WsigAuto { get => _wsigAuto; set => Set(ref _wsigAuto, value); }

        private bool _wsigRateControl;
        /// <summary>F164.1: бит 6 Wsig — контроль достоверности по скорости изменения сигнала.</summary>
        public bool WsigRateControl { get => _wsigRateControl; set => Set(ref _wsigRateControl, value); }

        private string _markaFilter = "";
        /// <summary>Фильтр по марке (подстрока, регистр не важен; пусто — все объекты).</summary>
        public string MarkaFilter { get => _markaFilter; set => Set(ref _markaFilter, value ?? ""); }

        private string _templateFilter = "";
        /// <summary>Фильтр по шаблону (подстрока).</summary>
        public string TemplateFilter { get => _templateFilter; set => Set(ref _templateFilter, value ?? ""); }
    }

    /// <summary>F164: строка превью «объект × параметр» (было → стало, состояние).</summary>
    public sealed class ScadaObjParamRow
    {
        public int ObjectIndex { get; set; }
        public string Marka { get; set; } = "";
        public string Template { get; set; } = "";
        public string TypeName { get; set; } = "";
        public string Param { get; set; } = "";
        public string Target { get; set; } = "";
        public string Field { get; set; } = "";
        public string OldValue { get; set; } = "";
        public string NewValue { get; set; } = "";
        public string State { get; set; } = "";

        /// <summary>Строка меняет файл (для фильтра «только изменения» и счётчиков).</summary>
        public bool Changed => State == ScadaObjParamStates.Changed ||
                               State == ScadaObjParamStates.DefaultUsed;
    }

    /// <summary>F164: правка атрибута PARAM (паспорт канала) в плане объекта.</summary>
    public sealed class ScadaObjParamAttrEdit
    {
        public string Param { get; set; } = "";
        public string Attribute { get; set; } = "";
        public string OldValue { get; set; } = "";
        public string NewValue { get; set; } = "";
    }

    /// <summary>F164: план правки одной ISA-карты объекта (упакованное значение).</summary>
    public sealed class ScadaObjParamCardPlan
    {
        public string TypeName { get; set; } = "";
        public string OldValue { get; set; } = "";
        public string NewValue { get; set; } = "";
        public bool Changed => !string.Equals(OldValue, NewValue, StringComparison.Ordinal);
    }

    /// <summary>F164: план правок по одному объекту тех. объектов (для записи XML).</summary>
    public sealed class ScadaObjParamObjectPlan
    {
        public int Index { get; set; }
        public string Marka { get; set; } = "";
        public string Template { get; set; } = "";
        public System.Collections.Generic.List<ScadaObjParamCardPlan> Cards { get; } = new();
        public System.Collections.Generic.List<ScadaObjParamAttrEdit> AttrEdits { get; } = new();
        public bool Changed => Cards.Exists(c => c.Changed) || AttrEdits.Count > 0;
    }

    /// <summary>F164: результат проверки/применения (строки превью + планы + счётчики).</summary>
    public sealed class ScadaObjParamResult
    {
        public System.Collections.Generic.List<ScadaObjParamRow> Rows { get; } = new();
        public System.Collections.Generic.List<ScadaObjParamObjectPlan> Plans { get; } = new();

        public int Objects { get; set; }
        public int ObjectsMatched { get; set; }
        public int ObjectsNoPoint { get; set; }
        public int ObjectsSkippedType { get; set; }
        public int ObjectsSkippedRules { get; set; }

        public int Changed { get; set; }
        public int Unchanged { get; set; }
        public int DefaultsUsed { get; set; }
        public int NoPoint { get; set; }
        public int NoField { get; set; }
        public int NoParam { get; set; }
        public int CalcPending { get; set; }
        public int Errors { get; set; }

        /// <summary>Объектов, у которых есть что писать в файл.</summary>
        public int PlannableObjects
        {
            get
            {
                int n = 0;
                foreach (var p in Plans) if (p.Changed) n++;
                return n;
            }
        }

        public System.Collections.Generic.List<string> Warnings { get; } = new();
    }
}
