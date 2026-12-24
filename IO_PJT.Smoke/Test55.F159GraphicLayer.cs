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
        // ===== 55. F159: слой графики POU — рамки и линии не блоки FBD =====

        /// <summary>F159: при генерации POU в блоки (<c>ISAGraf/Blocks</c>) попадало ВСЁ, кроме связей
        /// и подписей — в том числе рамки (2) и линии (7) шаблона. Слой FBD в SCADA рисуется ПОВЕРХ
        /// графики (<c>GrObj</c>), поэтому после импорта рамка закрывала текст подписей, которые
        /// «вставились раньше» (блоки идут в файле по очереди, рамка — последней). Проверяется:
        /// в блоках остаются только объекты логики (31/34/35/36/37), рамки/линии пишутся
        /// <c>OnePrim</c> с кодом объекта из шаблона, идут ДО подписей (подписи поверх),
        /// не считаются «перекрывающими блоками» в <see cref="ScadaPouFileBuilder.CoveredLabels"/>,
        /// и на реальной библиотеке заказчика рамка больше не превращается в блок.</summary>
        private static void Test55_F159GraphicLayer()
        {
            Log("=== Тест 55: F159 — рамки и линии шаблона в графике POU, а не в блоках FBD ===");
            LayerChecks55();
            CoveredByFrameChecks55();
            LabelsOffChecks55();
            RealTemplateChecks55();
            DocsAndVersionChecks55();
        }

        /// <summary>Рамка (2) и линия (7) в шаблоне: в POU это <c>OnePrim OBJTYPE="2|7"</c> в
        /// <c>GrObj</c>, причём ДО подписей (порядок элементов = z-порядок графики).</summary>
        private static void LayerChecks55()
        {
            var catalog = Catalog55();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1, $"F159: POU с рамкой/линией собран ({output.Summary})");
            if (output.Files.Count == 0) return;

            var root = Parse51(output.Files[0].Xml).Root!;
            var blocks = root.Descendants("Block").ToList();
            Check(blocks.Count == 11,
                $"F159: блоков ровно 11 — рамка и линия в блоки не попали ({blocks.Count})");
            Check(!blocks.Any(b => (string?)b.Attribute("GROBJTYPE") == "2" ||
                                   (string?)b.Attribute("GROBJTYPE") == "7"),
                "F159: среди <Block> нет GROBJTYPE 2 (рамка) и 7 (линия)");

            var prims = root.Descendants("OnePOU").FirstOrDefault()?.Element("GrObj")?.Elements("OnePrim").ToList() ??
                        new List<XElement>();
            string codes = string.Join(",", prims.Select(p => (string?)p.Attribute("OBJTYPE")));
            Check(codes == "2,7,1,1",
                $"F159: в GrObj сначала графика, затем подписи — {codes}");
            var frame = prims.FirstOrDefault(p => (string?)p.Attribute("OBJTYPE") == "2");
            var line = prims.FirstOrDefault(p => (string?)p.Attribute("OBJTYPE") == "7");
            Check(frame != null &&
                  (string?)frame.Attribute("X") == "100" && (string?)frame.Attribute("Y") == "100" &&
                  (string?)frame.Attribute("WIDTH") == "1200" && (string?)frame.Attribute("HEIGHT") == "400" &&
                  (frame.Element("PARAMS")?.Value ?? "").Contains("[HINT]=", StringComparison.Ordinal),
                "F159: рамка перенесена с координатами/размером шаблона и своими PARAMS");
            Check(line != null &&
                  (line.Element("PARAMS")?.Value ?? "").Contains("[PL]=(300,410)", StringComparison.Ordinal),
                "F159: линия перенесена вместе с ломаной [PL]");
            Check(prims.Count == 4 && output.PrimCount == 4 && output.ShapeCount == 2,
                $"F159: счётчики — подписей {output.PrimCount} (из них графики {output.ShapeCount})");
            Check(output.BlockCount == 11 && output.LinkCount == 4,
                $"F159: блоков {output.BlockCount}, связей {output.LinkCount} — как до F159");
            Check(output.Summary.Contains("графики 2", StringComparison.Ordinal),
                $"F159: сводка генерации показывает графику («{output.Summary}»)");
            Check(output.Warnings.Any(w => w.Contains("перенесены в графику", StringComparison.Ordinal)),
                "F159: генерация сообщает о переносе рамок/линий в графику");

            // F159: предпросмотр POU показывает графику контуром (рамка/линия), а не пустым текстом
            var doc = TemplatePouLayout.BuildPages(output.Files[0].Xml);
            var shapes = doc.Pages.FirstOrDefault()?.Prims.Where(pr => pr.IsShape).ToList() ??
                         new List<PouPreviewPrim>();
            Check(doc.Error.Length == 0 && shapes.Count == 2 && shapes.Any(pr => pr.ObjType == "2"),
                $"F159: предпросмотр видит графику POU ({shapes.Count}: " +
                string.Join(",", shapes.Select(pr => pr.ObjType)) + ")");
            Check(shapes.FirstOrDefault(pr => pr.ObjType == "7")?.Points.Count == 4,
                "F159: ломаная [PL] линии разобрана для предпросмотра (4 точки)");

            var allIds = blocks.Select(b => (string?)b.Attribute("T11ID") ?? "")
                .Concat(prims.Select(p => (string?)p.Attribute("SourceT11ID") ?? "")).ToList();
            Check(allIds.Count == 15 && allIds.Distinct().Count() == 15 && allIds.All(id => id.Length > 0),
                "F159: ID блоков, рамки, линии и подписей уникальны");
            var shapeIds = prims.Take(2).Select(p => (string?)p.Attribute("SourceT11ID") ?? "").ToList();
            var labelIds = prims.Skip(2).Select(p => (string?)p.Attribute("SourceT11ID") ?? "").ToList();
            Check(shapeIds.Count == 2 && labelIds.Count == 2 &&
                  long.Parse(shapeIds[1]) < long.Parse(labelIds[0]),
                $"F159: нумерация — графика {string.Join(",", shapeIds)} раньше подписей " +
                $"{string.Join(",", labelIds)}");
        }

        /// <summary>Перекрытие рамкой — НЕ перекрытие блоком: <see cref="ScadaPouFileBuilder.CoveredLabels"/>
        /// сообщает только о подписях под объектами FBD (иначе после F159 предупреждали бы о рамках,
        /// а текст писался бы в <c>T11Text</c> рамки, которой в блоках уже нет).</summary>
        private static void CoveredByFrameChecks55()
        {
            var catalog = Catalog55();
            var template = catalog.Templates[0];
            Check(ScadaPouFileBuilder.CoveredLabels(template).Count == 0,
                "F159: подпись целиком внутри рамки перекрытой блоком не считается");

            // настоящий блок (функция ABS) поверх второй подписи — её и должен найти CoveredLabels
            AddPrim51(template, 2226301, "36", "[TEXT]=\n[CI]=1\n[CO]=1", 0, 0, "ABS", "TACSfbl",
                x: 860, y: 200, w: 400, h: 60);
            var covered = ScadaPouFileBuilder.CoveredLabels(template);
            Check(covered.Count == 1 && covered[0].BlockId == 2226301 && covered[0].BlockText == "ABS",
                $"F159: перекрытие блоком FBD находится по-прежнему ({covered.Count}: " +
                string.Join(", ", covered.Select(c => "«" + c.FirstLine + "» ≈ " + c.BlockText)) + ")");
        }

        /// <summary>Графика шаблона — часть схемы: она пишется в POU и при выключенных подписях.</summary>
        private static void LabelsOffChecks55()
        {
            var catalog = Catalog55();
            var settings = Settings51();
            settings.IncludeLabels = false;
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, "F159: POU без подписей не собран");
                return;
            }
            var prims = Parse51(output.Files[0].Xml).Root!.Descendants("OnePOU").FirstOrDefault()
                ?.Element("GrObj")?.Elements("OnePrim").ToList() ?? new List<XElement>();
            string codes = string.Join(",", prims.Select(p => (string?)p.Attribute("OBJTYPE")));
            Check(codes == "2,7",
                $"F159: при выключенных подписях рамка и линия остаются в GrObj ({codes})");
            Check(output.ShapeCount == 2 && output.PrimCount == 2 && output.BlockCount == 11,
                "F159: счётчики без подписей — 11 блоков и 2 элемента графики");
        }

        /// <summary>Реальная библиотека заказчика: у первого шаблона с рамкой/линией после генерации
        /// в POU нет блоков 2/7, а есть ровно столько же <c>OnePrim</c> с их кодами.</summary>
        private static void RealTemplateChecks55()
        {
            string libFile = Path.Combine("Work", "_Генерация POU по таблице техн.объектов", "Библиотека.xml");
            if (!File.Exists(libFile)) libFile = Path.Combine("..", libFile);
            if (!File.Exists(libFile))
            {
                Log("F159: «Библиотека.xml» не найдена — сквозная проверка на реальных шаблонах пропущена");
                return;
            }
            var lib = new ScadaLibraryService().Load(libFile, computeHash: false);
            var template = lib.Templates.FirstOrDefault(t => t.Primitives.Any(IsShape55));
            if (template == null)
            {
                Log("F159: шаблонов с рамками/линиями в библиотеке нет — проверка пропущена");
                return;
            }
            var shapes = template.Primitives.Where(IsShape55).ToList();
            var settings = Settings51();
            settings.ColorStyles = "";
            var row = Row51("_F159_TEST", "Объект F159");
            row.ObjType = template.OwnerTypeName;
            row.Template = template.OwnerTypeName + "|" + template.Name;
            var plan = ScadaPouObjectService.BuildPlan(lib, new[] { row }, settings);
            var output = ScadaPouFileBuilder.Build(lib, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, $"F159: POU реального шаблона «{template.Name}» не собран");
                return;
            }
            var root = Parse51(output.Files[0].Xml).Root!;
            var blockCodes = root.Descendants("Block")
                .Select(b => (string?)b.Attribute("GROBJTYPE") ?? "").ToHashSet();
            Check(!blockCodes.Contains("2") && !blockCodes.Contains("7"),
                $"F159: POU шаблона «{template.Name}» ({template.OwnerTypeName}) — блоков 2/7 нет");
            var shapeCodes = root.Descendants("OnePrim")
                .Select(p => (string?)p.Attribute("OBJTYPE") ?? "").Where(IsShapeCode55).ToList();
            Check(shapeCodes.Count == shapes.Count && output.ShapeCount == shapes.Count,
                $"F159: в графику перенесены все рамки/линии шаблона «{template.Name}» " +
                $"({shapeCodes.Count} из {shapes.Count}: {string.Join(",", shapeCodes)})");
            var allIds = root.Descendants("Block").Select(b => (string?)b.Attribute("T11ID") ?? "")
                .Concat(root.Descendants("OnePrim").Select(p => (string?)p.Attribute("SourceT11ID") ?? ""))
                .Where(id => id.Length > 0).ToList();
            Check(allIds.Distinct().Count() == allIds.Count,
                $"F159: ID блоков и графики реального POU уникальны ({allIds.Count} шт.)");
        }

        /// <summary>Код графического объекта шаблона (не подпись, не связь, не FBD-блок).</summary>
        private static bool IsShape55(ScadaSchemePrimitive p)
        {
            string code = (p.GroBjType ?? "").Trim();
            return code.Length > 0 && code != "1" && code != "20" && code != "21" &&
                   code != "31" && code != "34" && !p.IsFunctional;
        }

        private static bool IsShapeCode55(string code) =>
            code.Length > 0 && code != "1" && code != "31" && code != "34";

        /// <summary>Синтетическая библиотека F154 (DVG0033) + рамка (2) и линия (7) в шаблоне:
        /// рамка накрывает обе подписи целиком — так проверяется, что она не «блок».</summary>
        private static ScadaLibraryCatalog Catalog55()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            AddPrim51(template, 2226200, "2", "[HINT]=", 0, x: 100, y: 100, w: 1200, h: 400,
                penParams: 289, penColor: 13406761, brushColor: 16777215);
            AddPrim51(template, 2226201, "7", "[PL]=(300,410);(320,410);(320,480);(630,480);\n[HINT]=",
                0, x: 0, y: 0, w: 330, h: 70, penParams: 33, penColor: 13406761);
            return catalog;
        }

        /// <summary>Код, документация и версия F159.</summary>
        private static void DocsAndVersionChecks55()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("IsFbdBlock") && builder.Contains("BuildPrim") &&
                  builder.Contains("ShapeCount") && builder.Contains("F159"),
                "F159: сборщик делит объекты FBD и графику (IsFbdBlock/BuildPrim/ShapeCount)");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F159"), "F159: ТЗ дополнено пунктом F159");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F159"), "F159: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F159"), "F159: AI_SPEC описывает слой графики");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F159"),
                "F159: руководство пользователя описывает слой графики POU");
            Check(AppInfo.Version == "1.76", $"F159: версия программы 1.76 — {AppInfo.Version}");
        }
    }
}
