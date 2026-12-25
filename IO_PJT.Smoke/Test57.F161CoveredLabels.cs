using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 57. F161: текст перекрытой подписи — только в безопасный блок =====

        /// <summary>F161: легенда, лежащая внутри блока FBD, в POU не видна (слой FBD рисуется
        /// поверх графики), поэтому F156.2 писала её текст в <c>Params/@T11Text</c> блока. Но в
        /// SCADA тег карточки = <c>UPPER(card.Info) + T11Text</c> (F109), т.е. для блока С КАРТОЧКОЙ
        /// (FCOM16 DVG0033) это меняло имя тега. F161: по умолчанию такие блоки не трогаются,
        /// перенос включается настройкой <c>Pou.CoveredLabelsInCardBlocks</c> (после проверки
        /// импорта), а невидимую подпись можно не выводить вовсе (<c>Pou.DropCoveredLabels</c>).
        /// Проверяется правило <see cref="ScadaPouFileBuilder.CoveredLabelAction"/>, сборка на
        /// реальном шаблоне библиотеки (блок без карточки / с карточкой / отказ) и документация.</summary>
        private static void Test57_F161CoveredLabels()
        {
            Log("=== Тест 57: F161 — текст перекрытой подписи только в безопасный блок ===");
            RuleChecks57();
            RealTemplateChecks57();
            RealLibraryChecks57();
            CardlessBlockChecks57();
            DocsAndVersionChecks57();
        }

        /// <summary>Правило: порядок проверок и текст предупреждений (одна функция на всё).</summary>
        private static void RuleChecks57()
        {
            var def = new ScadaPouGenSettings();
            Check(!def.CoveredLabelsInBlock && !def.CoveredLabelsInCardBlocks && !def.DropCoveredLabels,
                "F161: по умолчанию перенос в блок и «не выводить» выключены (как до 1.74)");
            Check(ScadaPouFileBuilder.CoveredLabelAction(def, false) == ScadaPouCoveredLabelAction.SkippedOption,
                "F161: без «в блок» — текст остаётся в невидимой подписи (SkippedOption)");

            var noLabels = new ScadaPouGenSettings { IncludeLabels = false, CoveredLabelsInBlock = true };
            Check(ScadaPouFileBuilder.CoveredLabelAction(noLabels, false) == ScadaPouCoveredLabelAction.LabelsOff,
                "F161: подписи выключены — решать нечего (LabelsOff)");

            var inBlock = new ScadaPouGenSettings { CoveredLabelsInBlock = true };
            Check(ScadaPouFileBuilder.CoveredLabelAction(inBlock, false) == ScadaPouCoveredLabelAction.InBlock,
                "F161: блок без карточки — текст переносится в T11Text без дополнительных разрешений");
            Check(ScadaPouFileBuilder.CoveredLabelAction(inBlock, true) == ScadaPouCoveredLabelAction.SkippedCard,
                "F161: блок С карточкой — перенос запрещён (её тег = UPPER(Info)+T11Text, F109)");

            var withCard = new ScadaPouGenSettings
            {
                CoveredLabelsInBlock = true, CoveredLabelsInCardBlocks = true
            };
            Check(ScadaPouFileBuilder.CoveredLabelAction(withCard, true) == ScadaPouCoveredLabelAction.InBlock,
                "F161: «…и в блоки с карточкой» разрешает перенос (осознанный риск, проверять импортом)");

            var dropped = new ScadaPouGenSettings
            {
                CoveredLabelsInBlock = true, CoveredLabelsInCardBlocks = true, DropCoveredLabels = true
            };
            Check(ScadaPouFileBuilder.CoveredLabelAction(dropped, false) == ScadaPouCoveredLabelAction.Dropped &&
                  ScadaPouFileBuilder.CoveredLabelAction(dropped, true) == ScadaPouCoveredLabelAction.Dropped,
                "F161: «не выводить перекрытые подписи» сильнее переноса в блок (Dropped)");

            string inBlockName = ScadaPouFileBuilder.CoveredLabelActionName(ScadaPouCoveredLabelAction.InBlock);
            string cardName = ScadaPouFileBuilder.CoveredLabelActionName(ScadaPouCoveredLabelAction.SkippedCard);
            string dropName = ScadaPouFileBuilder.CoveredLabelActionName(ScadaPouCoveredLabelAction.Dropped);
            string optionName = ScadaPouFileBuilder.CoveredLabelActionName(ScadaPouCoveredLabelAction.SkippedOption);
            Check(inBlockName.Contains("T11Text", StringComparison.Ordinal),
                $"F161: предупреждение о переносе называет поле блока («{inBlockName}»)");
            Check(cardName.Contains("карточка", StringComparison.Ordinal) &&
                  cardName.Contains("UPPER(Info)+T11Text", StringComparison.Ordinal),
                $"F161: предупреждение об отказе объясняет причину — тег карточки «{Shorten57(cardName)}»");
            Check(dropName.Contains("не выведена", StringComparison.Ordinal),
                $"F161: предупреждение об отказе вывода («{Shorten57(dropName)}»)");
            Check(optionName.Contains("выключена", StringComparison.Ordinal),
                $"F161: предупреждение о выключенной опции («{Shorten57(optionName)}»)");
        }

        /// <summary>Легенда внутри блока С КАРТОЧКОЙ (синтетический DVG0033 + подпись в FCOM16):
        /// по умолчанию блок не меняется, с разрешением — меняется ТОЛЬКО T11Text
        /// (Info/cardId карточек те же), с «не выводить» — подписи в файле нет.</summary>
        private static void RealTemplateChecks57()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            // подпись-легенда внутри блока FCOM16 (CARDID 533198 — блок С карточкой);
            // в синтетическом каталоге векторный блок нарисован 40×20, поэтому задаём
            // реальный прямоугольник 180×360 из шаблона заказчика
            var fcomPrim = template.Primitives.First(p => p.Id == 2226083);
            fcomPrim.W = 180;
            fcomPrim.H = 360;
            AddPrim51(template, 2226200, "1",
                "[TEXT]=Защита отключить;#;#;#;#;#;#;#;#;#;#;#;#;#;#;#«Управл. МЩУ».\n", 0, 0, "", "",
                x: 680, y: 65, w: 110, h: 315);
            var covered = ScadaPouFileBuilder.CoveredLabels(template);
            var legend = covered.FirstOrDefault(c => c.Text.Contains("Управл. МЩУ", StringComparison.Ordinal));
            Check(legend != null && legend.BlockId == 2226083,
                "F161: легенда внутри блока с карточкой считается перекрытой (синтетический DVG0033)");
            if (legend == null) return;

            var safe = Settings51();
            var plain = Build57(catalog, safe);
            Check(plain.CoveredLabelCount == covered.Count && plain.CoveredTextCount == 0,
                $"F161: без разрешения перекрытых подписей {plain.CoveredLabelCount}, текстов в блок " +
                $"{plain.CoveredTextCount}");
            Check(plain.Warnings.Any(w => w.Contains("перекрыта", StringComparison.Ordinal) &&
                                          w.Contains("выключена", StringComparison.Ordinal)),
                "F161: генерация объясняет, что текст в блок не перенесён (опция выключена)");
            var plainRoot = plain.Files.Count > 0 ? Parse51(plain.Files[0].Xml).Root : null;
            var cardBlocks = plainRoot?.Descendants("Block")
                .Where(b => ((string?)b.Element("Params")?.Attribute("cardId") ?? "0") != "0").ToList() ??
                new List<XElement>();
            Check(cardBlocks.Count > 0 && cardBlocks.All(b =>
                      ((string?)b.Element("Params")?.Attribute("T11Text") ?? "").Length == 0),
                $"F161: у блоков с карточкой ({cardBlocks.Count}) T11Text пуст — тег карточки не меняется");

            // «в блок» включено, но «…и в блоки с карточкой» нет — отказ с объяснением причины
            var onlyBlock = Settings51();
            onlyBlock.CoveredLabelsInBlock = true;
            var guarded = Build57(catalog, onlyBlock);
            var guardedRoot = guarded.Files.Count > 0 ? Parse51(guarded.Files[0].Xml).Root : null;
            string guardedText = (string?)guardedRoot?.Descendants("Block").FirstOrDefault(b =>
                (string?)b.Element("Graphics")?.Attribute("X") == "650" &&
                (string?)b.Element("Graphics")?.Attribute("Y") == "50")?.Element("Params")?.Attribute("T11Text") ?? "";
            Check(guarded.CoveredTextCount == 0 && guardedText.Length == 0 &&
                  guarded.Warnings.Any(w => w.Contains("карточка", StringComparison.Ordinal) &&
                                            w.Contains("UPPER(Info)+T11Text", StringComparison.Ordinal)),
                "F161: без «…и в блоки с карточкой» блок не трогается, причина в предупреждении");

            var allow = Settings51();
            allow.CoveredLabelsInBlock = true;
            allow.CoveredLabelsInCardBlocks = true;
            var risky = Build57(catalog, allow);
            Check(risky.CoveredTextCount == covered.Count,
                $"F161: с разрешением текст перенесён во все блоки ({risky.CoveredTextCount})");
            var riskyRoot = risky.Files.Count > 0 ? Parse51(risky.Files[0].Xml).Root : null;
            var fcom = riskyRoot?.Descendants("Block").FirstOrDefault(b =>
                (string?)b.Element("Graphics")?.Attribute("X") == "650" &&
                (string?)b.Element("Graphics")?.Attribute("Y") == "50");
            string fcomText = (string?)fcom?.Element("Params")?.Attribute("T11Text") ?? "";
            Check(fcomText.Contains("Управл. МЩУ", StringComparison.Ordinal),
                $"F161: легенда FCOM16 в T11Text («{Shorten57(fcomText)}»)");
            Check(BlockSignatures57(plainRoot).SequenceEqual(BlockSignatures57(riskyRoot)),
                "F161: с разрешением меняется только T11Text — Info/cardId/координаты блоков те же");
            Check(CardSignatures57(plainRoot).SequenceEqual(CardSignatures57(riskyRoot)),
                "F161: карточки (ISACARDSINFO) при переносе текста в блок не меняются");

            var drop = Settings51();
            drop.DropCoveredLabels = true;
            var dropped = Build57(catalog, drop);
            Check(dropped.CoveredDroppedCount == covered.Count && dropped.CoveredTextCount == 0,
                $"F161: «не выводить» — подписей отброшено {dropped.CoveredDroppedCount}, текстов в блок " +
                $"{dropped.CoveredTextCount}");
            var dropRoot = dropped.Files.Count > 0 ? Parse51(dropped.Files[0].Xml).Root : null;
            Check(dropRoot != null && !dropRoot.Descendants("OnePrim").Any(p =>
                      (p.Element("PARAMS")?.Value ?? "").Contains("Управл. МЩУ", StringComparison.Ordinal)),
                "F161: при «не выводить» перекрытой подписи в POU нет (GrObj без легенды)");
            Check(plain.PrimCount - dropped.PrimCount == covered.Count &&
                  dropped.Warnings.Any(w => w.Contains("не выведена", StringComparison.Ordinal)),
                $"F161: подписей стало меньше на {plain.PrimCount - dropped.PrimCount} " +
                $"({plain.PrimCount} → {dropped.PrimCount}), причина в предупреждении");
        }

        /// <summary>Реальная библиотека заказчика: легенда входов FCOM16 в DVG0033 и умолчание
        /// 1.74 — блок с карточкой не меняется (тег карточки остаётся проектным).</summary>
        private static void RealLibraryChecks57()
        {
            string file = System.IO.Path.Combine("Work", "_Генерация POU по таблице техн.объектов",
                "Библиотека.xml");
            if (!System.IO.File.Exists(file)) file = System.IO.Path.Combine("..", file);
            if (!System.IO.File.Exists(file))
            {
                Log("F161: Библиотека.xml не найдена — проверка на реальном DVG0033 пропущена");
                return;
            }
            var lib = new ScadaLibraryService().Load(file, computeHash: false);
            var real = lib.FindTypeByName("DVG_v2")?.Templates.FirstOrDefault(t => t.Name == "DVG0033");
            var realCovered = ScadaPouFileBuilder.CoveredLabels(real);
            Check(realCovered.Any(c => c.Text.Contains("Управл. МЩУ", StringComparison.Ordinal)),
                $"F161: в реальном DVG0033 легенда FCOM16 перекрыта блоком (подписей {realCovered.Count})");
            var settings = Settings51();
            settings.ColorStyles = "";
            settings.CoveredLabelsInBlock = true;
            var plan = ScadaPouObjectService.BuildPlan(lib,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(lib, plan, settings);
            var root = output.Files.Count > 0 ? Parse51(output.Files[0].Xml).Root : null;
            var cardBlocks = root?.Descendants("Block")
                .Where(b => ((string?)b.Element("Params")?.Attribute("cardId") ?? "0") != "0").ToList() ??
                new List<XElement>();
            Check(cardBlocks.Count > 0 && output.CoveredTextCount == 0 &&
                  cardBlocks.All(b => ((string?)b.Element("Params")?.Attribute("T11Text") ?? "").Length == 0),
                $"F161: реальный DVG0033 — блоков с карточкой {cardBlocks.Count}, T11Text не изменён " +
                $"(текстов в блок {output.CoveredTextCount})");
        }

        /// <summary>Блок БЕЗ карточки (константа 34) с подписью внутри: текст переносится в T11Text
        /// без отдельного разрешения — именно этот случай F161 считает безопасным.</summary>
        private static void CardlessBlockChecks57()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            AddPrim51(template, 2226300, "34", "[TEXT]=42\n[CI]=0\n[CO]=1", -100, 0, "", "",
                x: 1500, y: 1500, w: 200, h: 100);
            AddPrim51(template, 2226301, "1", "[TEXT]=константа 42\n", 0, 0, "", "",
                x: 1510, y: 1510, w: 180, h: 80);
            var covered = ScadaPouFileBuilder.CoveredLabels(template);
            var target = covered.FirstOrDefault(c => c.BlockId == 2226300);
            Check(target != null && target.Text.Contains("константа 42", StringComparison.Ordinal),
                "F161: подпись внутри блока-константы без карточки считается перекрытой");

            var settings = Settings51();
            settings.CoveredLabelsInBlock = true;
            var output = Build57(catalog, settings);
            var root = output.Files.Count > 0 ? Parse51(output.Files[0].Xml).Root : null;
            var constantBlock = root?.Descendants("Block").FirstOrDefault(b =>
                (string?)b.Element("Graphics")?.Attribute("X") == "1500" &&
                (string?)b.Element("Graphics")?.Attribute("Y") == "1500");
            Check(((string?)constantBlock?.Element("Params")?.Attribute("T11Text") ?? "")
                  .Contains("константа 42", StringComparison.Ordinal),
                "F161: у блока без карточки текст подписи в T11Text перенесён");
            Check(output.Warnings.Any(w => w.Contains("перенесён в блок", StringComparison.Ordinal)),
                "F161: генерация сообщает, что текст перенесён в блок");
        }

        /// <summary>Сборка POU по строке перечня с заданными настройками.</summary>
        private static ScadaPouBuildOutput Build57(ScadaLibraryCatalog catalog, ScadaPouGenSettings settings)
        {
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            return ScadaPouFileBuilder.Build(catalog, plan, settings);
        }

        /// <summary>Подпись блока без T11Text: «X,Y=cardId/Info» (видно, что изменилось только поле
        /// текста, а не карточка/координаты).</summary>
        private static List<string> BlockSignatures57(XElement? root) =>
            root?.Descendants("Block").Select(b =>
                    (string?)b.Element("Graphics")?.Attribute("X") + "," +
                    (string?)b.Element("Graphics")?.Attribute("Y") + "=" +
                    (string?)b.Element("Params")?.Attribute("cardId") + "/" +
                    (string?)b.Attribute("Info")).ToList() ?? new List<string>();

        /// <summary>Записи <c>ISACARDSINFO</c> строкой (ID/Info/Name) — сравнение карточек файла.</summary>
        private static List<string> CardSignatures57(XElement? root) =>
            root?.Element("ISACARDSINFO")?.Elements("rec").Select(r =>
                    (string?)r.Attribute("ID") + "/" + (string?)r.Attribute("Info") + "/" +
                    (string?)r.Attribute("Name")).ToList() ?? new List<string>();

        /// <summary>Код, схема хранения, документация и версия F161.</summary>
        private static void DocsAndVersionChecks57()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("CoveredLabelAction", StringComparison.Ordinal) &&
                  builder.Contains("ScadaPouCoveredLabelAction", StringComparison.Ordinal) &&
                  builder.Contains("CoveredLabelsInCardBlocks", StringComparison.Ordinal) &&
                  builder.Contains("DropCoveredLabels", StringComparison.Ordinal),
                "F161: правило собрано в сборщике (CoveredLabelAction + два флага)");
            string service = ReadRepoFile(@"IO_PJT\Services\ScadaPouObjectService.cs");
            Check(service.Contains("\"CoveredLabelsInCardBlocks\"", StringComparison.Ordinal) &&
                  service.Contains("\"DropCoveredLabels\"", StringComparison.Ordinal),
                "F161: оба флага входят в набор ключей Pou.* и в параметры по шаблонам");
            string schema = ReadRepoFile(@"IO_PJT\Data\Schema.cs");
            Check(schema.Contains("[CoveredLabelsInCardBlocks] TEXT(255)", StringComparison.Ordinal) &&
                  schema.Contains("[DropCoveredLabels] TEXT(255)", StringComparison.Ordinal),
                "F161: колонки SCADA_POU_TEMPLATE_SETTINGS объявлены в схеме");
            string creator = ReadRepoFile(@"IO_PJT\Services\TableCreator.cs");
            Check(creator.Contains("ADD COLUMN [CoveredLabelsInCardBlocks]", StringComparison.Ordinal) &&
                  creator.Contains("ADD COLUMN [DropCoveredLabels]", StringComparison.Ordinal),
                "F161: базы 1.70–1.73 мигрируют (ALTER TABLE ADD COLUMN)");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F161"), "F161: ТЗ дополнено пунктом F161");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F161"), "F161: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F161"), "F161: AI_SPEC описывает правило");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F161"),
                "F161: руководство пользователя описывает флаги подписей");
            Check(AppInfo.Version == "1.77", $"F161: версия программы 1.77 — {AppInfo.Version}");
        }

        private static string Shorten57(string text) =>
            text.Length > 70 ? text.Substring(0, 70) + "…" : text;
    }
}
