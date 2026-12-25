using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 52. F155: несколько марок в одном POU =====

        /// <summary>F155: «Марок на POU» — N РАЗНЫХ строк одного шаблона в одном <c>OnePOU</c>
        /// (4 задвижки на одной схеме) и шаблон имени POU. Проверяется: режим 1 не изменился
        /// (строка = POU, 11 блоков, 7 карточек, страница 2000×2000), N=4 даёт 44 блока / 16 связей /
        /// 8 подписей / 28 карточек со сквозными уникальными ID, смещение геометрии и ломаных
        /// <c>[PL]</c> по раскладкам (вертикально/горизонтально/сетка), страница под раскладку,
        /// пагинация по POU, токены имени, настройки в базе и документация.</summary>
        private static void Test52_F155MultiInstance()
        {
            Log("=== Тест 52: F155 — несколько марок в одном POU (имя POU, раскладка) ===");
            SingleModeChecks52();
            NameRulesChecks52();
            MultiInstanceChecks52();
            LayoutChecks52();
            PageChecks52();
            PaginationChecks52();
            SettingsAndDocsChecks52();
            RealLibraryChecks52();
        }

        /// <summary>Строки одной пары «контроллер × шаблон»: марки A…D, у каждой своё Наименование.</summary>
        private static ScadaTechObjectRow[] Rows52(params string[] marks) =>
            marks.Select((m, i) => Row51(m, "Насос 2622-P-7001" + (char)('A' + i))).ToArray();

        /// <summary>Габарит шаблона, посчитанный В ТЕСТЕ независимо от сборщика (блоки и подписи —
        /// прямоугольники, связи — точки <c>[PL]</c>): по нему считаются ожидаемые смещения.</summary>
        private static (int MinX, int MinY, int MaxX, int MaxY) Box52(ScadaLibraryTemplate template)
        {
            var re = new Regex(@"\(\s*(-?\d+)\s*,\s*(-?\d+)\s*\)");
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            void Grow(int x, int y, int w, int h)
            {
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x + w);
                maxY = Math.Max(maxY, y + h);
            }
            foreach (var p in template.Primitives)
            {
                if (p.IsConnection)
                {
                    foreach (Match m in re.Matches(p.Values.Get("PL")))
                        Grow(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0, 0);
                    continue;
                }
                Grow(p.X, p.Y, p.W, p.H);
            }
            return (minX, minY, maxX, maxY);
        }

        /// <summary>Собрать файл по настройкам и вернуть первый POU, XML и счётчики.</summary>
        private static (XElement? Pou, string Xml, ScadaPouBuildOutput Output) BuildOne52(
            ScadaLibraryCatalog catalog, ScadaPouGenSettings settings, params string[] marks)
        {
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows52(marks), settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            string xml = output.Files.Count > 0 ? output.Files[0].Xml : "";
            var root = xml.Length > 0 ? Parse51(xml).Root : null;
            return (root?.Descendants("OnePOU").FirstOrDefault(), xml, output);
        }

        private static int AttrInt52(XElement? element, string attribute) =>
            int.TryParse((string?)element?.Attribute(attribute) ?? "", out int v) ? v : int.MinValue;

        private static int BlockX52(XElement block) => AttrInt52(block.Element("Graphics"), "X");

        private static int BlockY52(XElement block) => AttrInt52(block.Element("Graphics"), "Y");

        /// <summary>F155.1: COLORSTYLES проекта заказчика — 15 записей; в первом имени «№» и
        /// кириллица, длина списка заметно больше 255 символов (проверка хранения в базе).</summary>
        private static string Styles52() => string.Join("", Enumerable.Range(1, 15).Select(i =>
            i == 1
                ? "<rec ID=\"35\" Name=\"№_TenixClosedWindow\" Color=\"15790320\"/>"
                : $"<rec ID=\"{i}\" Name=\"Стиль проекта {i} — фон мнемосхемы\" Color=\"{100000 + i}\"/>"));

        /// <summary>Имена записей <c>&lt;rec Name="…"/&gt;</c> из строки настройки COLORSTYLES.</summary>
        private static List<string> RecNames52(string? styles) =>
            Regex.Matches(styles ?? "", "Name=\"(?<n>[^\"]*)\"")
                .Select(m => m.Groups["n"].Value)
                .ToList();

        /// <summary>Режим 1 (по умолчанию) — прежнее поведение F154: строка перечня = POU.</summary>
        private static void SingleModeChecks52()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows52("_2622_PM_7001A", "_2622_PM_7001B"), settings);
            Check(settings.InstancesPerPou == 1 && plan.InstancesPerPou == 1 && plan.PouCount == 2,
                $"F155: по умолчанию 1 марка на POU — 2 строки дают 2 POU ({plan.Summary})");

            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            var root = output.Files.Count > 0 ? Parse51(output.Files[0].Xml).Root : null;
            var pous = root?.Descendants("OnePOU").ToList() ?? new List<XElement>();
            Check(pous.Count == 2 && output.PouCount == 2 && output.InstanceCount == 2 && output.Files.Count == 1,
                $"F155: режим 1 — 1 файл, 2 POU, 2 экземпляра ({output.Summary})");
            Check(pous.Count == 2 && (string?)pous[0].Attribute("NAME") == "_2622_PM_7001A" &&
                  (string?)pous[1].Attribute("NAME") == "_2622_PM_7001B",
                "F155: режим 1 — имена POU по маркам (как в F154)");
            Check(pous.Count == 2 && pous.All(p => p.Descendants("Block").Count() == 11) &&
                  pous.All(p => p.Descendants("Link").Count() == 4) && output.CardCount == 14,
                $"F155: режим 1 — по 11 блоков, 4 связи и 14 карточек, как в F154 ({output.Summary})");
            var ps = pous.FirstOrDefault()?.Element("PARAMS");
            Check((string?)ps?.Attribute("WIDTH") == "2000" && (string?)ps?.Attribute("HEIGHT") == "2000",
                "F155: режим 1 — страница POU из настроек (2000×2000), авто-роста нет");
        }

        /// <summary>Шаблон имени POU: токены марок, шаблона, типа, контроллера и номеров.</summary>
        private static void NameRulesChecks52()
        {
            var ctx = new ScadaPouNameContext
            {
                Template = "DVG0033",
                OwnerTypeName = "DVG_v2",
                Controller = "1000_D_SC_B03_2",
                Markas = new[] { "_A", "_B", "_C" },
                PouNumber = 2,
                FileNumber = 3
            };
            Check(ScadaPouNameRules.Render("{Марка}", ctx) == "_A", "F155: токен {Марка} — первая марка POU");
            Check(ScadaPouNameRules.Render("{марки}", ctx) == "_A+_B+_C",
                "F155: токен {Марки} — все марки через «+» (регистр токена не важен)");
            Check(ScadaPouNameRules.Render("{Марка2}", ctx) == "_B",
                "F155: токен {Марка2} — марка второго экземпляра");
            Check(ScadaPouNameRules.Render("{Шаблон}_{Кол}", ctx) == "DVG0033_3",
                "F155: токены {Шаблон} и {Кол}");
            Check(ScadaPouNameRules.Render("{Тип}/{Контроллер}", ctx) == "DVG_v2/1000_D_SC_B03_2",
                "F155: токены {Тип} и {Контроллер}");
            Check(ScadaPouNameRules.Render("{№}_{Файл}", ctx) == "2_3", "F155: токены {№} и {Файл}");
            Check(ScadaPouNameRules.Render("{Марка9}", ctx) == "",
                "F155: отсутствующий экземпляр даёт пустую подстановку (без исключения)");
            var warnings = new List<string>();
            Check(ScadaPouNameRules.Render("{Нет}", ctx, warnings) == "{Нет}" && warnings.Count == 1 &&
                  warnings[0].Contains("неизвестный токен"),
                $"F155: неизвестный токен остаётся в имени и попадает в предупреждения ({string.Join("; ", warnings)})");
            Check(ScadaPouNameRules.Render("", ctx) == "_A" && ScadaPouNameRules.Render(null, ctx) == "_A",
                "F155: пустой шаблон имени — марка первого экземпляра");
            Check(ScadaPouNameRules.TokensHint.Contains("{Марки}") &&
                  ScadaPouNameRules.TokensHint.Contains("{Шаблон}"),
                "F155: подсказка токенов перечисляет {Марки} и {Шаблон}");
            Check(ScadaInstanceLayout.Normalize("сетка") == ScadaInstanceLayout.Grid &&
                  ScadaInstanceLayout.Normalize("ГОРИЗОНТАЛЬНО") == ScadaInstanceLayout.Horizontal &&
                  ScadaInstanceLayout.Normalize("") == ScadaInstanceLayout.Vertical &&
                  ScadaInstanceLayout.All.Length == 3,
                "F155: раскладка нормализуется (Вертикально/Горизонтально/Сетка)");
        }

        /// <summary>N=4: один POU со всеми четырьмя марками — блоки/связи/подписи/карточки,
        /// уникальные ID, имена карточек по маркам, аудит и детерминизм сборки.</summary>
        private static void MultiInstanceChecks52()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            settings.InstancesPerPou = 4;
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows52(
                "_2622_PM_7001A", "_2622_PM_7001B", "_2622_PM_7001C", "_2622_PM_7001D"), settings);
            Check(plan.PouCount == 1 && plan.InstancesPerPou == 4 && plan.Summary.Contains("по 4 марок"),
                $"F155: 4 строки при N=4 — один POU ({plan.Summary})");

            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1 && output.PouCount == 1 && output.InstanceCount == 4,
                $"F155: собран 1 файл с 1 POU из 4 экземпляров ({output.Summary})");
            Check(output.BlockCount == 44 && output.LinkCount == 16 && output.PrimCount == 8 &&
                  output.CardCount == 28,
                $"F155: счётчики 4 экземпляров — 44 блока, 16 связей, 8 подписей, 28 карточек ({output.Summary})");
            Check(output.Warnings.Count == 0,
                $"F155: предупреждений нет ({string.Join("; ", output.Warnings)})");
            if (output.Files.Count == 0)
            {
                Check(false, "F155: объединённый POU не собран");
                return;
            }

            var root = Parse51(output.Files[0].Xml).Root!;
            var pous = root.Descendants("OnePOU").ToList();
            var pou = pous.FirstOrDefault();
            Check(pous.Count == 1 && (string?)pou?.Attribute("NAME") ==
                  "_2622_PM_7001A+_2622_PM_7001B+_2622_PM_7001C+_2622_PM_7001D",
                $"F155: имя POU по умолчанию — марки через «+» ({(string?)pou?.Attribute("NAME")})");
            Check((string?)pou?.Attribute("POUNum") == "31" && (string?)pou?.Attribute("ID") == "20984",
                "F155: ID и номер объединённого POU — как у первого POU группы");

            var blocks = pou!.Descendants("Block").ToList();
            var prims = pou.Element("GrObj")!.Elements("OnePrim").ToList();
            var ids = blocks.Select(b => (string?)b.Attribute("T11ID") ?? "").ToList();
            var primIds = prims.Select(p => (string?)p.Attribute("SourceT11ID") ?? "").ToList();
            Check(blocks.Count == 44 && prims.Count == 8 &&
                  ids.Distinct().Count() == 44 && primIds.Distinct().Count() == 8 &&
                  !ids.Intersect(primIds).Any(),
                "F155: T11ID блоков и подписей уникальны во всём POU (сквозные между экземплярами)");

            var cards = root.Element("ISACARDSINFO")!.Elements("rec").ToList();
            var cardIds = cards.Select(c => (string?)c.Attribute("ID") ?? "").ToList();
            var infos = cards.Select(c => (string?)c.Attribute("Info") ?? "").ToList();
            Check(cards.Count == 28 && cardIds.Distinct().Count() == 28 && infos.Distinct().Count() == 28,
                $"F155: карточки 4 марок — 28 записей с уникальными ID и Info ({cards.Count})");
            var blockCardIds = blocks.Select(b => (string?)b.Element("Params")?.Attribute("cardId") ?? "0").ToList();
            Check(blockCardIds.Count(id => id != "0") == 28 && blockCardIds.Where(id => id != "0").All(id => cardIds.Contains(id)),
                "F155: cardId каждого блока указывает на карточку своего экземпляра");
            Check(cards.All(c => ((string?)c.Attribute("KLPath") ?? "").Replace("\u0008", "␈") ==
                                 "РСУ␈EBSM␈DVG0033-01"),
                "F155: KLPath у всех 28 карточек — классификатор строки");
            Check(blocks.Any(b => (string?)b.Attribute("Info") == "_2622_PM_7001BMHS_A") &&
                  blocks.Any(b => (string?)b.Attribute("Info") == "_2622_PM_7001DMHS_A") &&
                  cards.Any(c => (string?)c.Attribute("Name") == "Насос 2622-P-7001D Стоп"),
                "F155: у каждого экземпляра свои имена карточек (Марка + PREFIX, Наименование + DISC)");

            var audit = ScadaCardAuditService.Audit(("F155 N=4", output.Files[0].Xml.Replace("\b", "")));
            Check(audit.Ok && audit.Cards == 28 && audit.Blocks == 28,
                $"F155: аудит карточек объединённого POU — без ошибок ({audit.Summary}; " +
                $"{string.Join("; ", audit.Errors.Take(3))})");

            var again = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(again.Files.Count == 1 && again.Files[0].Xml == output.Files[0].Xml,
                "F155: повторная сборка даёт тот же XML (детерминизм)");
        }

        /// <summary>Смещения геометрии и ломаных [PL] по раскладкам; режим 1 не смещает ничего.</summary>
        private static void LayoutChecks52()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            var box = Box52(template);
            Check(ScadaPouFileBuilder.InstanceBox(template) == box,
                $"F155: габарит экземпляра по примитивам — {box.MinX},{box.MinY}…{box.MaxX},{box.MaxY}");
            int boxW = box.MaxX - box.MinX;
            int boxH = box.MaxY - box.MinY;

            var single = BuildOne52(catalog, Settings51(), "_2622_PM_7001A");
            var singleBlocks = single.Pou?.Descendants("Block").ToList() ?? new List<XElement>();
            var singleLink = single.Pou?.Descendants("Link").FirstOrDefault();
            Check(singleBlocks.Count == 11 && BlockX52(singleBlocks[0]) == 10 &&
                  BlockY52(singleBlocks[0]) == 10 &&
                  (string?)singleLink?.Element("PointList")?.Attribute("PL") ==
                  "(830,230);(860,230);(860,440);(890,440);",
                "F155: режим 1 — координаты блоков и [PL] остаются как в шаблоне");

            var v = Settings51();
            v.InstancesPerPou = 2;
            v.InstanceLayout = ScadaInstanceLayout.Vertical;
            v.InstanceGapY = 100;
            var vertical = BuildOne52(catalog, v, "_2622_PM_7001A", "_2622_PM_7001B");
            var vBlocks = vertical.Pou?.Descendants("Block").ToList() ?? new List<XElement>();
            int dy = boxH + 100;
            Check(vBlocks.Count == 22 && Enumerable.Range(0, 11).All(i =>
                      BlockX52(vBlocks[11 + i]) == BlockX52(vBlocks[i]) &&
                      BlockY52(vBlocks[11 + i]) == BlockY52(vBlocks[i]) + dy),
                $"F155: «Вертикально» — 2-й экземпляр сдвинут на {dy} px по Y (габарит {boxH} + зазор 100)");
            var vLinks = vertical.Pou?.Descendants("Link").ToList() ?? new List<XElement>();
            var star = vLinks.LastOrDefault(l =>
                ((string?)l.Element("PointList")?.Attribute("PL") ?? "").Contains("*(1020,"));
            string pl = (string?)star?.Element("PointList")?.Attribute("PL") ?? "";
            Check(vLinks.Count == 8 && pl.StartsWith($"(990,{450 + dy});*(", StringComparison.Ordinal) &&
                  pl.Contains($"*(1020,{450 + dy})") && pl.Contains($"(1050,{560 + dy})"),
                $"F155: «Вертикально» — ломаная [PL] сдвинута, маркер «*» сохранён — «{pl}»");
            var vPrims = vertical.Pou?.Element("GrObj")?.Elements("OnePrim").ToList() ?? new List<XElement>();
            Check(vPrims.Count == 4 && AttrInt52(vPrims[2], "X") == AttrInt52(vPrims[0], "X") &&
                  AttrInt52(vPrims[2], "Y") == AttrInt52(vPrims[0], "Y") + dy,
                "F155: «Вертикально» — подписи 2-го экземпляра сдвинуты вместе с блоками");

            var h = Settings51();
            h.InstancesPerPou = 2;
            h.InstanceLayout = ScadaInstanceLayout.Horizontal;
            h.InstanceGapX = 100;
            var horizontal = BuildOne52(catalog, h, "_2622_PM_7001A", "_2622_PM_7001B");
            var hBlocks = horizontal.Pou?.Descendants("Block").ToList() ?? new List<XElement>();
            int dx = boxW + 100;
            Check(hBlocks.Count == 22 && Enumerable.Range(0, 11).All(i =>
                      BlockX52(hBlocks[11 + i]) == BlockX52(hBlocks[i]) + dx &&
                      BlockY52(hBlocks[11 + i]) == BlockY52(hBlocks[i])),
                $"F155: «Горизонтально» — 2-й экземпляр сдвинут на {dx} px по X (габарит {boxW} + зазор 100)");

            var g = Settings51();
            g.InstancesPerPou = 4;
            g.InstanceLayout = ScadaInstanceLayout.Grid;
            g.InstanceColumns = 2;
            g.InstanceGapX = 100;
            g.InstanceGapY = 100;
            var grid = BuildOne52(catalog, g, "_2622_PM_7001A", "_2622_PM_7001B",
                "_2622_PM_7001C", "_2622_PM_7001D");
            var gBlocks = grid.Pou?.Descendants("Block").ToList() ?? new List<XElement>();
            Check(gBlocks.Count == 44 &&
                  BlockX52(gBlocks[22]) == BlockX52(gBlocks[0]) &&
                  BlockY52(gBlocks[22]) == BlockY52(gBlocks[0]) + dy &&
                  BlockX52(gBlocks[33]) == BlockX52(gBlocks[0]) + dx &&
                  BlockY52(gBlocks[33]) == BlockY52(gBlocks[0]) + dy,
                "F155: «Сетка» 2 столбца — 3-й экземпляр под 1-м, 4-й справа от 3-го");
        }

        /// <summary>Страница POU: авто-рост под раскладку, размеры из настроек и предупреждение,
        /// когда экземпляры не помещаются; режим 1 страницу не меняет.</summary>
        private static void PageChecks52()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            var box = Box52(template);
            int boxW = box.MaxX - box.MinX;
            int boxH = box.MaxY - box.MinY;

            var v = Settings51();
            v.InstancesPerPou = 4;
            var vertical = BuildOne52(catalog, v, "_A", "_B", "_C", "_D");
            var vp = vertical.Pou?.Element("PARAMS");
            int needH = box.MaxY + 3 * (boxH + 100);
            Check((string?)vp?.Attribute("HEIGHT") == needH.ToString() &&
                  (string?)vp?.Attribute("WIDTH") == "2000",
                $"F155: «Страница под раскладку» — высота {needH} под 4 экземпляра, ширина из настроек");

            var h = Settings51();
            h.InstancesPerPou = 4;
            h.InstanceLayout = ScadaInstanceLayout.Horizontal;
            var horizontal2 = BuildOne52(catalog, h, "_A", "_B", "_C", "_D");
            var hp = horizontal2.Pou?.Element("PARAMS");
            int needW = box.MaxX + 3 * (boxW + 100);
            Check((string?)hp?.Attribute("WIDTH") == needW.ToString() &&
                  (string?)hp?.Attribute("HEIGHT") == "2000",
                $"F155: горизонтальная раскладка растит ширину страницы — {needW}");

            var g = Settings51();
            g.InstancesPerPou = 4;
            g.InstanceLayout = ScadaInstanceLayout.Grid;
            g.InstanceColumns = 2;
            var grid = BuildOne52(catalog, g, "_A", "_B", "_C", "_D");
            var gp = grid.Pou?.Element("PARAMS");
            Check((string?)gp?.Attribute("WIDTH") == (box.MaxX + (boxW + 100)).ToString() &&
                  (string?)gp?.Attribute("HEIGHT") == (box.MaxY + (boxH + 100)).ToString(),
                "F155: сетка 2×2 — страница по двум строкам и двум столбцам");

            var f = Settings51();
            f.InstancesPerPou = 4;
            f.AutoGrowPage = false;
            var fixedPage = BuildOne52(catalog, f, "_A", "_B", "_C", "_D");
            var fp = fixedPage.Pou?.Element("PARAMS");
            Check((string?)fp?.Attribute("HEIGHT") == "2000" && (string?)fp?.Attribute("WIDTH") == "2000" &&
                  fixedPage.Output.Warnings.Any(w => w.Contains("не хватает")),
                "F155: без авто-роста размеры из настроек и предупреждение о выходе за страницу " +
                $"({string.Join("; ", fixedPage.Output.Warnings.Where(w => w.Contains("не хватает")).Take(1))})");

            var one = Settings51();
            Check(ScadaPouFileBuilder.PageSize(1, template, one) == (2000, 2000) &&
                  ScadaPouFileBuilder.LayoutNeed(1, template, one) == (box.MaxX, box.MaxY),
                "F155: режим 1 — страница из настроек, потребность = габарит экземпляра");
        }

        /// <summary>Пагинация «POU в файле» считается по POU: 4 строки по 2 марки → 2 файла по 1 POU.</summary>
        private static void PaginationChecks52()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            settings.InstancesPerPou = 2;
            settings.PouPerFile = 1;
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows52(
                "_2622_PM_7001A", "_2622_PM_7001B", "_2622_PM_7001C", "_2622_PM_7001D"), settings);
            Check(plan.PouCount == 2, $"F155: 4 строки по 2 марки — 2 POU ({plan.Summary})");

            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 2 && output.PouCount == 2 && output.InstanceCount == 4,
                $"F155: пагинация по POU — 2 файла по 1 POU на 4 марки ({output.Summary})");

            var names = new List<string>();
            var blocks = new List<int>();
            var cardIds = new HashSet<string>();
            int duplicates = 0;
            foreach (var (_, xml) in output.Files)
            {
                var root = Parse51(xml).Root!;
                var pou = root.Descendants("OnePOU").First();
                names.Add((string?)pou.Attribute("NAME") ?? "");
                blocks.Add(pou.Descendants("Block").Count());
                foreach (var card in root.Element("ISACARDSINFO")!.Elements("rec"))
                    if (!cardIds.Add((string?)card.Attribute("ID") ?? "")) duplicates++;
            }
            Check(string.Join("|", names) == "_2622_PM_7001A+_2622_PM_7001B|_2622_PM_7001C+_2622_PM_7001D",
                $"F155: имена POU по парам марок — {string.Join(" | ", names)}");
            Check(blocks.All(n => n == 22) && duplicates == 0,
                $"F155: в каждом POU по 22 блока, карточки файлов не пересекаются по ID ({duplicates} дублей)");
        }

        /// <summary>Настройки F155 в базе (ключи Pou.*), интерфейс, версия и документация.</summary>
        private static void SettingsAndDocsChecks52()
        {
            Check(ScadaPouObjectService.GenSettingKeys.Length == 31 &&
                  new[] { "InstancesPerPou", "PouNameTemplate", "InstanceLayout", "InstanceColumns",
                          "InstanceGapX", "InstanceGapY", "AutoGrowPage", "CoveredLabelsInBlock",
                          "CoveredLabelsInCardBlocks", "DropCoveredLabels", "MergeRules" }
                      .All(ScadaPouObjectService.GenSettingKeys.Contains),
                $"F155: 7 новых ключей Pou.* + F156.2 «CoveredLabelsInBlock» + F161 " +
                $"(«CoveredLabelsInCardBlocks»/«DropCoveredLabels») + F165 «MergeRules», всего " +
                $"{ScadaPouObjectService.GenSettingKeys.Length}");

            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var svc = new ScadaPouObjectService(db);
                svc.EnsureTables();
                svc.SaveGenSettings(new ScadaPouGenSettings
                {
                    InstancesPerPou = 4,
                    PouNameTemplate = "{Шаблон}_{Кол}",
                    InstanceLayout = ScadaInstanceLayout.Grid,
                    InstanceColumns = 3,
                    InstanceGapX = 77,
                    InstanceGapY = 88,
                    AutoGrowPage = false
                });
                var load = svc.LoadGenSettings();
                Check(load.InstancesPerPou == 4 && load.PouNameTemplate == "{Шаблон}_{Кол}" &&
                      load.InstanceLayout == ScadaInstanceLayout.Grid && load.InstanceColumns == 3 &&
                      load.InstanceGapX == 77 && load.InstanceGapY == 88 && !load.AutoGrowPage,
                    "F155: настройки раскладки сохранены и прочитаны из базы " +
                    $"({load.InstancesPerPou} марок, «{load.PouNameTemplate}», {load.InstanceLayout}, " +
                    $"{load.InstanceColumns} столбцов, отступы {load.InstanceGapX}×{load.InstanceGapY})");

                var empty = new ScadaPouObjectService(NewDbPath()).LoadGenSettings();
                Check(empty.InstancesPerPou == 1 && empty.InstanceLayout == ScadaInstanceLayout.Vertical &&
                      empty.AutoGrowPage && empty.InstanceGapX == 100 && empty.InstanceGapY == 100 &&
                      empty.PouNameTemplate.Length == 0 && empty.InstanceColumns == 2,
                    "F155: без сохранённых настроек — 1 марка на POU и вертикальная раскладка");

                // F155.1: COLORSTYLES — многострочный список (в проекте заказчика 15 и более записей,
                // в именах есть «№»); настройка обязана сохраняться в базу ЦЕЛИКОМ и без потери символов,
                // иначе в файл попадает обрезанный/испорченный список цветовых стилей
                string styles = Styles52();
                svc.SaveGenSettings(new ScadaPouGenSettings
                {
                    ColorStyles = styles,
                    PouNameTemplate = "№_{Шаблон}"
                });
                var big = svc.LoadGenSettings();
                Check(big.ColorStyles == styles,
                    $"F155.1: COLORSTYLES сохранён целиком ({big.ColorStyles.Length} из {styles.Length} символов)");
                Check(big.ColorStyles.Contains("№_TenixClosedWindow"),
                    "F155.1: символ «№» в имени цветового стиля не потерян " +
                    $"({string.Join(" | ", RecNames52(big.ColorStyles).Take(3))})");
                Check(RecNames52(big.ColorStyles).Count == 15,
                    $"F155.1: в настройке 15 записей цветовых стилей ({RecNames52(big.ColorStyles).Count})");
                Check(big.PouNameTemplate == "№_{Шаблон}",
                    $"F155.1: «№» сохраняется и в других настройках POU («{big.PouNameTemplate}»)");

                var settings = Settings51();
                settings.ColorStyles = styles;
                var built = BuildOne52(Catalog51(), settings, "_2622_PM_7001A");
                var colorRecs = built.Pou?.Document?.Root?.Element("COLORSTYLES")?.Elements("rec").ToList()
                                ?? new List<XElement>();
                // F156: 15 записей настройки + недостающий по ссылке шаблона стиль ID 160
                // (F158: с полным проектным именем, а не выдуманным «я_Белый»)
                Check(colorRecs.Count == 16 &&
                      colorRecs.Any(r => (string?)r.Attribute("Name") == "№_TenixClosedWindow") &&
                      colorRecs.Any(r => (string?)r.Attribute("ID") == "160" &&
                                         (string?)r.Attribute("Name") == ScadaPouFileBuilder.DefaultColorStyleName),
                    $"F155.1: в собранный POU попадают все 15 цветовых стилей с «№» + дополнение F156/F158 " +
                    $"({colorRecs.Count}, имя доп-стиля " +
                    $"{colorRecs.FirstOrDefault(r => (string?)r.Attribute("ID") == "160")?.Attribute("Name")?.Value})");
            }
            finally
            {
                DeleteDb(db);
            }

            // F155.1: миграция базы, созданной до 1.67, — [Value] расширяется до MEMO,
            // иначе сохранение параметров POU с COLORSTYLES падает целиком
            string legacyDb = NewDbPath();
            try
            {
                var creator = CreateDb(legacyDb);
                creator.ExecuteSql($"ALTER TABLE [{Schema.ScadaSettingsTable}] ALTER COLUMN [Value] TEXT(255)");
                Check(creator.GetColumnLength(Schema.ScadaSettingsTable, "Value") == 255,
                    "F155.1: база «до 1.67» — колонка [Value] = TEXT(255)");
                new ScadaPouObjectService(legacyDb).EnsureTables();
                Check(creator.GetColumnLength(Schema.ScadaSettingsTable, "Value") == 0,
                    "F155.1: миграция расширила [Value] до MEMO (CHARACTER_MAXIMUM_LENGTH не задан)");
                var migrated = new ScadaPouObjectService(legacyDb);
                migrated.SaveGenSettings(new ScadaPouGenSettings { ColorStyles = Styles52() });
                Check(migrated.LoadGenSettings().ColorStyles == Styles52(),
                    "F155.1: в мигрированной базе длинный COLORSTYLES сохраняется и читается целиком");
            }
            finally
            {
                DeleteDb(legacyDb);
            }

            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("InstanceOffset") && builder.Contains("OffsetPointList") &&
                  builder.Contains("PageSize") && builder.Contains("PouChunks"),
                "F155: сборщик раскладывает экземпляры (смещение, [PL], страница, нарезка POU)");
            string rules = ReadRepoFile(@"IO_PJT\Services\ScadaPouNameRules.cs");
            Check(rules.Contains("ScadaPouNameRules") && rules.Contains("МАРКИ") && rules.Contains("TokensHint"),
                "F155: правила имени POU — отдельный сервис с токенами");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("PouInstancesPerPou") && vm.Contains("InstanceLayout") &&
                  vm.Contains("PouNameTemplate") && vm.Contains("ScadaPouNameRules"),
                "F155: окно передаёт раскладку и шаблон имени в сборщик");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Раскладка экземпляров и имя POU (F155)") &&
                  win.Contains("{Binding PouInstancesPerPou}") && win.Contains("{Binding PouNameTemplate}") &&
                  win.Contains("{Binding PouAutoGrowPage}"),
                "F155: вкладка «Параметры POU» — марки на POU, имя POU, раскладка и страница");
            Check(AppInfo.Version == "1.77", $"F155: версия программы 1.77 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F155"), "F155: ТЗ дополнено пунктом F155");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F155"), "F155: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F155"),
                "F155: AI_SPEC описывает режим «марок на POU»");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F155"),
                "F155: руководство пользователя описывает несколько марок в одном POU");
        }

        /// <summary>Реальная библиотека заказчика («Управление арматурой.xml», тип DVG_v2, шаблон
        /// DVG0033): 4 марки в одном POU. Файлы в репозиторий не входят — без них проверка
        /// пропускается с сообщением (синтетические проверки выполнены выше).</summary>
        private static void RealLibraryChecks52()
        {
            string dir = Path.Combine("Work", "_Генерация POU по таблице техн.объектов");
            if (!Directory.Exists(dir)) dir = Path.Combine("..", dir);
            string library = Path.Combine(dir, "Управление арматурой.xml");
            if (!File.Exists(library))
            {
                Log("F155: файл заказчика Управление арматурой.xml не найден — проверка на реальном " +
                    "шаблоне пропущена (синтетические проверки выполнены выше)");
                return;
            }

            var catalog = new ScadaLibraryService().Load(library, computeHash: false);
            var type = catalog.FindTypeByName("DVG_v2");
            var template = type?.Templates.FirstOrDefault(t => t.Name == "DVG0033");
            Check(template != null, $"F155: в реальной библиотеке найден шаблон DVG0033 " +
                                    $"({template?.Primitives.Count} примитивов)");
            if (template == null) return;

            var rows = Rows52("_F155_R1", "_F155_R2", "_F155_R3", "_F155_R4");
            foreach (var row in rows) row.Template = "DVG_v2|DVG0033";
            var settings = Settings51();
            settings.InstancesPerPou = 4;
            var plan = ScadaPouObjectService.BuildPlan(catalog, rows, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Log($"F155: реальный шаблон — {output.Summary}; предупреждения: " +
                (output.Warnings.Count == 0 ? "нет" : string.Join("; ", output.Warnings.Take(3))));
            Check(output.Files.Count == 1 && output.PouCount == 1 && output.InstanceCount == 4,
                $"F155: реальный шаблон — 1 файл, 1 POU, 4 экземпляра ({output.Summary})");
            if (output.Files.Count == 0) return;

            int blocksInTemplate = (int)Math.Round(output.BlockCount / 4.0);
            Check(output.BlockCount == 68 && output.LinkCount == 64 && output.PrimCount == 12 &&
                  output.CardCount == 44 && blocksInTemplate == 17,
                "F155: реальный шаблон — счётчики ×4 (68 блоков, 64 связи, 12 подписей, 44 карточки)");

            var root = Parse51(output.Files[0].Xml).Root!;
            var pou = root.Descendants("OnePOU").First();
            var ids = pou.Descendants("Block").Select(b => (string?)b.Attribute("T11ID") ?? "").ToList();
            var primIds = pou.Element("GrObj")!.Elements("OnePrim")
                .Select(p => (string?)p.Attribute("SourceT11ID") ?? "").ToList();
            var cards = root.Element("ISACARDSINFO")!.Elements("rec").ToList();
            Check(ids.Count == 68 && ids.Distinct().Count() == 68 &&
                  primIds.Count == 12 && primIds.Distinct().Count() == 12 &&
                  !ids.Intersect(primIds).Any() &&
                  cards.Select(c => (string?)c.Attribute("ID")).Distinct().Count() == 44,
                "F155: реальный шаблон — ID блоков, подписей и карточек уникальны в объединённом POU");
            var audit = ScadaCardAuditService.Audit(("F155 real", output.Files[0].Xml.Replace("\b", "")));
            Check(audit.Ok && audit.Cards == 44 && audit.Blocks == 52,
                $"F155: реальный шаблон — аудит карточек без ошибок ({audit.Summary})");
            int unknownBuiltins = output.Warnings.Count(w => w.Contains("встроенного блока"));
            Check(unknownBuiltins == 0 && output.Warnings.All(w => !w.Contains("шаблон не разрешён")),
                $"F155: реальный шаблон — имена встроенных блоков известны, POU не пропущен " +
                $"(не задано: {unknownBuiltins})");
            var box = Box52(template);
            int needH = box.MaxY + 3 * ((box.MaxY - box.MinY) + 100);
            Check((string?)pou.Element("PARAMS")?.Attribute("HEIGHT") == needH.ToString(),
                $"F155: реальный шаблон — страница выросла под 4 экземпляра (высота {needH})");
        }
    }
}





