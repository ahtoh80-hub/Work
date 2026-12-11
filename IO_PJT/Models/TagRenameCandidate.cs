using System;
using System.Collections.Generic;

namespace IO_PJT.Models
{
    /// <summary>F147: отличие одного поля внутри пары «удалённый → добавленный» (для окна анализа:
    /// «Поле | Было (старый) | Стало (новый) | Совпало»).</summary>
    public sealed class TagRenameFieldDiff
    {
        /// <summary>Колонка таблицы (поле строки).</summary>
        public string Column { get; init; } = string.Empty;

        /// <summary>Значение удалённой (старой) строки.</summary>
        public string? OldValue { get; init; }

        /// <summary>Значение добавленной (новой) строки.</summary>
        public string? NewValue { get; init; }

        /// <summary>true — значения совпали после нормализации.</summary>
        public bool Matched { get; init; }

        /// <summary>Знак для окна анализа: «✓» совпало, «≠» отличается.</summary>
        public string Mark => Matched ? "✓" : "≠";

        public string OldText => string.IsNullOrWhiteSpace(OldValue) ? "(пусто)" : OldValue!;
        public string NewText => string.IsNullOrWhiteSpace(NewValue) ? "(пусто)" : NewValue!;
    }

    /// <summary>
    /// F147: кандидат на переименование тега — пара «удалённый сигнал (из IO_LIST_DEL) ↔
    /// добавленный сигнал (вставленный этим импортом)» с процентом совпадения связанных полей.
    /// Решение о применении: автоматически (порог задан в настройках) либо вручную в окне анализа.
    /// Склейка (F147): старая строка возвращается с новым тегом и полями новой, ID сохраняется.
    /// </summary>
    public sealed class TagRenameCandidate
    {
        /// <summary>Тег удалённой (старой) строки.</summary>
        public string OldTag { get; init; } = string.Empty;

        /// <summary>Тег добавленной (новой) строки — новое имя сигнала.</summary>
        public string NewTag { get; init; } = string.Empty;

        /// <summary>ID записи архива IO_LIST_DEL (строку возвращаем при применении).</summary>
        public long DeletedRowId { get; init; }

        /// <summary>ID записи архива, из которой вернётся старая строка (совпадает с DeletedRowId;
        /// исходный ID строки хранится в SRC_ID архива и восстанавливается при склейке).</summary>
        public long OldId { get; init; }

        /// <summary>ID добавленной строки в таблице данных (её удаляет склейка).</summary>
        public long NewId { get; init; }

        /// <summary>Процент совпадения связанных полей (0..100).</summary>
        public int Percent { get; init; }

        /// <summary>Совпало полей.</summary>
        public int MatchedFields { get; init; }

        /// <summary>Сравнено полей (заполненных хотя бы с одной стороны).</summary>
        public int ComparedFields { get; init; }

        /// <summary>Похожесть самих тегов (0..100, Левенштейн) — вспомогательная колонка окна.</summary>
        public int TagSimilarity { get; init; }

        /// <summary>Пара неоднозначна: отрыв от следующего кандидата меньше Margin — авторежим её
        /// не применяет (решение принимает человек в окне анализа).</summary>
        public bool IsAmbiguous { get; set; }

        /// <summary>Причина невозможности применения (например, тег занят другой строкой).</summary>
        public string? Conflict { get; set; }

        /// <summary>Система сигнала (System) — для окна и группировки.</summary>
        public string? System { get; init; }

        /// <summary>Документ нового файла (для аудита: откуда пришёл сигнал).</summary>
        public string? NewFileName { get; init; }

        /// <summary>Вкладка нового файла.</summary>
        public string? NewSheet { get; init; }

        /// <summary>Документ старой строки (по нему пара ищется в архиве).</summary>
        public string? OldFileName { get; init; }

        /// <summary>Отличия по полям (заполненные с обеих сторон или с одной — для окна анализа).</summary>
        public List<TagRenameFieldDiff> Diffs { get; init; } = new();

