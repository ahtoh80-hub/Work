using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 41. F143: привязка карточек мастеров при склейке проходов ============

        /// <summary>F143: регресс бага «блок .DataIn/.DataOut привязан к карточке ЧУЖОГО
        /// объекта». Сценарий: одна пара (Controller, Station), два Typno с РАЗНЫМИ
        /// мастер-шаблонами (две группы проходов Write + MergeSplitResults) и BaseCardId выше
        /// шаблонных cardId (как у второго контроллера в реальном проекте). Раньше
        /// ShiftSettingsForSecondPass читал cardId через MaxIntAttr(Block/@cardId) — атрибута нет
        /// (cardId в Params) → 0 → второй проход начинал счётчик с того же значения, merge
        /// перенумеровывал карточки, а MasterMeta оставался старым.</summary>
        private static void Test41_F143CardBinding()
        {
            Log("=== Тест 41: F143 — карточки мастеров в склейке проходов ===");
            // два РАЗНЫХ тела шаблона с ОДИНАКОВЫМИ cardId (761010..761015):
            // тела различаются → два прохода Write, как TCP- и RESERVE-шаблоны проекта
            string bodyA = MasterTemplateXml().Replace("SLAVEID", "MASTER_A");
            string bodyB = MasterTemplateXml().Replace("SLAVEID", "MASTER_B");

            MbPacketPlan Pkt(int no, string master, string typno, string tag, byte ip4, byte slave)
            {
                var p = new MbPacketPlan
                {
                    No = no, MasterName = master, Controller = "C1", Station = "S1",
                    Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = ip4, Port = 502,
                    SlaveId = slave, FuncCode = 3, Address = 0, Count = 1, TimeoutMs = 150
                };
                p.Bindings.Add(new MbBinding
                {
                    Tag = tag, Address = 0, Offset = 0, BlockName = master,
                    DataType = "INT", Typno = typno
                });
                return p;
            }

            var pA = Pkt(1, "_MB_A_MAIN", "T_A", "TAG_A", 10, 7);
            var pB = Pkt(2, "_MB_B_MAIN", "T_B", "TAG_B", 11, 8);
            // BaseCardId выше шаблонных cardId — именно это и провоцировало конфликт ID
            var settings = new ScadaMbGenSettings { BaseCardId = 900000, BaseT11Id = 900000 };
            var packetMap = new Dictionary<MbPacketPlan, string> { [pA] = bodyA, [pB] = bodyB };
            var svc = new ScadaTemplateXmlService();
            var gen = svc.WriteProtocolSplit(new[] { pA, pB }, null, bodyA, null, settings,
                templateByPacket: packetMap);

            Check(gen.MasterMeta.Count >= 2,
                $"F143: метаданные мастеров обеих групп — {gen.MasterMeta.Count} записи");

            // 1) MasterMeta обязан совпадать с карточками блоков мастера в PousXml
            var metaMismatch = gen.MasterMeta
                .Where(kv => MasterCardInXml(gen.PousXml, kv.Key) != kv.Value.CardId)
                .Select(kv => $"{kv.Key}: метаданные {kv.Value.CardId}, " +
                              $"в документе {MasterCardInXml(gen.PousXml, kv.Key)}")
                .ToList();
            foreach (var m in metaMismatch) Log("F143 mismatch: " + m);
            Check(metaMismatch.Count == 0,
                "F143: MasterMeta совпадает с карточками мастеров в PousXml (нет «отставших» ID)");

            // 2) карточки мастеров групп не пересекаются (merge перенумеровал вторую группу честно)
            if (!gen.MasterMeta.TryGetValue("_MB_A_MAIN", out var metaA) ||
                !gen.MasterMeta.TryGetValue("_MB_B_MAIN", out var metaB))
            {
                Check(false, "F143: в метаданных есть оба мастера (_MB_A_MAIN и _MB_B_MAIN)");
                return;
            }
            Check(metaA.CardId != metaB.CardId,
                $"F143: карточки мастеров групп различаются ({metaA.CardId} ≠ {metaB.CardId})");

            // 3) аудит склеенного PousXml — без ошибок привязки
            var auditPous = ScadaCardAuditService.Audit(("pous", gen.PousXml));
            foreach (var e in auditPous.Errors.Take(5)) Log("F143 audit: " + e);
            Check(auditPous.Ok, "F143: аудит PousXml — 0 ошибок привязки карточек");

            // 4) data-документ пакета B: блок .DataOut[0] — карточка своего мастера
            var outSvc = new ScadaDataOutXmlService();
            var tpl = BitDataTemplateXml();
            var typnoMapB = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>
            {
                ["T_B"] = new List<(string, string, string)> { ("DT", "", "") }
            };
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["DT"] = tpl };
            var wB = new List<string>();
            string dataB = outSvc.WriteMulti(new[] { pB }, tpl, gen.MasterMeta, settings, wB,
                typnoMapB, named, null, null, "", null, null);
            var auditB = ScadaCardAuditService.Audit(("dataB", dataB));
            foreach (var e in auditB.Errors.Take(5)) Log("F143 audit B: " + e);
            Check(auditB.Ok, "F143: аудит data-файла пакета B — 0 ошибок привязки карточек");
            Check(auditB.Cards == auditB.UsedCards,
                $"F143: в ISACARDSINFO только используемые карточки ({auditB.UsedCards} из {auditB.Cards})");

            int cardOfSourceB = CardOfBlock(dataB, "_MB_B_MAIN.DataOut[0]");
            Check(cardOfSourceB > 0 && cardOfSourceB == metaB.CardId,
                $"F143: .DataOut[0] пакета B привязан к карточке своего мастера ({cardOfSourceB})");
            Check(CardInfo(dataB, cardOfSourceB) == "_MB_B_MAIN",
                $"F143: rec карточки .DataOut[0] — «_MB_B_MAIN» (факт: «{CardInfo(dataB, cardOfSourceB)}»)");

            // 5) регресс: BaseCardId НИЖЕ шаблонных cardId (исторические настройки)
            var genOld = svc.WriteProtocolSplit(new[] { pA, pB }, null, bodyA, null,
                new ScadaMbGenSettings(), templateByPacket: packetMap);
            var auditOld = ScadaCardAuditService.Audit(("pous_old", genOld.PousXml));
            foreach (var e in auditOld.Errors.Take(5)) Log("F143 audit old: " + e);
            Check(auditOld.Ok, "F143: старые настройки (BaseCardId 500000) — привязка корректна");
            Check(genOld.MasterMeta.All(kv =>
                    MasterCardInXml(genOld.PousXml, kv.Key) == kv.Value.CardId),
                "F143: старые настройки — MasterMeta совпадает с PousXml");

            // 6) предупреждение, когда мастера нет в метаданных (cardId шаблонный — не молча)
            var wEmpty = new List<string>();
            outSvc.WriteMulti(new[] { pB }, tpl,
                new Dictionary<string, (int CardId, string Iv)>(), settings, wEmpty,
                typnoMapB, named, null, null, "", null, null);
            Check(wEmpty.Any(w => w.StartsWith("F143")),
                "F143: без метаданных мастера — предупреждение (cardId шаблонный, не молча)");

            // 7) регресс разметки: правка XAML окна F13 потеряла открывающий тег CheckBox —
            // «осиротевшие» атрибуты давали исключение UIElementCollection при открытии окна
            string viewsDir = @"IO_PJT\Views";
            if (!Directory.Exists(viewsDir)) viewsDir = @"..\IO_PJT\Views";
            var xamlFiles = Directory.Exists(viewsDir)
                ? Directory.GetFiles(viewsDir, "*.xaml") : Array.Empty<string>();
            var badXaml = new List<string>();
            foreach (var file in xamlFiles)
            {
                try { XDocument.Parse(File.ReadAllText(file)); }
                catch (System.Xml.XmlException ex)
                {
                    badXaml.Add($"{Path.GetFileName(file)}: {ex.Message}");
                }
            }
            foreach (var b in badXaml) Log("F143 XAML: " + b);
            Check(xamlFiles.Length > 0 && badXaml.Count == 0,
                $"F143: разметка окон — корректный XML ({xamlFiles.Length} файлов .xaml)");

            string f13Path = Path.Combine(viewsDir, "ScadaModbusBlocksWindow.xaml");
            string f13Text = File.Exists(f13Path) ? File.ReadAllText(f13Path) : "";
            Check(f13Text.Contains("CardAuditCommand") &&
                  f13Text.Contains("<CheckBox Content=\"Файлами: контроллер/станция/Typno\""),
                "F143: окно F13 — кнопка «Проверить привязку карточек…» и галочка «Файлами: …» на месте");
        }

        /// <summary>F143: cardId блока мастера (Info строго равен имени мастера) в документе.</summary>
        private static int MasterCardInXml(string xml, string masterName)
        {
            var doc = XDocument.Parse(xml);
            var b = doc.Descendants("Block")
                .FirstOrDefault(x => string.Equals(((string?)x.Attribute("Info") ?? "").Trim(),
                    masterName, StringComparison.OrdinalIgnoreCase));
            return int.TryParse((string?)b?.Element("Params")?.Attribute("cardId"), out int c) ? c : 0;
        }

        /// <summary>F143: cardId блока по точному Info.</summary>
        private static int CardOfBlock(string xml, string info)
        {
            var doc = XDocument.Parse(xml);
            var b = doc.Descendants("Block")
                .FirstOrDefault(x => string.Equals(((string?)x.Attribute("Info") ?? "").Trim(),
                    info, StringComparison.OrdinalIgnoreCase));
            return int.TryParse((string?)b?.Element("Params")?.Attribute("cardId"), out int c) ? c : 0;
        }

        /// <summary>F143: Info карточки ISACARDSINFO по ID ("" — карточки нет).</summary>
        private static string CardInfo(string xml, int cardId)
        {
            var doc = XDocument.Parse(xml);
            var rec = doc.Descendants("rec")
                .FirstOrDefault(r => ((string?)r.Attribute("ID")) == cardId.ToString());
            return ((string?)rec?.Attribute("Info") ?? "").Trim();
        }
    }
}

