using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace IO_PJT.Models
{
    /// <summary>F157: параметры POU ОТДЕЛЬНОГО шаблона библиотеки — переопределение общих
    /// настроек «Pou.*» (марки в POU, имя POU, раскладка, страница, ID). Хранится в
    /// SCADA_POU_TEMPLATE_SETTINGS: одна строка на шаблон (ключ «Тип|ID»), значения —
    /// текстом как в базе, <b>пустая строка = наследовать общую настройку</b>.
    /// Строковые поля выбраны намеренно: 1:1 с колонками таблицы (запись/чтение без
    /// преобразований), а «наследовать» — это просто пустое значение.</summary>
    public sealed class ScadaPouTemplateSettings : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        /// <summary>Строковое поле с уведомлением зависимых вычисляемых свойств
        /// (флаг «свои настройки», прогноз POU, пример имени POU).</summary>
        private bool SetText(ref string field, string? value, [CallerMemberName] string? name = null)
        {
            string text = (value ?? "").Trim();
            if (string.Equals(field, text, StringComparison.Ordinal)) return false;
            field = text;
            OnChanged(name);
            OnChanged(nameof(IsOverridden));
            OnChanged(nameof(OverrideMark));
            OnChanged(nameof(OverrideSummary));
            OnChanged(nameof(PouCountText));
            OnChanged(nameof(NamePreview));
            return true;
        }

        // ================== идентификация шаблона ==================

        /// <summary>Ключ шаблона «Тип|ID» (SCADA_TEMPLATE_VARS, SCADA_POU_TYPNO_MAP, объекты POU).</summary>
        public string TemplateKey { get; set; } = "";

        /// <summary>Имя шаблона библиотеки (TEMPLATE/@Name).</summary>
        public string TemplateName { get; set; } = "";

        /// <summary>Имя библиотечного типа-владельца шаблона.</summary>
        public string OwnerTypeName { get; set; } = "";

        private string _templateIdText = "";

        /// <summary>ID шаблона в библиотеке (TEMPLATE/@ID).</summary>
        public string TemplateIdText
        {
            get => _templateIdText;
            set => SetText(ref _templateIdText, value, nameof(TemplateIdText));
        }

        /// <summary>ID шаблона числом (0 — не задан).</summary>
        public long TemplateId => ParseLong(TemplateIdText, 0);

        // ================== переопределяемые параметры ('' — наследовать общее) ==================

        private string _instancesPerPouText = "";
        /// <summary>Марок шаблона в одном POU (1…64); пусто — общая настройка.</summary>
        public string InstancesPerPouText
        {
            get => _instancesPerPouText;
            set => SetText(ref _instancesPerPouText, value, nameof(InstancesPerPouText));
        }

        private string _pouNameTemplateText = "";
        /// <summary>Шаблон имени POU (токены ScadaPouNameRules); пусто — общая настройка.</summary>
        public string PouNameTemplateText
        {
            get => _pouNameTemplateText;
            set => SetText(ref _pouNameTemplateText, value, nameof(PouNameTemplateText));
        }

        private string _instanceLayoutText = "";
        /// <summary>Раскладка экземпляров: «Вертикально»/«Горизонтально»/«Сетка».</summary>
        public string InstanceLayoutText
        {
            get => _instanceLayoutText;
            set => SetText(ref _instanceLayoutText, value, nameof(InstanceLayoutText));
        }

        private string _instanceColumnsText = "";
        public string InstanceColumnsText
        {
            get => _instanceColumnsText;
            set => SetText(ref _instanceColumnsText, value, nameof(InstanceColumnsText));
        }

        private string _instanceGapXText = "";
        public string InstanceGapXText
        {
            get => _instanceGapXText;
            set => SetText(ref _instanceGapXText, value, nameof(InstanceGapXText));
        }

        private string _instanceGapYText = "";
        public string InstanceGapYText
        {
            get => _instanceGapYText;
            set => SetText(ref _instanceGapYText, value, nameof(InstanceGapYText));
        }

        private string _autoGrowPageText = "";
        /// <summary>Страница POU под раскладку: «1»/«0»; пусто — общая настройка.</summary>
        public string AutoGrowPageText
        {
            get => _autoGrowPageText;
            set => SetText(ref _autoGrowPageText, value, nameof(AutoGrowPageText));
        }

        private string _pouWidthText = "";
        public string PouWidthText
        {
            get => _pouWidthText;
            set => SetText(ref _pouWidthText, value, nameof(PouWidthText));
        }

        private string _pouHeightText = "";
        public string PouHeightText
        {
            get => _pouHeightText;
            set => SetText(ref _pouHeightText, value, nameof(PouHeightText));
        }

        private string _pouPerFileText = "";
        /// <summary>POU в одном файле (0 — без ограничения); пусто — общая настройка.</summary>
        public string PouPerFileText
        {
            get => _pouPerFileText;
            set => SetText(ref _pouPerFileText, value, nameof(PouPerFileText));
        }

        private string _includeLabelsText = "";
        /// <summary>Включать подписи схемы: «1»/«0»; пусто — общая настройка.</summary>
        public string IncludeLabelsText
        {
            get => _includeLabelsText;
            set => SetText(ref _includeLabelsText, value, nameof(IncludeLabelsText));
        }

        private string _coveredLabelsInBlockText = "";
        /// <summary>Текст подписей из-под блоков — в блок: «1»/«0».</summary>
        public string CoveredLabelsInBlockText
        {
            get => _coveredLabelsInBlockText;
            set => SetText(ref _coveredLabelsInBlockText, value, nameof(CoveredLabelsInBlockText));
        }

        private string _coveredLabelsInCardBlocksText = "";
        /// <summary>F161: писать текст и в блоки с карточкой: «1»/«0» (по умолчанию запрещено —
        /// T11Text входит в тег карточки, F109).</summary>
        public string CoveredLabelsInCardBlocksText
        {
            get => _coveredLabelsInCardBlocksText;
            set => SetText(ref _coveredLabelsInCardBlocksText, value, nameof(CoveredLabelsInCardBlocksText));
        }

        private string _dropCoveredLabelsText = "";
        /// <summary>F161: не выводить перекрытые блоком подписи: «1»/«0» (они всё равно не видны).</summary>
        public string DropCoveredLabelsText
        {
            get => _dropCoveredLabelsText;
            set => SetText(ref _dropCoveredLabelsText, value, nameof(DropCoveredLabelsText));
        }

        private string _basePouIdText = "";
        public string BasePouIdText
        {
            get => _basePouIdText;
            set => SetText(ref _basePouIdText, value, nameof(BasePouIdText));
        }

        private string _basePouNumText = "";
        public string BasePouNumText
        {
            get => _basePouNumText;
            set => SetText(ref _basePouNumText, value, nameof(BasePouNumText));
        }

        private string _baseT11IdText = "";
        public string BaseT11IdText
        {
            get => _baseT11IdText;
            set => SetText(ref _baseT11IdText, value, nameof(BaseT11IdText));
        }

        private string _baseCardIdText = "";
        public string BaseCardIdText
        {
            get => _baseCardIdText;
            set => SetText(ref _baseCardIdText, value, nameof(BaseCardIdText));
        }

        private string _idStrideText = "";
        public string IdStrideText
        {
            get => _idStrideText;
            set => SetText(ref _idStrideText, value, nameof(IdStrideText));
        }

        // ================== счётчики и состояния (заполняет ViewModel) ==================

        private int _markaCount;
        /// <summary>Сколько марок (строк перечня) этого шаблона в открытом TEHOBJ.</summary>
        public int MarkaCount
        {
            get => _markaCount;
            set
            {
                if (_markaCount == value) return;
                _markaCount = value;
                OnChanged(nameof(MarkaCount));
                OnChanged(nameof(PouCountText));
                OnChanged(nameof(GlobalPouCountText));
            }
        }

        private string _markaExample = "";
        /// <summary>Первая марка шаблона (пример имени POU).</summary>
        public string MarkaExample
        {
            get => _markaExample;
            set
            {
                if (string.Equals(_markaExample, value ?? "", StringComparison.Ordinal)) return;
                _markaExample = value ?? "";
                OnChanged(nameof(MarkaExample));
                OnChanged(nameof(NamePreview));
            }
        }

        private int _globalInstancesPerPou = 1;
        /// <summary>Общее «Марок на POU» (подсказка «(общие: N)» и прогноз POU при общей настройке).</summary>
        public int GlobalInstancesPerPou
        {
            get => _globalInstancesPerPou;
            set
            {
                int per = Math.Max(1, value);
                if (_globalInstancesPerPou == per) return;
                _globalInstancesPerPou = per;
                OnChanged(nameof(GlobalInstancesPerPou));
                OnChanged(nameof(GlobalPouCountText));
            }
        }

        private string _namePreview = "";
        /// <summary>Пример имени POU по первой марке (считает ViewModel правилами F155).</summary>
        public string NamePreview
        {
            get => _namePreview;
            set
            {
                if (string.Equals(_namePreview, value ?? "", StringComparison.Ordinal)) return;
                _namePreview = value ?? "";
                OnChanged(nameof(NamePreview));
            }
        }

        private bool _isSelected;
        /// <summary>F157: отметка строки в гриде (массовые операции: копировать/сбросить).</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnChanged(nameof(IsSelected));
            }
        }

        /// <summary>Есть ли хотя бы одно переопределение (пустая строка — наследование).</summary>
        public bool IsOverridden =>
            InstancesPerPouText.Length > 0 || PouNameTemplateText.Length > 0 ||
            InstanceLayoutText.Length > 0 || InstanceColumnsText.Length > 0 ||
            InstanceGapXText.Length > 0 || InstanceGapYText.Length > 0 ||
            AutoGrowPageText.Length > 0 || PouWidthText.Length > 0 || PouHeightText.Length > 0 ||
            PouPerFileText.Length > 0 || IncludeLabelsText.Length > 0 ||
            CoveredLabelsInBlockText.Length > 0 || CoveredLabelsInCardBlocksText.Length > 0 ||
            DropCoveredLabelsText.Length > 0 || BasePouIdText.Length > 0 ||
            BasePouNumText.Length > 0 || BaseT11IdText.Length > 0 ||
            BaseCardIdText.Length > 0 || IdStrideText.Length > 0;

        /// <summary>Метка грида: «•» — у шаблона свои настройки, пусто — как в общих.</summary>
        public string OverrideMark => IsOverridden ? "•" : "";

        /// <summary>Эффективное «Марок на POU»: своё значение (1…64), иначе общее.</summary>
        public int EffectiveInstancesPerPou
        {
            get
            {
                long own = ParseLong(InstancesPerPouText, 0);
                return own >= 1 && own <= 64 ? (int)own : Math.Max(1, GlobalInstancesPerPou);
            }
        }

        /// <summary>Прогноз числа POU шаблона: марок / N (нет марок — «—»).</summary>
        public string PouCountText => MarkaCount <= 0
            ? "—"
            : PouCountOf(MarkaCount, EffectiveInstancesPerPou).ToString(CultureInfo.InvariantCulture);

        /// <summary>Число POU при ОБЩЕЙ настройке (видно, что даёт переопределение).</summary>
        public string GlobalPouCountText => MarkaCount <= 0
            ? "—"
            : PouCountOf(MarkaCount, GlobalInstancesPerPou).ToString(CultureInfo.InvariantCulture);

        /// <summary>Строка для списка/подсказки: «Тип|ID · Шаблон».</summary>
        public string Display => TemplateKey.Length > 0
            ? TemplateKey + " · " + (TemplateName.Length > 0 ? TemplateName : "шаблон")
            : TemplateName;

        /// <summary>Что именно переопределено (кратко, для подсказки строки грида).</summary>
        public string OverrideSummary
        {
            get
            {
                var parts = new List<string>();
                if (InstancesPerPouText.Length > 0) parts.Add("марок в POU " + InstancesPerPouText);
                if (PouNameTemplateText.Length > 0) parts.Add("имя «" + PouNameTemplateText + "»");
                if (InstanceLayoutText.Length > 0) parts.Add("раскладка " + InstanceLayoutText);
                if (InstanceColumnsText.Length > 0) parts.Add("столбцов " + InstanceColumnsText);
                if (InstanceGapXText.Length > 0 || InstanceGapYText.Length > 0)
                    parts.Add("зазор " + (InstanceGapXText.Length > 0 ? InstanceGapXText : "—") + "×" +
                              (InstanceGapYText.Length > 0 ? InstanceGapYText : "—"));
                if (AutoGrowPageText.Length > 0)
                    parts.Add("страница под раскладку: " + YesNo(AutoGrowPageText));
                if (PouWidthText.Length > 0 || PouHeightText.Length > 0)
                    parts.Add("страница " + (PouWidthText.Length > 0 ? PouWidthText : "—") + "×" +
                              (PouHeightText.Length > 0 ? PouHeightText : "—"));
                if (PouPerFileText.Length > 0) parts.Add("POU в файле " + PouPerFileText);
                if (IncludeLabelsText.Length > 0) parts.Add("подписи: " + YesNo(IncludeLabelsText));
                if (CoveredLabelsInBlockText.Length > 0)
                    parts.Add("подписи из-под блоков в блок: " + YesNo(CoveredLabelsInBlockText));
                if (CoveredLabelsInCardBlocksText.Length > 0)
                    parts.Add("…и в блоки с карточкой: " + YesNo(CoveredLabelsInCardBlocksText));
                if (DropCoveredLabelsText.Length > 0)
                    parts.Add("не выводить перекрытые подписи: " + YesNo(DropCoveredLabelsText));
                if (BasePouIdText.Length > 0) parts.Add("ID POU " + BasePouIdText);
                if (BasePouNumText.Length > 0) parts.Add("POUNum " + BasePouNumText);
                if (BaseT11IdText.Length > 0) parts.Add("ID элементов " + BaseT11IdText);
                if (BaseCardIdText.Length > 0) parts.Add("ID карточек " + BaseCardIdText);
                if (IdStrideText.Length > 0) parts.Add("шаг ID " + IdStrideText);
                return parts.Count == 0 ? "как в общих настройках" : "свои: " + string.Join(", ", parts);
            }
        }

        // ================== применение к настройкам генерации ==================
        // Переопределения накладывает сервис (ScadaPouObjectService.EffectiveSettings):
        // модели не зависят от Services, разбор значений — там же, где ApplyGenSetting.

        /// <summary>Проверка значений: что не число и что вне допустимых границ (для статуса
        /// вкладки и предупреждений генерации).</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            string who = "«" + (TemplateName.Length > 0 ? TemplateName : TemplateKey) + "»";
            CheckNumber(problems, who, "марок в POU", InstancesPerPouText, 1, 64);
            CheckNumber(problems, who, "столбцов", InstanceColumnsText, 1, 1000);
            CheckNumber(problems, who, "зазор X", InstanceGapXText, 0, 100000);
            CheckNumber(problems, who, "зазор Y", InstanceGapYText, 0, 100000);
            CheckNumber(problems, who, "ширина страницы", PouWidthText, 0, 100000);
            CheckNumber(problems, who, "высота страницы", PouHeightText, 0, 100000);
            CheckNumber(problems, who, "POU в файле", PouPerFileText, 0, 100000);
            CheckNumber(problems, who, "ID POU", BasePouIdText, 0, long.MaxValue);
            CheckNumber(problems, who, "POUNum", BasePouNumText, 0, 1000000);
            CheckNumber(problems, who, "ID элементов", BaseT11IdText, 0, long.MaxValue);
            CheckNumber(problems, who, "ID карточек", BaseCardIdText, 0, long.MaxValue);
            CheckNumber(problems, who, "шаг ID", IdStrideText, 1, 100000000);
            if (InstanceLayoutText.Length > 0 &&
                ScadaInstanceLayout.All.All(l => !string.Equals(l, InstanceLayoutText,
                    StringComparison.OrdinalIgnoreCase)))
                problems.Add(who + ": раскладка «" + InstanceLayoutText + "» неизвестна — будет «Вертикально»");
            foreach (var pair in new[]
                     {
                         ("страница под раскладку", AutoGrowPageText),
                         ("подписи", IncludeLabelsText),
                         ("подписи из-под блоков в блок", CoveredLabelsInBlockText),
                         ("…и в блоки с карточкой", CoveredLabelsInCardBlocksText),
                         ("не выводить перекрытые подписи", DropCoveredLabelsText)
                     })
                if (pair.Item2.Length > 0 && !IsBool(pair.Item2))
                    problems.Add(who + ": «" + pair.Item1 + "» = «" + pair.Item2 + "» — ожидается 1/0");
            if (MarkaCount > 0 && EffectiveInstancesPerPou > MarkaCount)
                problems.Add(who + ": марок в POU " + EffectiveInstancesPerPou + " > марок шаблона " +
                             MarkaCount + " — часть экземпляров будет пустой");
            return problems;
        }

        private static void CheckNumber(List<string> problems, string who, string field, string text,
            long min, long max)
        {
            if (text.Length == 0) return;
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
            {
                problems.Add(who + ": " + field + " = «" + text + "» — не число");
                return;
            }
            if (value < min || value > max)
                problems.Add(who + ": " + field + " = " + value + " — допустимо " + min + "…" + max);
        }

        private static int PouCountOf(int entryCount, int perPou)
        {
            int per = Math.Max(1, perPou);
            return entryCount <= 0 ? 0 : (entryCount + per - 1) / per;
        }

        private static string YesNo(string text) =>
            IsBool(text) ? (ParseBool(text, true) ? "да" : "нет") : text;

        private static bool IsBool(string? text)
        {
            string v = (text ?? "").Trim();
            return v == "0" || v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "да", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "нет", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ParseBool(string? text, bool fallback)
        {
            string v = (text ?? "").Trim();
            if (v.Length == 0) return fallback;
            if (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "да", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "нет", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static long ParseLong(string? text, long fallback) =>
            long.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out long value)
                ? value
                : fallback;

        public override string ToString() => Display;
    }
}