        /// <summary>Старая строка (полная) — используется сервисом склейки.</summary>
        public IoPoint? OldPoint { get; init; }

        /// <summary>Новая строка (полная) — источник значений полей при склейке.</summary>
        public IoPoint? NewPoint { get; init; }

        /// <summary>Пару можно применить (нет конфликта).</summary>
        public bool CanApply => Conflict == null;

        /// <summary>Пара применяется автоматически при заданном пороге: процент ниже порога или
        /// спорность — только в окно анализа.</summary>
        public bool IsAutoApplicable(int percent, int margin) =>
            CanApply && Percent >= percent && !IsAmbiguous;

        public string PercentText => $"{Percent} %";

        public string FieldsText => $"{MatchedFields}/{ComparedFields}";

        public string DiffCountText => $"{Diffs.FindAll(d => !d.Matched).Count} отл.";

        /// <summary>Флаги для окна анализа: «спорная», «конфликт», «мало полей».</summary>
        public string FlagText
        {
            get
            {
                var flags = new List<string>();
                if (Conflict != null) flags.Add("конфликт");
                if (IsAmbiguous) flags.Add("спорная");
                if (ComparedFields < 3) flags.Add("мало полей");
                return string.Join(", ", flags);
            }
        }

        /// <summary>Компактная пара для применения (без тяжёлых списков отличий).</summary>
        public TagRenamePair ToPair() => new()
        {
            OldTag = OldTag,
            NewTag = NewTag,
            DeletedRowId = DeletedRowId,
            OldId = OldId,
            NewId = NewId,
            Percent = Percent,
            NewFileName = NewFileName,
            NewSheet = NewSheet,
            System = System
        };

        public override string ToString() => $"{OldTag} → {NewTag} ({Percent} %, {FieldsText})";
    }

    /// <summary>F147: пара для сервиса склейки (минимум данных: теги/ID/процент).</summary>
    public sealed class TagRenamePair
    {
        /// <summary>Старый тег (строка в архиве IO_LIST_DEL).</summary>
        public string OldTag { get; init; } = string.Empty;

        /// <summary>Новый тег (вставленная строка в таблице данных).</summary>
        public string NewTag { get; init; } = string.Empty;

        /// <summary>ID записи архива IO_LIST_DEL.</summary>
        public long DeletedRowId { get; init; }

        /// <summary>ID записи архива (совпадает с DeletedRowId; исходный ID строки — в SRC_ID).</summary>
        public long OldId { get; init; }

        /// <summary>ID добавленной строки (её удаляет склейка).</summary>
        public long NewId { get; init; }

        /// <summary>Процент совпадения (в аудит).</summary>
        public int Percent { get; init; }

        public string? NewFileName { get; init; }
        public string? NewSheet { get; init; }
        public string? System { get; init; }

        public override string ToString() => $"{OldTag} → {NewTag} ({Percent} %)";
    }

    /// <summary>F147: результат склейки пар «переименованный тег» (для отчёта импорта/окна).</summary>
    public sealed class TagRenameApplyResult
    {
        /// <summary>Склеено пар (строка восстановлена с новым тегом и полями новой).</summary>
        public int Applied { get; set; }

        /// <summary>Пропущено пар (строки уже нет, тег занят, конфликт).</summary>
        public int Skipped { get; set; }

        /// <summary>Ошибок применения (исключение по паре).</summary>
        public int Failed { get; set; }

        /// <summary>Новые теги применённых пар.</summary>
        public List<string> Tags { get; } = new();

        /// <summary>Пояснения по пропущенным/сбойным парам: (тег, причина).</summary>
        public List<(string Tag, string Reason)> Details { get; } = new();

        /// <summary>Текст для журнала/отчёта.</summary>
        public string Summary => Skipped == 0 && Failed == 0
            ? $"переименовано тегов: {Applied}"
            : $"переименовано тегов: {Applied}; пропущено: {Skipped}; ошибок: {Failed}";
    }
}

