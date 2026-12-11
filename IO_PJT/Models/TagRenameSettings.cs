using System;
using System.Globalization;

namespace IO_PJT.Models
{
    /// <summary>
    /// F147: настройки сопоставления переименованных тегов при импорте («удалённый ↔ добавленный»
    /// сигнал). Хранятся в APP_SETTINGS по ключу TagRename:{профиль} и едут вместе с базой:
    /// Percent — порог совпадения в процентах; не задан (null/0) — импорт не применяет пары
    /// автоматически, а открывает окно анализа (ручной выбор пар).
    /// Margin — насколько лучшая пара должна опережать следующую, чтобы считаться однозначной
    /// (защита от «50/50»); MinFields — минимум сравнимых полей (бедный файл не даёт пар).
    /// </summary>
    public sealed class TagRenameSettings
    {
        /// <summary>Префикс формата хранения: отличает «не настроено» от значений и позволяет
        /// менять формат в будущем (как у AuditFieldSet).</summary>
        public const string SerializationPrefix = "v1:";

        /// <summary>Сопоставлять переименования при импорте (галочка окна импорта).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Порог совпадения, %: задан — пары применяются автоматически; null/0 — окно анализа.</summary>
        public int? Percent { get; set; }

        /// <summary>Отрыв от следующего кандидата (пункты %), при котором пара однозначна.</summary>
        public int Margin { get; set; } = 10;

        /// <summary>Минимум сравнимых (заполненных) полей: меньше — данных недостаточно для пары.</summary>
        public int MinFields { get; set; } = 3;

        /// <summary>Пары применяются автоматически (порог задан) — окно анализа не открывается.</summary>
        public bool AutoApply => Enabled && Percent.HasValue && Percent.Value > 0;

        /// <summary>Ключ настройки профиля импорта (IO_LIST / MODBUS_MAP).</summary>
        public static string Key(string profile) => "TagRename:" + (profile ?? "").Trim();

        /// <summary>«порог 90 %; запас 10; полей ≥ 3» — для окна импорта и журнала.</summary>
        public string Summary
        {
            get
            {
                string percent = AutoApply ? $"порог {Percent!.Value} %" : "порог не задан (окно анализа)";
                return $"{percent}; однозначность — отрыв {Margin} п.п.; полей ≥ {MinFields}";
            }
        }

        /// <summary>Сериализация для APP_SETTINGS: «v1:enabled=1;percent=90;margin=10;minfields=3».</summary>
        public string Serialize()
        {
            string percent = Percent.HasValue && Percent.Value > 0
                ? Percent.Value.ToString(CultureInfo.InvariantCulture) : "";
            return SerializationPrefix +
                   $"enabled={(Enabled ? 1 : 0)};percent={percent};margin={Margin};minfields={MinFields}";
        }

        /// <summary>Разбор значения APP_SETTINGS. null/пусто/чужой формат → настройки по умолчанию
        /// (сопоставление включено, порога нет — окно анализа).</summary>
        public static TagRenameSettings Parse(string? raw)
        {
            var s = new TagRenameSettings();
            if (string.IsNullOrWhiteSpace(raw)) return s;
            string text = raw.Trim();
            if (!text.StartsWith(SerializationPrefix, StringComparison.OrdinalIgnoreCase)) return s;
            foreach (var part in text.Substring(SerializationPrefix.Length)
                         .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string name = part.Substring(0, eq).Trim();
                string value = part.Substring(eq + 1).Trim();
                switch (name.ToLowerInvariant())
                {
                    case "enabled":
                        s.Enabled = value != "0";
                        break;
                    case "percent":
                        s.Percent = ParsePercent(value);
                        break;
                    case "margin":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                            s.Margin = Math.Max(0, Math.Min(50, m));
                        break;
                    case "minfields":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f))
                            s.MinFields = Math.Max(1, Math.Min(50, f));
                        break;
                }
            }
            return s;
        }

        /// <summary>Порог из текста окна импорта: пусто/не число/≤0 → null (окно анализа);
        /// больше 100 → 100.</summary>
        public static int? ParsePercent(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.Trim().Replace("%", "").Trim();
            if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) return null;
            if (p <= 0) return null;
            return Math.Min(100, p);
        }

        /// <summary>Копия настроек (окно импорта не должно менять сохранённый объект).</summary>
        public TagRenameSettings Clone() => new()
        {
            Enabled = Enabled,
            Percent = Percent,
            Margin = Margin,
            MinFields = MinFields
        };
    }
}
