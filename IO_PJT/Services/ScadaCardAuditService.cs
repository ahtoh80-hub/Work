using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace IO_PJT.Services;

/// <summary>F143: итог проверки привязки карточек в сформированном XML SCADA
/// (ISACARDSINFO ⇄ Block/Params/@cardId).</summary>
public sealed class CardAuditReport
{
    /// <summary>Сколько документов проверено.</summary>
    public int Files { get; internal set; }
    /// <summary>Сколько блоков с карточкой проверено.</summary>
    public int Blocks { get; internal set; }
    /// <summary>Сколько карточек объявлено в ISACARDSINFO.</summary>
    public int Cards { get; internal set; }
    /// <summary>Сколько карточек используется хотя бы одним блоком.</summary>
    public int UsedCards { get; internal set; }
    /// <summary>Ошибки привязки (блок ссылается на чужую/несуществующую карточку).</summary>
    public List<string> Errors { get; } = new();
    /// <summary>Замечания (неиспользуемые карточки, карточка на разные объекты).</summary>
    public List<string> Warnings { get; } = new();
    /// <summary>true — ошибок привязки нет.</summary>
    public bool Ok => Errors.Count == 0;

    /// <summary>F143: однострочная сводка для статуса/журнала.</summary>
    public string Summary =>
        $"F143: проверено файлов {Files}, блоков {Blocks}, карточек {Cards} " +
        $"(используется {UsedCards}): ошибок {Errors.Count}, замечаний {Warnings.Count}";
}

/// <summary>F143: проверка привязки карточек Modbus-блоков и data-объектов SCADA.
/// Причина появления: MergeSplitResults перенумеровывал cardId второго документа, а
/// метаданные мастеров (MasterMeta) оставались старыми — блоки .DataIn/.DataOut ссылались
/// на карточку ЧУЖОГО объекта (например, AIR32 вместо AOR32). Проверки:
/// 1) у каждого блока с cardId есть rec в ISACARDSINFO;
/// 2) Info карточки = база имени блока (CardBaseName, F109) — иначе карточка чужая;
/// 3) дубли rec/@ID;
/// 4) карточки, не используемые ни одним блоком (замечание);
/// 5) одна карточка на блоки разных объектов (замечание).</summary>
public static class ScadaCardAuditService
{
    /// <summary>F143: проверка одного документа (xml + подпись для сообщений).</summary>
    public static CardAuditReport Audit(params (string Label, string Xml)[] docs)
        => Audit((IEnumerable<(string Label, string Xml)>)docs);

    /// <summary>F143: проверка набора документов в памяти (PousXml/data-файлы).</summary>
    public static CardAuditReport Audit(IEnumerable<(string Label, string Xml)> docs)
    {
        var report = new CardAuditReport();
        foreach (var (label, xml) in docs)
        {
            if (string.IsNullOrWhiteSpace(xml)) continue;
            XElement? root;
            try { root = XDocument.Parse(xml).Root; }
            catch (System.Xml.XmlException ex)
            {
                report.Errors.Add($"{label}: XML не разобран — {ex.Message}");
                continue;
            }
            if (root == null) continue;
            report.Files++;
            AuditRoot(root, label, report);
        }
        return report;
    }

    /// <summary>F143: проверка файлов на диске (ошибки чтения — в ошибки отчёта).</summary>
    public static CardAuditReport AuditFiles(IEnumerable<string> paths)
    {
        var report = new CardAuditReport();
        foreach (var path in paths)
        {
            string xml;
            try { xml = File.ReadAllText(path); }
            catch (Exception ex)
            {
                report.Errors.Add($"{Path.GetFileName(path)}: файл не прочитан — {ex.Message}");
                continue;
            }
            var one = Audit((Path.GetFileName(path), xml));
            report.Files += one.Files;
            report.Blocks += one.Blocks;
            report.Cards += one.Cards;
            report.UsedCards += one.UsedCards;
            report.Errors.AddRange(one.Errors);
            report.Warnings.AddRange(one.Warnings);
        }
        return report;
    }

