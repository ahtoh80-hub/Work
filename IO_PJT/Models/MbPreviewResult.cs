using System;
using System.Collections.Generic;
using System.Linq;

namespace IO_PJT.Models
{
    /// <summary>F137: что показать в окне предпросмотра POU для строки превью
    /// (таблица пакетов или таблица data-привязок).</summary>
    public enum MbPreviewKind
    {
        /// <summary>Мастер-блок пакета — ровно то, что уходит в файл BufScadaPOUS
        /// (WriteProtocolSplit → PousXml: Typno-шаблон F123 / протокол F125, входы плана).</summary>
        Master,

        /// <summary>data-цепочки (WriteMulti): всего пакета либо одной привязки —
        /// ровно то, что уходит в файл(ы) data-объектов.</summary>
        Data,

        /// <summary>Мастер-блок + data-цепочки одним документом (MergeSplitResults) —
        /// «что будет в проекте SCADA, если импортировать оба файла».</summary>
        Both
    }

    /// <summary>F137: результат предпросмотра POU, сгенерированного по строке превью.
    /// Ничего не пишется в БД и файлы: XML пересчитывается на каждый клик по текущим
    /// шаблонам (БД), правилам «Typno → шаблон» и строке плана — «второго источника
    /// правды» нет, устаревшего снимка быть не может.</summary>
    public sealed class MbPreviewResult
    {
        public MbPreviewKind Kind { get; init; }

        /// <summary>Заголовок окна («Предпросмотр POU — …»): пакет/привязка + шаблон.</summary>
        public string Title { get; init; } = "";

        /// <summary>Готовый XML для TemplatePouPreviewWindow (мастер-блок и/или data-цепочки).</summary>
        public string Xml { get; init; } = "";

        /// <summary>Строка «что показано»: пакет/привязка, шаблон, счётчики, оговорка об ID.</summary>
        public string Summary { get; init; } = "";

        /// <summary>Причина отказа (нет плана/шаблона, ошибка генерации) — пусто при успехе.</summary>
        public string Error { get; init; } = "";

        /// <summary>Предупреждения генерации (F33/F84/F135/F18/F105) — для красной панели окна.</summary>
        public List<string> Warnings { get; } = new();

        public bool Ok => Error.Length == 0 && Xml.Length > 0;

        public void AddWarnings(IEnumerable<string>? warnings)
        {
            if (warnings == null) return;
            foreach (var w in warnings)
                if (!string.IsNullOrWhiteSpace(w) && !Warnings.Contains(w))
                    Warnings.Add(w);
        }

        public static MbPreviewResult Fail(MbPreviewKind kind, string title, string error) =>
            new() { Kind = kind, Title = title, Error = string.IsNullOrWhiteSpace(error) ? "неизвестная ошибка" : error };

        /// <summary>F137: подпись вида предпросмотра для заголовка/журнала.</summary>
        public static string KindLabel(MbPreviewKind kind) => kind switch
        {
            MbPreviewKind.Master => "мастер-блок",
            MbPreviewKind.Data => "data-цепочки",
            _ => "мастер-блок + data-цепочки"
        };
    }
}
