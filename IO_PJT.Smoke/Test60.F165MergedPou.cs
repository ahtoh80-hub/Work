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
        // ===== 60. F165: объединение разных шаблонов одного классификатора на одном POU =====

        /// <summary>F165: строки ОДНОГО классификатора (например SAI1000-01R) с общим признаком
        /// («Описание» = DISC) собираются в один POU, даже если строки ссылаются на РАЗНЫЕ шаблоны
        /// (ADR + AD3 + HLB, …_main + …_reserve). Проверяется: разбор/хранение правил, классификатор
        /// = последний сегмент USERGROUP, план (merged-группа, нарезка по ключу, порядок main;reserve
        /// и порядок таблицы), сборка (блоки всех шаблонов, карточки/KLPath/ID), раскладка
        /// горизонтально/вертикально и страница по фактическим габаритам, пустой признак, разные
        /// контроллеры, выключенное правило (поведение 1.76), «Объектов в POU», токены имени,
        /// предупреждение о шаге ID, интерфейс и документация.</summary>
        private static void Test60_F165MergedPou()
        {
            Log("=== Тест 60: F165 — объединение разных шаблонов одного классификатора на одном POU ===");
            RuleChecks60();
            RuleStorageChecks60();
            PlanChecks60();
            BuildChecks60();
            LayoutChecks60();
            OrderChecks60();
            EdgeCaseChecks60();
            MergeSettingsChecks60();
            DocsChecks60();
        }

        // ================== синтетическая библиотека: три разных шаблона одного классификатора ==================

        /// <summary>Шаблон F165: один канал с карточкой в точке (x,y) и подпись под ним — габарит
        /// 40×44 (ширина/высота сегмента, по которым считаются ожидаемые смещения).</summary>
        private static ScadaLibraryTemplate Template60(ScadaLibraryType type, long id, string name,
            long card, int x, int y)
        {
            var template = new ScadaLibraryTemplate
            {
                Id = id,
                Name = name,
                OwnerTypeId = type.Id,
                OwnerTypeName = type.Name,
                Width = 600,
                Height = 400,
                Disc = "F165: шаблон " + name
            };
            AddPrim51(template, id * 10 + 1, "31", "[TEXT]=\n[CI]=1\n[CO]=1", -9, card, "", "", x: x, y: y);
            AddPrim51(template, id * 10 + 2, "1", "[TEXT]=" + name + "\n[FONTID]=0", 0, 0, "", "",
                x: x, y: y + 30, w: 20, h: 14);
            ScadaLibraryService.AttachEdges(template);
            type.Templates.Add(template);
            return template;
        }

        /// <summary>Библиотека F165: тип PZIA_v2 и три шаблона (ADR — карточка 910001 PREFIX «A»,
        /// AD3 — 910002 «B», HLB — 910003 «C»). Ровно случай «1120-PZIA-22104 = ADR + AD3 + HLB».</summary>
        private static ScadaLibraryCatalog Catalog60()
        {
            var type = new ScadaLibraryType { Id = 2280, Name = "PZIA_v2", Disc = "ПЗА (несколько шаблонов)" };
            AddIsa51(type, 910001, "BOOL", "Системная", "A", "Пуск", "FALSE");
            AddIsa51(type, 910002, "BOOL", "Системная", "B", "Стоп", "FALSE");
            AddIsa51(type, 910003, "BOOL", "Системная", "C", "Авария", "FALSE");
            var adr = Template60(type, 40001, "ADR", 910001, 0, 0);
            var ad3 = Template60(type, 40002, "AD3", 910002, 200, 100);
            var hlb = Template60(type, 40003, "HLB", 910003, 500, 300);

            var catalog = new ScadaLibraryCatalog { FormatVersion = "29", SectionText = "ТЕХ.ОБЪЕКТЫ" };
            var group = new ScadaLibraryGroup { Id = 2040, Name = "ПЗА" };
            group.Types.Add(type);
            catalog.Groups.Add(group);
            catalog.Types.Add(type);
            catalog.Templates.Add(adr);
            catalog.Templates.Add(ad3);
            catalog.Templates.Add(hlb);
            return catalog;
        }

        /// <summary>Строка перечня F165: классификатор по умолчанию — SAI1000-01R (последний
        /// сегмент USERGROUP), описание — ключ объединения.</summary>
        private static ScadaTechObjectRow Row60(string marka, string template, string disc = "1120-PZIA-22104",
            string controller = "1000_D_SC_B03_2",
            string userGroup = @"[ВСЕ]\РСУ\EBSM\SAI1000-01R", string name = "")
        {
            string rowName = name.Length > 0 ? name : "ПЗА " + marka;
            return new ScadaTechObjectRow
            {
                Mode = "TEHOBJ",
                Marka = marka,
                ObjType = "PZIA_v2",
                Name = rowName,
                Disc = disc,
                Kks = rowName,
                UserGroup = userGroup,
                PlcName = controller,
                Template = "PZIA_v2|" + template
            };
        }

        /// <summary>Три строки одного ключа «1120-PZIA-22104» с РАЗНЫМИ шаблонами (ADR/AD3/HLB):
        /// база, …_main, …_reserve — пример заказчика.</summary>
        private static ScadaTechObjectRow[] Rows60Default() => new[]
        {
            Row60("_1120_PZIA_22104", "ADR", name: "ПЗА ADR"),
            Row60("_1120_PZIA_22104_main", "AD3", name: "ПЗА AD3"),
            Row60("_1120_PZIA_22104_reserve", "HLB", name: "ПЗА HLB")
        };

        /// <summary>Правило F165 по классификатору SAI1000-01R (по умолчанию включено, горизонтально).</summary>
        private static ScadaPouMergeRule Rule60(bool enabled = true, string layout = ScadaInstanceLayout.Horizontal,
            string order = "", string cap = "0", string keyField = ScadaPouMergeKeyField.Disc) => new()
        {
            Classifier = "SAI1000-01R",
            Enabled = enabled,
            Layout = layout,
            KeyField = keyField,
            Order = order,
            CapPerPouText = cap
        };

        /// <summary>Настройки F165: общие параметры F154 + одно правило объединения.</summary>
        private static ScadaPouGenSettings Settings60(ScadaPouMergeRule? rule = null,
            string layout = ScadaInstanceLayout.Horizontal)
        {
            var settings = Settings51();
            settings.InstanceLayout = layout;
            settings.MergeRules = ScadaPouMergeRule.SerializeAll(rule == null
                ? Array.Empty<ScadaPouMergeRule>()
                : new[] { rule });
            return settings;
        }

        private static XElement? FirstPou60(ScadaPouBuildOutput output) =>
            output.Files.Count == 0
                ? null
                : Parse51(output.Files[0].Xml).Root?.Descendants("OnePOU").FirstOrDefault();

        private static int IntAttr60(XElement? element, string attribute) =>
            int.TryParse((string?)element?.Attribute(attribute) ?? "", out int v) ? v : int.MinValue;

        /// <summary>Блок по Info карточки (Info = марка + PREFIX): так видно, чей это сегмент.</summary>
        private static XElement? BlockByInfo60(XElement? pou, string info) =>
            pou?.Descendants("Block").FirstOrDefault(b => (string?)b.Attribute("Info") == info);

        private static int BlockX60(XElement? block) => IntAttr60(block?.Element("Graphics"), "X");

        private static int BlockY60(XElement? block) => IntAttr60(block?.Element("Graphics"), "Y");

        /// <summary>Правило F165: классификатор берётся из USERGROUP (последний сегмент), маски и
        /// подстрока, признак (Описание по умолчанию) — часть 1.</summary>
        private static void RuleChecks60()
        {
            Check(ScadaPouMergeRule.ClassifierOf(@"[ВСЕ]\ПАЗ\EBSM\SAI1000-01R") == "SAI1000-01R",
                "F165: классификатор — последний сегмент USERGROUP (SAI1000-01R)");
            Check(ScadaPouMergeRule.ClassifierPathOf(@"[ВСЕ]\ПАЗ\EBSM\SAI1000-01R") == @"ПАЗ\EBSM\SAI1000-01R",
                "F165: полный путь классификатора без корня «[ВСЕ]»");
            Check(ScadaPouMergeRule.ClassifierOf("") == "" &&
                  ScadaPouMergeRule.ClassifierOf(@"[ВСЕ]") == "[ВСЕ]",
                "F165: пустой USERGROUP — пустой классификатор (объединять нечего)");

            var rule = Rule60(layout: ScadaInstanceLayout.Vertical);
            Check(rule.Layout == ScadaInstanceLayout.Vertical && rule.KeyField == ScadaPouMergeKeyField.Disc &&
                  rule.KeyFieldTitle.StartsWith("Описание", StringComparison.Ordinal) &&
                  rule.EffectiveLayout == ScadaInstanceLayout.Vertical && rule.IsActive,
                $"F165: правило — Описание (DISC), раскладка «{rule.EffectiveLayout}»");
            Check(rule.Matches(@"[ВСЕ]\РСУ\EBSM\SAI1000-01R") && rule.Matches(@"[Все]\ПАЗ\EBSM\sai1000-01r") &&
                  rule.Matches(@"ПАЗ\EBSM\SAI1000-01R-OLD") && !rule.Matches(@"[ВСЕ]\РСУ\EBSM\OTHER-1"),
                "F165: классификатор сравнивается без учёта регистра, по сегменту, полному пути и подстроке");
            var masked = Rule60();
            masked.Classifier = "SAI1000*";
            var shortPattern = Rule60();
            shortPattern.Classifier = "1000-01";
            Check(masked.Matches(@"[ВСЕ]\ПАЗ\EBSM\SAI1000-01R") &&
                  masked.Matches(@"SAI1000-02") && !masked.Matches(@"DVG0033-01") &&
                  shortPattern.Matches(@"[ВСЕ]\ПАЗ\EBSM\SAI1000-01R"),
                "F165: маска «*» и подстрока в классификаторе правила");
            Check(ScadaPouMergeRule.MaskMatch("ADR?", "ADR1") && !ScadaPouMergeRule.MaskMatch("ADR?", "ADR12") &&
                  ScadaPouMergeRule.MaskMatch("*22104*", "_1120_PZIA_22104_main"),
                "F165: MaskMatch — «?» один символ, «*» любое число символов");

            var baseRow = Row60("_1120_PZIA_22104", "ADR", name: "ПЗА ADR");
            baseRow.Name = "1120-PZIA-22104";
            Check(rule.KeyOf(baseRow) == "1120-PZIA-22104" &&
                  Rule60(keyField: ScadaPouMergeKeyField.Name).KeyOf(baseRow) == "1120-PZIA-22104" &&
                  Rule60(keyField: ScadaPouMergeKeyField.Kks).KeyOf(baseRow) == "ПЗА ADR" &&
                  Rule60(keyField: ScadaPouMergeKeyField.Marka).KeyOf(baseRow) == "_1120_PZIA_22104" &&
                  rule.KeyOf(Row60("_X", "ADR", disc: "  ")) == "",
                "F165: признак — Описание/Наименование/ККС/Марка; пустое значение не объединяется");
        }

        /// <summary>Правило F165 — часть 2: порядок «main;reserve», разбор/запись строки настройки,
        /// проверка значений.</summary>
        private static void RuleStorageChecks60()
        {
            var ordered = Rule60(order: "main;reserve");
            Check(ordered.OrderIndexOf(Row60("_1120_PZIA_22104_main", "AD3")) == 0 &&
                  ordered.OrderIndexOf(Row60("_1120_PZIA_22104_reserve", "HLB")) == 1 &&
                  ordered.OrderIndexOf(Row60("_1120_PZIA_22104", "ADR")) == ScadaPouMergeRule.NoOrder &&
                  Rule60().OrderIndexOf(Row60("_1120_PZIA_22104_main", "AD3")) == ScadaPouMergeRule.NoOrder,
                "F165: порядок — подстрока марки задаёт позицию (main=0, reserve=1), остальные — порядок таблицы");

            string text = ScadaPouMergeRule.SerializeAll(new[]
            {
                Rule60(order: "main;reserve"),
                new ScadaPouMergeRule
                {
                    Classifier = "DVG0033-01", Enabled = false, Layout = ScadaInstanceLayout.Vertical,
                    KeyField = ScadaPouMergeKeyField.Name, CapPerPouText = "4"
                }
            });
            var warnings = new List<string>();
            var parsed = ScadaPouMergeRule.ParseList(text + "\r\n|1|Горизонтально", warnings);
            Check(parsed.Count == 2 && warnings.Count == 1 &&
                  warnings[0].StartsWith("F165", StringComparison.Ordinal),
                $"F165: разбор правил — 2 строки, мусор в предупреждениях ({string.Join("; ", warnings)})");
            Check(parsed[0].Classifier == "SAI1000-01R" && parsed[0].Enabled &&
                  parsed[0].Layout == ScadaInstanceLayout.Horizontal && parsed[0].Order == "main;reserve" &&
                  parsed[1].Classifier == "DVG0033-01" && !parsed[1].Enabled &&
                  parsed[1].Layout == ScadaInstanceLayout.Vertical &&
                  parsed[1].KeyField == ScadaPouMergeKeyField.Name && parsed[1].CapPerPou == 4 &&
                  parsed[0].ToSettingText() == "SAI1000-01R|1|Горизонтально|DISC|main;reserve|0",
                $"F165: поля правила читаются и пишутся строкой «{parsed[0].ToSettingText()}»");
            var shortLine = ScadaPouMergeRule.ParseList("SAI1000-01R");
            Check(shortLine.Count == 1 && shortLine[0].Enabled &&
                  shortLine[0].Layout == ScadaInstanceLayout.Horizontal &&
                  shortLine[0].KeyField == ScadaPouMergeKeyField.Disc,
                "F165: короткая запись «только классификатор» — правило включено, остальное по умолчанию");
            Check(ScadaPouMergeRule.ParseList("SAI1000-01R|1|Горизонтально|DISC|main|0\r\nSAI1000-01R|0").Count == 1,
                "F165: одно правило на классификатор (повтор заменяет предыдущее)");
            Check(ScadaPouMergeRule.SerializeAll(null) == "" &&
                  ScadaPouMergeRule.SerializeAll(new[] { new ScadaPouMergeRule() }) == "",
                "F165: правила без классификатора в настройку не пишутся");

            var bad = new ScadaPouMergeRule { Classifier = "A|B", CapPerPouText = "xx" };
            var problems = bad.Validate();
            Check(problems.Count == 2 && problems.Any(p => p.Contains("символ «|»")) &&
                  problems.Any(p => p.Contains("не число")),
                $"F165: проверка правила — «|» в классификаторе и нечисловое «объектов в POU» ({problems.Count})");
            Check(new ScadaPouMergeRule().Validate().Any(p => p.Contains("не задан классификатор")),
                "F165: пустой классификатор — проблема правила (видно в сводке вкладки)");
            Check(ScadaPouMergeRule.Find(new[] { Rule60(enabled: false), Rule60() }, @"[ВСЕ]\ПАЗ\EBSM\SAI1000-01R") != null,
                "F165: Find берёт первое ВКЛЮЧЁННОЕ правило, подходящее строке");
        }

        /// <summary>План F165: строки разных шаблонов одного классификатора — одна merged-группа
        /// и один POU; базовая линия без правила, выключенное правило, другой классификатор,
        /// разные контроллеры, «Объектов в POU», пустой признак, правило без строк.</summary>
        private static void PlanChecks60()
        {
            var catalog = Catalog60();
            var settings = Settings60(Rule60());
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), settings);
            Check(plan.Groups.Count == 1 && plan.Groups[0].IsMerged &&
                  plan.Groups[0].Classifier == "SAI1000-01R" && plan.Groups[0].TemplateCount == 3 &&
                  plan.Groups[0].TemplateKey == "merge:SAI1000-01R",
                $"F165: три строки разных шаблонов — ОДНА объединённая группа ({plan.Groups[0]})");
            Check(plan.RowsMerged == 3 && plan.MergedPouCount == 1 && plan.PouCount == 1 &&
                  plan.MergeSummary.Contains("объединение", StringComparison.Ordinal),
                $"F165: план — строк 3 → POU 1 ({plan.Summary})");
            Check(plan.Groups[0].Settings != null &&
                  plan.Groups[0].Settings!.InstanceLayout == ScadaInstanceLayout.Horizontal &&
                  plan.Groups[0].Entries.All(e => e.MergeKey == "1120-PZIA-22104") &&
                  plan.Groups[0].Entries.All(e => e.Classifier == "SAI1000-01R"),
                "F165: раскладка правила попала в настройки группы, ключ/классификатор — в строках");

            var plain = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), Settings60(null));
            Check(plain.Groups.Count == 3 && plain.PouCount == 3 && plain.RowsMerged == 0 &&
                  plain.MergeSummary.Length == 0 && plain.Groups.All(g => !g.IsMerged),
                $"F165: без правила — прежнее поведение: 3 группы по шаблонам, 3 POU ({plain.Summary})");
            var off = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), Settings60(Rule60(enabled: false)));
            Check(off.Groups.Count == 3 && off.PouCount == 3 && off.RowsMerged == 0,
                "F165: выключенное правило ничего не объединяет (поведение 1.76)");

            var mixedRows = Rows60Default().Concat(new[]
            {
                Row60("_OTHER_1", "ADR", disc: "OTHER-OBJECT", userGroup: @"[ВСЕ]\РСУ\EBSM\OTHER-1")
            }).ToArray();
            var mixed = ScadaPouObjectService.BuildPlan(catalog, mixedRows, settings);
            Check(mixed.Groups.Count == 2 && mixed.RowsMerged == 3 && mixed.PouCount == 2 &&
                  mixed.Groups.Any(g => g.IsMerged) && mixed.Groups.Any(g => !g.IsMerged),
                $"F165: другой классификатор — обычный POU рядом с объединённым ({mixed.Summary})");

            var twoControllers = new[]
            {
                Row60("_1120_PZIA_22104", "ADR", controller: "PLC1"),
                Row60("_1120_PZIA_22104_main", "AD3", controller: "PLC2")
            };
            var byController = ScadaPouObjectService.BuildPlan(catalog, twoControllers, settings);
            Check(byController.Groups.Count == 2 && byController.MergedPouCount == 2 &&
                  byController.Groups.All(g => g.IsMerged),
                $"F165: объединение не смешивает контроллеры — 2 группы/2 POU ({byController.Summary})");

            var capped = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), Settings60(Rule60(cap: "2")));
            Check(capped.PouCount == 2 && capped.MergedPouCount == 2,
                $"F165: «Объектов в POU» 2 режет ключ из 3 строк на 2 POU ({capped.Summary})");

            var emptyRows = new[]
            {
                Row60("_1120_PZIA_22104", "ADR", disc: ""),
                Row60("_1120_PZIA_22104_main", "AD3", disc: ""),
                Row60("_1120_PZIA_22104_reserve", "HLB", disc: "")
            };
            var emptyKey = ScadaPouObjectService.BuildPlan(catalog, emptyRows, settings);
            Check(emptyKey.RowsMerged == 0 && emptyKey.Groups.Count == 3 && emptyKey.PouCount == 3 &&
                  emptyKey.Warnings.Any(w => w.Contains("пустой признак объединения", StringComparison.Ordinal)),
                "F165: пустое «Описание» не объединяется — строки собраны обычными POU (с предупреждением)");

            var noRows = Settings60(new ScadaPouMergeRule { Classifier = "НЕТ-ТАКОГО", Enabled = true });
            var noMatch = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), noRows);
            Check(noMatch.RowsMerged == 0 &&
                  noMatch.Warnings.Any(w => w.Contains("подходящих", StringComparison.Ordinal)),
                "F165: включённое правило без подходящих строк — предупреждение (видно опечатку)");

            var singles = new[]
            {
                Row60("_A1", "ADR", disc: "KEY-1"),
                Row60("_A2", "AD3", disc: "KEY-1"),
                Row60("_B1", "HLB", disc: "KEY-2")
            };
            var singleKey = ScadaPouObjectService.BuildPlan(catalog, singles, settings);
            Check(singleKey.MergedPouCount == 2 &&
                  singleKey.Warnings.Any(w => w.Contains("ключей из одной строки", StringComparison.Ordinal)),
                $"F165: ключ из одной строки — POU без объединения и предупреждение ({singleKey.Summary})");
        }

        /// <summary>Сборка F165: один файл «Контроллер_Объединенные_Классификатор_1.xml», один POU
        /// с блоками ВСЕХ трёх шаблонов, карточки своих строк с общим KLPath, уникальные ID, аудит.</summary>
        private static void BuildChecks60()
        {
            var catalog = Catalog60();
            var settings = Settings60(Rule60());
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1 && output.PouCount == 1 && output.InstanceCount == 3 &&
                  output.Files[0].FileName == "1000_D_SC_B03_2_Объединенные_SAI1000-01R_1.xml",
                $"F165: файл объединённого POU — «{(output.Files.Count > 0 ? output.Files[0].FileName : "")}»");
            Check(output.BlockCount == 3 && output.PrimCount == 3 && output.CardCount == 3,
                $"F165: счётчики — 3 блока (по одному из ADR/AD3/HLB), 3 подписи, 3 карточки ({output.Summary})");
            var pou = FirstPou60(output);
            Check((string?)pou?.Attribute("NAME") == "1120-PZIA-22104",
                $"F165: имя объединённого POU по умолчанию — ключ объединения ({(string?)pou?.Attribute("NAME")})");
            var blocks = pou?.Descendants("Block").ToList() ?? new List<XElement>();
            Check(blocks.Select(b => (string?)b.Attribute("Info")).SequenceEqual(new[]
                  {
                      "_1120_PZIA_22104A", "_1120_PZIA_22104_mainB", "_1120_PZIA_22104_reserveC"
                  }),
                $"F165: в POU блоки всех трёх шаблонов, порядок — строки таблицы ({string.Join(", ", blocks.Select(b => (string?)b.Attribute("Info")))})");
            Check(blocks.Select(b => (string?)b.Attribute("T11ID")).Distinct().Count() == 3 &&
                  pou!.Descendants("Block").Select(b => (string?)b.Element("Params")?.Attribute("cardId"))
                      .Distinct().Count() == 3,
                "F165: T11ID и cardId блоков уникальны в объединённом POU");

            var root = Parse51(output.Files[0].Xml).Root!;
            var cards = root.Element("ISACARDSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(cards.Count == 3 &&
                  cards.Select(c => (string?)c.Attribute("ID")).Distinct().Count() == 3 &&
                  cards.All(c => ((string?)c.Attribute("KLPath") ?? "").Replace("\b", "␈") == "РСУ␈EBSM␈SAI1000-01R"),
                $"F165: карточки трёх строк — 3 записи, KLPath = классификатор SAI1000-01R ({cards.Count})");
            Check(cards.Any(c => (string?)c.Attribute("Info") == "_1120_PZIA_22104A") &&
                  cards.Any(c => (string?)c.Attribute("Info") == "_1120_PZIA_22104_mainB") &&
                  cards.Any(c => (string?)c.Attribute("Name") == "ПЗА HLB Авария"),
                "F165: у карточек свои марки и наименования строк (Info = марка + PREFIX, Name = Наименование + DISC)");

            var audit = ScadaCardAuditService.Audit(("F165", output.Files[0].Xml.Replace("\b", "")));
            Check(audit.Ok && audit.Cards == 3 && audit.Blocks == 3,
                $"F165: аудит карточек объединённого POU без ошибок ({audit.Summary}; {string.Join("; ", audit.Errors.Take(3))})");
            Check(output.Warnings.Any(w => w.Contains("объединены объекты 3 шаблонов", StringComparison.Ordinal)),
                "F165: предупреждение сообщает, что на одном POU объекты нескольких шаблонов");
            Check(output.Warnings.All(w => !w.Contains("больше шага ID", StringComparison.Ordinal)),
                "F165: при обычном шаге ID предупреждения о переполнении нет");

            var again = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(again.Files.Count == 1 && again.Files[0].Xml == output.Files[0].Xml,
                "F165: повторная сборка даёт тот же XML (детерминизм)");

            var named = Settings60(Rule60());
            named.PouNameTemplate = "{Ключ}_{Классификатор}";
            var namedOutput = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), named), named);
            Check((string?)FirstPou60(namedOutput)?.Attribute("NAME") == "1120-PZIA-22104_SAI1000-01R",
                $"F165: токены {{Ключ}} и {{Классификатор}} в шаблоне имени POU " +
                $"({(string?)FirstPou60(namedOutput)?.Attribute("NAME")})");
            Check(ScadaPouNameRules.TokensHint.Contains("{Ключ}") &&
                  ScadaPouNameRules.TokensHint.Contains("{Классификатор}"),
                "F165: подсказка токенов содержит {Ключ} и {Классификатор}");

            var stride = Settings60(Rule60());
            stride.IdStride = 2;
            var strideOutput = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), stride), stride);
            Check(strideOutput.Warnings.Any(w => w.Contains("больше шага ID", StringComparison.Ordinal)),
                "F165: карточек больше шага ID — предупреждение о возможных коллизиях ID");
        }

        /// <summary>Раскладка F165: «Горизонтально» — следующий сегмент сдвинут на ширину
        /// предыдущего + зазор, «Вертикально» — на высоту; страница растёт по фактическим габаритам.</summary>
        private static void LayoutChecks60()
        {
            var catalog = Catalog60();
            string baseInfo = "_1120_PZIA_22104A";
            string mainInfo = "_1120_PZIA_22104_mainB";
            string reserveInfo = "_1120_PZIA_22104_reserveC";

            var h = Settings60(Rule60(layout: ScadaInstanceLayout.Horizontal));
            h.PouWidth = 100;
            h.PouHeight = 100;
            var horizontal = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), h), h);
            var hp = FirstPou60(horizontal);
            var hBase = BlockByInfo60(hp, baseInfo);
            var hMain = BlockByInfo60(hp, mainInfo);
            var hReserve = BlockByInfo60(hp, reserveInfo);
            Check(BlockX60(hBase) == 0 && BlockX60(hMain) == 140 && BlockX60(hReserve) == 280 &&
                  BlockY60(hBase) == 0 && BlockY60(hMain) == 0 && BlockY60(hReserve) == 0,
                $"F165: «Горизонтально» — X: 0 → 140 (40+100) → 280, сегменты выровнены по верху " +
                $"({BlockX60(hBase)}, {BlockX60(hMain)}, {BlockX60(hReserve)}; Y " +
                $"{BlockY60(hBase)}, {BlockY60(hMain)}, {BlockY60(hReserve)})");
            var hParams = hp?.Element("PARAMS");
            Check((string?)hParams?.Attribute("WIDTH") == "320" && (string?)hParams?.Attribute("HEIGHT") == "100",
                $"F165: страница объединённого POU по фактическим габаритам — " +
                $"{(string?)hParams?.Attribute("WIDTH")}×{(string?)hParams?.Attribute("HEIGHT")} (ожидалось 320×100)");

            var v = Settings60(Rule60(layout: ScadaInstanceLayout.Vertical), ScadaInstanceLayout.Vertical);
            v.PouWidth = 100;
            v.PouHeight = 100;
            var vertical = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), v), v);
            var vp = FirstPou60(vertical);
            var vBase = BlockByInfo60(vp, baseInfo);
            var vMain = BlockByInfo60(vp, mainInfo);
            var vReserve = BlockByInfo60(vp, reserveInfo);
            Check(BlockY60(vBase) == 0 && BlockY60(vMain) == 144 && BlockY60(vReserve) == 288 &&
                  BlockX60(vBase) == 0 && BlockX60(vMain) == 0 && BlockX60(vReserve) == 0,
                $"F165: «Вертикально» — Y: 0 → 144 (44+100) → 288, сегменты выровнены по левому краю " +
                $"({BlockY60(vBase)}, {BlockY60(vMain)}, {BlockY60(vReserve)}; X " +
                $"{BlockX60(vBase)}, {BlockX60(vMain)}, {BlockX60(vReserve)})");
            var vParams = vp?.Element("PARAMS");
            Check((string?)vParams?.Attribute("WIDTH") == "100" && (string?)vParams?.Attribute("HEIGHT") == "332",
                $"F165: вертикальная раскладка растит страницу по фактическим габаритам " +
                $"({(string?)vParams?.Attribute("WIDTH")}×{(string?)vParams?.Attribute("HEIGHT")}, ожидалось 100×332)");

            var fixedPage = Settings60(Rule60(layout: ScadaInstanceLayout.Horizontal));
            fixedPage.AutoGrowPage = false;
            fixedPage.PouWidth = 100;
            fixedPage.PouHeight = 100;
            var fixedOutput = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), fixedPage), fixedPage);
            Check((string?)FirstPou60(fixedOutput)?.Element("PARAMS")?.Attribute("WIDTH") == "100" &&
                  fixedOutput.Warnings.Any(w => w.Contains("не хватает", StringComparison.Ordinal)),
                "F165: без «Страница под раскладку» — размеры из настроек и предупреждение о выходе за страницу");
        }

        /// <summary>Порядок F165: по умолчанию — порядок строк перечня; «main;reserve» ставит
        /// совпавшие строки вперёд, остальные идут после в порядке таблицы.</summary>
        private static void OrderChecks60()
        {
            var catalog = Catalog60();
            var plain = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(), Settings60(Rule60()));
            Check(plain.Groups[0].Entries.Select(e => e.Marka).SequenceEqual(new[]
                  {
                      "_1120_PZIA_22104", "_1120_PZIA_22104_main", "_1120_PZIA_22104_reserve"
                  }),
                $"F165: без «Порядок» строки POU идут в порядке перечня " +
                $"({string.Join(", ", plain.Groups[0].Entries.Select(e => e.Marka))})");

            var ordered = ScadaPouObjectService.BuildPlan(catalog, Rows60Default(),
                Settings60(Rule60(order: "main;reserve")));
            Check(ordered.Groups[0].Entries.Select(e => e.Marka).SequenceEqual(new[]
                  {
                      "_1120_PZIA_22104_main", "_1120_PZIA_22104_reserve", "_1120_PZIA_22104"
                  }),
                $"F165: «Порядок main;reserve» — сначала main, затем reserve, остальные после " +
                $"({string.Join(", ", ordered.Groups[0].Entries.Select(e => e.Marka))})");
            var orderedOutput = ScadaPouFileBuilder.Build(catalog, ordered,
                Settings60(Rule60(order: "main;reserve")));
            var pou = FirstPou60(orderedOutput);
            Check(pou?.Descendants("Block").Select(b => (string?)b.Attribute("Info")).SequenceEqual(new[]
                  {
                      "_1120_PZIA_22104_mainB", "_1120_PZIA_22104_reserveC", "_1120_PZIA_22104A"
                  }) == true,
                "F165: порядок сегментов в XML совпадает с настройкой «Порядок» (T11ID идут по сегментам)");
        }

        /// <summary>Крайние случаи F165: несколько ключей классификатора (POU на ключ, пагинация
        /// «POU в файле»), коды вставки F163 для объединённого POU.</summary>
        private static void EdgeCaseChecks60()
        {
            var catalog = Catalog60();
            var rows = new[]
            {
                Row60("_1120_PZIA_22104", "ADR"),
                Row60("_1120_PZIA_22104_main", "AD3"),
                Row60("_1120_PZIA_22200", "HLB", disc: "1120-PZIA-22200"),
                Row60("_1120_PZIA_22200_main", "ADR", disc: "1120-PZIA-22200")
            };
            var settings = Settings60(Rule60());
            var plan = ScadaPouObjectService.BuildPlan(catalog, rows, settings);
            Check(plan.MergedPouCount == 2 && plan.PouCount == 2,
                $"F165: два ключа классификатора — 2 объединённых POU ({plan.Summary})");
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            var names = Parse51(output.Files[0].Xml).Root!.Descendants("OnePOU")
                .Select(p => (string?)p.Attribute("NAME")).ToList();
            Check(output.Files.Count == 1 && string.Join("|", names) == "1120-PZIA-22104|1120-PZIA-22200",
                $"F165: в одном файле два POU по ключам ({string.Join(" | ", names)})");
            Check(output.ClipboardPous.Count == 2 &&
                  output.ClipboardPous.All(c => c.Text.StartsWith(ScadaPouFileBuilder.ClipboardPrefix,
                      StringComparison.Ordinal)) &&
                  output.ClipboardPous[0].BlockCount == 2 && output.ClipboardPous[1].BlockCount == 2,
                "F165: коды вставки F163 собираются по объединённым POU (по .txt на POU)");

            var paged = Settings60(Rule60());
            paged.PouPerFile = 1;
            var pagedOutput = ScadaPouFileBuilder.Build(catalog,
                ScadaPouObjectService.BuildPlan(catalog, rows, paged), paged);
            Check(pagedOutput.Files.Count == 2 && pagedOutput.PouCount == 2,
                $"F165: пагинация «POU в файле» 1 — 2 файла ({pagedOutput.Summary})");
        }

        /// <summary>Настройки F165 в базе (ключ Pou.MergeRules, многострочное значение).</summary>
        private static void MergeSettingsChecks60()
        {
            Check(ScadaPouObjectService.GenSettingKeys.Contains("MergeRules"),
                "F165: ключ Pou.MergeRules входит в набор настроек POU (SCADA_TEHOBJ_SETTINGS)");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var svc = new ScadaPouObjectService(db);
                svc.EnsureTables();
                var settings = new ScadaPouGenSettings
                {
                    MergeRules = "SAI1000-01R|1|Горизонтально|DISC|main;reserve|0\r\n" +
                                 "DVG0033-01|0|Вертикально|NAME||4"
                };
                svc.SaveGenSettings(settings);
                var load = svc.LoadGenSettings();
                var rules = ScadaPouMergeRule.ParseList(load.MergeRules);
                Check(load.MergeRules == settings.MergeRules && rules.Count == 2 &&
                      rules[0].Order == "main;reserve" &&
                      rules[1].Layout == ScadaInstanceLayout.Vertical &&
                      rules[1].KeyField == ScadaPouMergeKeyField.Name && rules[1].CapPerPou == 4,
                    $"F165: правила объединения сохранены и прочитаны из базы целиком ({rules.Count})");
                Check(new ScadaPouObjectService(db).LoadGenSettings().MergeRules == settings.MergeRules,
                    "F165: значение Pou.MergeRules читается после повторного открытия базы");
            }
            finally
            {
                DeleteDb(db);
            }
            Check(new ScadaPouObjectService(NewDbPath()).LoadGenSettings().MergeRules.Length == 0,
                "F165: без сохранённых настроек правил нет — прежнее поведение");
        }

        /// <summary>Интерфейс, версия и документация F165.</summary>
        private static void DocsChecks60()
        {
            string service = ReadRepoFile(@"IO_PJT\Services\ScadaPouObjectService.cs");
            Check(service.Contains("IsMerged") && service.Contains("MergeChunks") &&
                  service.Contains("MergeTemplateKey"),
                "F165: план поддерживает объединённые группы и нарезку по ключу");
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("BuildPouParts") && builder.Contains("LayoutInstances") &&
                  builder.Contains("PageSizeOfInstances"),
                "F165: сборщик раскладывает сегменты разных шаблонов и считает страницу по габаритам");
            string rules = ReadRepoFile(@"IO_PJT\Models\ScadaPouMergeRule.cs");
            Check(rules.Contains("ScadaPouMergeRule") && rules.Contains("ClassifierOf") &&
                  rules.Contains("MaskMatch"),
                "F165: правило объединения — отдельная модель с разбором настройки и масками");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("MergeRules") && vm.Contains("AddMergeRuleCommand") &&
                  vm.Contains("RefreshMergeRulesCounters"),
                "F165: окно хранит правила, считает прогноз и сохраняет их в параметрах POU");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Объединение на одном POU (F165)") && win.Contains("{Binding MergeRules}") &&
                  win.Contains("MergeKeyFieldOptions") && win.Contains("AddMergeRuleCommand"),
                "F165: вкладка «Объединение на одном POU (F165)» — правила, признак и раскладка");
            Check(AppInfo.Version == "1.77", $"F165: версия программы 1.77 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F165"), "F165: ТЗ дополнено пунктом F165");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F165"), "F165: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F165"),
                "F165: AI_SPEC описывает объединение разных шаблонов на одном POU");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F165"),
                "F165: руководство пользователя описывает объединение на одном POU");
        }








    }
}