    /// <summary>F143: карточка соответствует блоку, если её Info равна базе имени блока,
    /// либо блок — член объекта этой карточки (F109: мастер и его .Busy/.Error делят одну
    /// карточку), либо Info блока получила суффикс уникализации «_2»/«_3» при склейке
    /// проходов (F22/F76: карточка при этом остаётся базовой). Иначе карточка чужая.</summary>
    private static bool CardMatchesBlock(string cardInfo, string expectBlockBase)
    {
        if (string.Equals(cardInfo, expectBlockBase, StringComparison.OrdinalIgnoreCase)) return true;
        if (cardInfo.Length == 0) return false;
        if (expectBlockBase.StartsWith(cardInfo + ".", StringComparison.OrdinalIgnoreCase)) return true;
        if (!expectBlockBase.StartsWith(cardInfo + "_", StringComparison.OrdinalIgnoreCase)) return false;
        // «_2», «_3»… — суффикс уникализации имени блока (Info), карточка базовая
        string tail = expectBlockBase.Substring(cardInfo.Length + 1);
        return tail.Length > 0 && tail.All(char.IsDigit);
    }

    /// <summary>F143: проверка одного уже разобранного документа.</summary>
    private static void AuditRoot(XElement root, string label, CardAuditReport report)
    {
        // карточки файла: ID → Info (повтор ID — ошибка)
        var cards = new Dictionary<int, string>();
        var dupIds = new HashSet<int>();
        var cardsEl = root.Element("ISACARDSINFO");
        if (cardsEl != null)
        {
            foreach (var rec in cardsEl.Elements("rec"))
            {
                if (!int.TryParse((string?)rec.Attribute("ID"), out int id) || id <= 0) continue;
                string info = ((string?)rec.Attribute("Info") ?? "").Trim();
                report.Cards++;
                if (cards.ContainsKey(id)) dupIds.Add(id);
                else cards[id] = info;
            }
        }

        // блоки → используемые карточки и ожидаемые имена объектов
        var used = new Dictionary<int, HashSet<string>>();
        foreach (var b in root.Descendants("Block"))
        {
            var pr = b.Element("Params");
            if (pr == null || !int.TryParse((string?)pr.Attribute("cardId"), out int cid) || cid <= 0)
                continue;
            report.Blocks++;
            string info = ((string?)b.Attribute("Info") ?? "").Trim();
            if (info.Length == 0) continue;
            string t11Text = ((string?)pr.Attribute("T11Text") ?? "").Trim();
            string expect = ScadaTemplateXmlService.CardBaseName(info, t11Text);
            if (!used.TryGetValue(cid, out var names))
                used[cid] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (expect.Length > 0) names.Add(expect);

            if (!cards.TryGetValue(cid, out string? cardInfo))
            {
                report.Errors.Add($"{label}: блок «{info}» — карточка {cid} отсутствует в ISACARDSINFO");
                continue;
            }
            if (expect.Length > 0 && !CardMatchesBlock(cardInfo, expect))
                report.Errors.Add($"{label}: блок «{info}» привязан к карточке {cid} " +
                                  $"«{cardInfo}», ожидалась «{expect}»");
        }

        report.UsedCards += used.Count;
        foreach (var id in dupIds.OrderBy(x => x))
            report.Errors.Add($"{label}: карточка {id} объявлена в ISACARDSINFO более одного раза");

        // неиспользуемые карточки — замечание (лишняя переменная POU при импорте SCADA)
        var unused = cards.Keys.Where(id => !used.ContainsKey(id)).OrderBy(x => x).ToList();
        if (unused.Count > 0)
            report.Warnings.Add($"{label}: карточек без блоков — {unused.Count} " +
                $"({string.Join(", ", unused.Take(12))}{(unused.Count > 12 ? "…" : "")})");

        // карточка на блоки разных объектов — замечание (мастер и его члены — норма)
        foreach (var kv in used.OrderBy(x => x.Key))
            if (kv.Value.Count > 1)
                report.Warnings.Add($"{label}: карточка {kv.Key} используется блоками " +
                    $"разных объектов: {string.Join(" / ", kv.Value.OrderBy(x => x))}");
    }
}

