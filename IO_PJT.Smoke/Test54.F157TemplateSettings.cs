using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 54. F157: параметры POU по шаблонам =====

        /// <summary>F157: настройки POU задавались только глобально («Марок на POU», имя POU,
        /// раскладка, страница) — разные шаблоны требуют разного (у одного 4 марки в POU, у
        /// другого 1; у одного своё имя и страница). Проверяется: наследование «общие → по
        /// шаблону», хранение в SCADA_POU_TEMPLATE_SETTINGS, сборка по эффективным настройкам
        /// группы, совместимость с 1.69 (без переопределений), валидация значений, окно и ТЗ.</summary>
        private static void Test54_F157TemplateSettings()
        {
            Log("=== Тест 54: F157 — параметры POU по шаблонам (общие + переопределения) ===");
            InheritanceChecks54();
            DbRoundTripChecks54();
            GenerationChecks54();
            CompatibilityChecks54();
            ValidationChecks54();
            DocsAndUiChecks54();
        }

        /// <summary>Синтетическая библиотека с ДВУМЯ шаблонами одного типа (DVG0033 и DVG0033_A):
        /// на них проверяется независимая настройка «марок в POU» и имени POU.</summary>
        private static ScadaLibraryCatalog Catalog54()
        {
            var catalog = Catalog51();
            var first = catalog.Templates[0];
            var second = new ScadaLibraryTemplate
            {
                Id = first.Id + 1,
                Name = "DVG0033_A",
                OwnerTypeId = first.OwnerTypeId,
                OwnerTypeName = first.OwnerTypeName,
                Width = first.Width,
                Height = first.Height,
                Disc = first.Disc
            };
            foreach (var p in first.Primitives) second.Primitives.Add(p);
            catalog.Types[0].Templates.Add(second);
            catalog.Templates.Add(second);
            return catalog;
        }

        /// <summary>Строка перечня для шаблона (Марка + имя шаблона библиотеки).</summary>
        private static ScadaTechObjectRow Row54(string marka, string template)
        {
            var row = Row51(marka, "Насос " + marka);
            row.Template = template;
            return row;
        }

        private static ScadaTechObjectRow[] Rows54(string template, params string[] marks) =>
            marks.Select(m => Row54(m, template)).ToArray();

        /// <summary>Ключ шаблона «Тип|ID» синтетической библиотеки.</summary>
        private static string Key54(ScadaLibraryCatalog catalog, int index) =>
            ScadaPouObjectRules.TemplateKey(catalog.Templates[index].OwnerTypeName,
                catalog.Templates[index].Id);

        /// <summary>Наследование: общие «Pou.*» → эффективные настройки шаблона.</summary>
        private static void InheritanceChecks54()
        {
            var settings = Settings51();
            settings.InstancesPerPou = 1;
            settings.PouNameTemplate = "{Шаблон}_{№}";
            settings.PouWidth = 2000;
            settings.PouPerFile = 3;
            settings.AutoGrowPage = true;

            var over = new ScadaPouTemplateSettings
            {
                TemplateKey = "DVG_v2|20503",
                TemplateName = "DVG0033",
                OwnerTypeName = "DVG_v2",
                TemplateIdText = "20503",
                InstancesPerPouText = "4",
                AutoGrowPageText = "0",
                IncludeLabelsText = "0"
            };
            var eff = ScadaPouObjectService.EffectiveSettings(settings, over);
            Check(eff.InstancesPerPou == 4 && eff.PouNameTemplate == "{Шаблон}_{№}" &&
                  eff.PouPerFile == 3 && eff.PouWidth == 2000 && !eff.AutoGrowPage && !eff.IncludeLabels,
                "F157: эффективные настройки = общие + переопределения шаблона " +
                $"(N {eff.InstancesPerPou}, имя «{eff.PouNameTemplate}», POU в файле {eff.PouPerFile}, " +
                $"страница {eff.PouWidth}, подписи {eff.IncludeLabels})");
            Check(settings.InstancesPerPou == 1 && settings.AutoGrowPage && settings.IncludeLabels,
                "F157: общие настройки при наложении переопределений не меняются (копия)");

            var none = ScadaPouObjectService.EffectiveSettings(settings, null);
            Check(none.InstancesPerPou == 1 && none.PouNameTemplate == "{Шаблон}_{№}" &&
                  !ReferenceEquals(none, settings),
                "F157: без строки шаблона действия — полное наследование общих настроек");

            Check(over.IsOverridden && over.OverrideMark == "•" &&
                  over.OverrideSummary.Contains("марок в POU 4") &&
                  over.OverrideSummary.Contains("подписи: нет"),
                $"F157: строка помечается «свои» и описывает переопределения («{over.OverrideSummary}»)");
            var empty = new ScadaPouTemplateSettings();
            Check(!empty.IsOverridden && empty.OverrideMark.Length == 0 &&
                  empty.EffectiveInstancesPerPou == 1 &&
                  empty.OverrideSummary == "как в общих настройках",
                "F157: пустая строка — «как в общих настройках», N = 1");

            var clamp = new ScadaPouTemplateSettings { InstancesPerPouText = "100" };
            Check(ScadaPouObjectService.EffectiveSettings(settings, clamp).InstancesPerPou == 64,
                "F157: «марок в POU» вне 1…64 приводится к границе (100 → 64)");
            var bad = new ScadaPouTemplateSettings { InstancesPerPouText = "abc" };
            Check(ScadaPouObjectService.EffectiveSettings(settings, bad).InstancesPerPou == 1,
                "F157: нечисловое значение не ломает генерацию — остаётся общее N");
            var ids = new ScadaPouTemplateSettings
            {
                BasePouIdText = "30000", BasePouNumText = "500", BaseT11IdText = "40000000",
                BaseCardIdText = "950000", IdStrideText = "2000", PouHeightText = "4000"
            };
            var withIds = ScadaPouObjectService.EffectiveSettings(settings, ids);
            Check(withIds.BasePouId == 30000 && withIds.BasePouNum == 500 &&
                  withIds.BaseT11Id == 40000000 && withIds.BaseCardId == 950000 &&
                  withIds.IdStride == 2000 && withIds.PouHeight == 4000,
                "F157: свои базы ID шаблона накладываются (ID POU 30000, элементов 40000000, шаг 2000)");

            Check(ScadaPouObjectService.TemplateSettingKeys.Length == 19 &&
                  ScadaPouObjectService.TemplateSettingKeys.All(ScadaPouObjectService.GenSettingKeys.Contains),
                $"F157: переопределяемых ключей 19 (F161 добавил два флага подписей), все — из Pou.* " +
                $"({ScadaPouObjectService.TemplateSettingKeys.Length})");
            Check(ScadaPouObjectService.GenSettingKeys.Length == 31,
                "F157: набор общих ключей Pou.* — 28 ключей F157 + 2 ключа F161 + F165 «MergeRules» (31)");
        }

        /// <summary>Хранение: таблица SCADA_POU_TEMPLATE_SETTINGS — одна строка на шаблон,
        /// пустые поля «наследовать», полная замена при сохранении, удаление строки = сброс.</summary>
        private static void DbRoundTripChecks54()
        {
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                var svc = new ScadaPouObjectService(db);
                svc.EnsureTables();
                Check(creator.GetTableNames().Contains(Schema.ScadaPouTemplateSettingsTable),
                    $"F157: таблица {Schema.ScadaPouTemplateSettingsTable} создана");
                svc.SaveGenSettings(new ScadaPouGenSettings
                {
                    InstancesPerPou = 2,
                    PouNameTemplate = "{Марка}"
                });

                var rows = new List<ScadaPouTemplateSettings>
                {
                    new()
                    {
                        TemplateKey = "DVG_v2|20503", TemplateName = "DVG0033",
                        OwnerTypeName = "DVG_v2", TemplateIdText = "20503",
                        InstancesPerPouText = "4", PouNameTemplateText = "{Шаблон}_{№}",
                        InstanceLayoutText = "Сетка", InstanceColumnsText = "3",
                        InstanceGapXText = "77", InstanceGapYText = "88", AutoGrowPageText = "0",
                        PouWidthText = "3000", PouHeightText = "4000", PouPerFileText = "2",
                        IncludeLabelsText = "1", CoveredLabelsInBlockText = "1",
                        CoveredLabelsInCardBlocksText = "1", DropCoveredLabelsText = "0",
                        BasePouIdText = "30000", BasePouNumText = "500",
                        BaseT11IdText = "40000000", BaseCardIdText = "950000", IdStrideText = "2000"
                    },
                    new()
                    {
                        TemplateKey = "DVG_v2|20504", TemplateName = "DVG0033_A",
                        OwnerTypeName = "DVG_v2", TemplateIdText = "20504",
                        InstancesPerPouText = "1"
                    },
                    // строка без единого переопределения не пишется: наследование хранится
                    // отсутствием строки
                    new() { TemplateKey = "DVG_v2|99999", TemplateName = "пустая" }
                };
                int saved = svc.SaveTemplateSettings(rows);
                var load = svc.LoadTemplateSettings();
                Check(saved == 2 && load.Count == 2,
                    $"F157: сохранено строк {saved}, прочитано {load.Count} (строка без настроек не пишется)");

                var a = load.FirstOrDefault(r => r.TemplateKey == "DVG_v2|20503");
                Check(a != null &&
                      a.TemplateName == "DVG0033" && a.OwnerTypeName == "DVG_v2" && a.TemplateId == 20503 &&
                      a.InstancesPerPouText == "4" && a.PouNameTemplateText == "{Шаблон}_{№}" &&
                      a.InstanceLayoutText == "Сетка" && a.InstanceColumnsText == "3" &&
                      a.InstanceGapXText == "77" && a.InstanceGapYText == "88" &&
                      a.AutoGrowPageText == "0" && a.PouWidthText == "3000" && a.PouHeightText == "4000" &&
                      a.PouPerFileText == "2" && a.IncludeLabelsText == "1" &&
                      a.CoveredLabelsInBlockText == "1" && a.CoveredLabelsInCardBlocksText == "1" &&
                      a.DropCoveredLabelsText == "0" && a.BasePouIdText == "30000" &&
                      a.BasePouNumText == "500" && a.BaseT11IdText == "40000000" &&
                      a.BaseCardIdText == "950000" && a.IdStrideText == "2000",
                    "F157/F161: 19 переопределений шаблона сохранены и прочитаны без потерь");

                var one = svc.LoadTemplateSettings("DVG_v2|20504");
                Check(one != null && one.InstancesPerPouText == "1" &&
                      one.PouNameTemplateText.Length == 0 && one.PouWidthText.Length == 0,
                    "F157: чтение одного шаблона — только своё поле N, остальное наследуется");
                Check(svc.LoadTemplateSettings("DVG_v2|нет такого") == null,
                    "F157: параметров несохранённого шаблона нет (null — всё наследуется)");

                var global = svc.LoadGenSettings();
                Check(global.InstancesPerPou == 2 && global.PouNameTemplate == "{Марка}",
                    "F157: общие настройки Pou.* не затронуты сохранением параметров шаблонов");

                var map = ScadaPouObjectService.ByTemplateKey(load);
                Check(map.Count == 2 && map.ContainsKey("DVG_v2|20504"),
                    "F157: строки раскладываются по ключу «Тип|ID» для генерации");

                Check(svc.DeleteTemplateSettings(new[] { "DVG_v2|20503" }) == 1 &&
                      svc.LoadTemplateSettings().Count == 1,
                    "F157: сброс к общим настройкам удаляет строку шаблона из базы");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>Переопределения двух шаблонов синтетической библиотеки: у DVG0033 — 4 марки
        /// в POU, своё имя/страница/POU в файле и текст подписей в блок; у DVG0033_A — 2 марки,
        /// своё имя и БЕЗ подписей (общие настройки — 1 марка, имя = марка, подписи включены).</summary>
        private static Dictionary<string, ScadaPouTemplateSettings> Overrides54(ScadaLibraryCatalog catalog)
        {
            string keyA = Key54(catalog, 0);
            string keyB = Key54(catalog, 1);
            return new Dictionary<string, ScadaPouTemplateSettings>(StringComparer.OrdinalIgnoreCase)
            {
                [keyA] = new ScadaPouTemplateSettings
                {
                    TemplateKey = keyA, TemplateName = catalog.Templates[0].Name,
                    OwnerTypeName = catalog.Templates[0].OwnerTypeName,
                    TemplateIdText = catalog.Templates[0].Id.ToString(),
                    InstancesPerPouText = "4", PouNameTemplateText = "{Шаблон}_{№}",
                    AutoGrowPageText = "0", IncludeLabelsText = "1", CoveredLabelsInBlockText = "1",
                    CoveredLabelsInCardBlocksText = "1",
                    PouWidthText = "3000", PouHeightText = "2500", PouPerFileText = "1"
                },
                [keyB] = new ScadaPouTemplateSettings
                {
                    TemplateKey = keyB, TemplateName = catalog.Templates[1].Name,
                    OwnerTypeName = catalog.Templates[1].OwnerTypeName,
                    TemplateIdText = catalog.Templates[1].Id.ToString(),
                    InstancesPerPouText = "2", PouNameTemplateText = "{Марка}_A",
                    IncludeLabelsText = "0"
                }
            };
        }

        /// <summary>Строки перечня: 4 марки DVG0033 + 4 марки DVG0033_A.</summary>
        private static List<ScadaTechObjectRow> Rows54All() =>
            Rows54("DVG0033", "A1", "A2", "A3", "A4")
                .Concat(Rows54("DVG0033_A", "B1", "B2", "B3", "B4"))
                .ToList();

        /// <summary>Общие настройки прогона: 1 марка на POU, имя = марка, все POU в одном файле,
        /// подписи включены, страница 2000×2000 с авто-ростом — переопределения шаблонов
        /// должны перекрыть часть этих значений.</summary>
        private static ScadaPouGenSettings Settings54()
        {
            var settings = Settings51();
            settings.InstancesPerPou = 1;
            settings.PouNameTemplate = "";
            settings.PouPerFile = 0;
            settings.IncludeLabels = true;
            settings.AutoGrowPage = true;
            settings.PouWidth = 2000;
            settings.PouHeight = 2000;
            return settings;
        }

        /// <summary>Генерация: каждый шаблон собирается по СВОИМ настройкам (N, имя, страница,
        /// POU в файле, подписи) в одном прогоне; общие настройки — только для шаблонов без строки.</summary>
        private static void GenerationChecks54()
        {
            var catalog = Catalog54();
            // FCOM16 в синтетическом шаблоне создан 40×20 (по умолчанию AddPrim51), а в реальной
            // библиотеке это 180×360 — приводим размер к реальному и кладём ВНУТРЬ подпись-легенду:
            // на ней проверяется «текст подписей из-под блоков — в блок»
            var fcomBlock = catalog.Templates[0].Primitives.First(p => p.Id == 2226083);
            fcomBlock.W = 180;
            fcomBlock.H = 360;
            AddPrim51(catalog.Templates[0], 2226099, "1",
                "[TEXT]=Защита отключить;#FCOM.Стат. бит 9 - действует команда;#Управл. МЩУ;\n[FONTID]=0\n" +
                "[USERFONT]=8;Arial;0;0;\n[HINT]=\n[DELTAST]=2\n[LINEHEIGHT]=14", 0,
                drawType: 66, penParams: 81, brushColor: 15461355, x: 680, y: 65, w: 110, h: 315);
            var settings = Settings54();
            var overrides = Overrides54(catalog);

            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows54All(), settings, overrides);
            var groupA = plan.Groups.FirstOrDefault(g => g.TemplateName == "DVG0033");
            var groupB = plan.Groups.FirstOrDefault(g => g.TemplateName == "DVG0033_A");
            Check(groupA != null && groupB != null &&
                  groupA.InstancesPerPou == 4 && groupB.InstancesPerPou == 2 &&
                  groupA.Settings != null && groupB.Settings != null,
                $"F157: у групп свои настройки — DVG0033 {groupA?.InstancesPerPou} марок, " +
                $"DVG0033_A {groupB?.InstancesPerPou}");
            Check(plan.PouCount == 3 && plan.Summary.Contains("по шаблонам"),
                $"F157: 4+4 марки при N 4 и 2 — 3 POU ({plan.Summary})");

            // сборка идёт по настройкам групп плана — дополнительные аргументы не нужны
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 2 && output.PouCount == 3 && output.InstanceCount == 8,
                $"F157: файлов {output.Files.Count}, POU {output.PouCount}, экземпляров " +
                $"{output.InstanceCount} (у DVG0033 «POU в файле» = 1)");

            var names = new List<string>();
            var blocks = new List<int>();
            var pages = new List<(string W, string H)>();
            var labels = new List<int>();
            string blockTextA = "";
            foreach (var (_, xml) in output.Files)
            {
                var root = Parse51(xml).Root!;
                foreach (var pou in root.Descendants("OnePOU"))
                {
                    string name = (string?)pou.Attribute("NAME") ?? "";
                    names.Add(name);
                    blocks.Add(pou.Descendants("Block").Count());
                    labels.Add(pou.Element("GrObj")?.Elements("OnePrim").Count() ?? 0);
                    var pars = pou.Element("PARAMS");
                    pages.Add(((string?)pars?.Attribute("WIDTH") ?? "",
                        (string?)pars?.Attribute("HEIGHT") ?? ""));
                    if (name != "DVG0033_1") continue;
                    var fcom = pou.Descendants("Block").FirstOrDefault(b =>
                        (string?)b.Element("Graphics")?.Attribute("X") == "650" &&
                        (string?)b.Element("Graphics")?.Attribute("Y") == "50");
                    blockTextA = (string?)fcom?.Element("Params")?.Attribute("T11Text") ?? "";
                }
            }
            Check(string.Join("|", names) == "DVG0033_1|B1_A|B3_A",
                $"F157: имена POU по шаблонным правилам — {string.Join(" | ", names)}");

            int perInstance = catalog.Templates[0].Primitives
                .Count(p => !p.IsConnection && p.GroBjType != "1");
            Check(blocks.Count == 3 && blocks[0] == perInstance * 4 &&
                  blocks[1] == perInstance * 2 && blocks[2] == perInstance * 2,
                $"F157: в POU DVG0033 {blocks.ElementAtOrDefault(0)} блоков (4 экземпляра), " +
                $"DVG0033_A — {blocks.ElementAtOrDefault(1)} и {blocks.ElementAtOrDefault(2)} (по 2)");
            Check(pages.Count == 3 && pages[0] == ("3000", "2500") &&
                  pages[1].W == "2000" && pages[2].W == "2000",
                $"F157: страница DVG0033 — своя 3000×2500, DVG0033_A — общая ширина 2000 " +
                $"({string.Join("; ", pages.Select(p => p.W + "×" + p.H))})");
            Check(labels.Count == 3 && labels[0] > 0 && labels[1] == 0 && labels[2] == 0,
                $"F157: подписи — свой флаг у DVG0033 ({labels.ElementAtOrDefault(0)}) и выключение " +
                $"у DVG0033_A ({labels.ElementAtOrDefault(1)}, {labels.ElementAtOrDefault(2)})");
            Check(blockTextA.Contains("Управл. МЩУ", StringComparison.Ordinal),
                "F157: «текст подписей из-под блоков — в блок» действует только для своего шаблона " +
                $"({Shorten53(blockTextA)})");

            // тот же план, но полученный через словарь из строк базы (как в окне): результат тот же
            var fromRows = ScadaPouObjectService.ByTemplateKey(overrides.Values);
            var plan2 = ScadaPouObjectService.BuildPlan(catalog, Rows54All(), settings, fromRows);
            Check(plan2.PouCount == plan.PouCount &&
                  plan2.Groups.Sum(g => g.InstancesPerPou) == plan.Groups.Sum(g => g.InstancesPerPou),
                "F157: план одинаков для словаря строк базы и для коллекции окна (ключ «Тип|ID»)");
        }

        /// <summary>Совместимость: без переопределений генерация полностью повторяет 1.69
        /// (строка = POU, имя = марка), а план, собранный без переопределений, не меняется
        /// от того, передан ли словарь параметров на этапе сборки.</summary>
        private static void CompatibilityChecks54()
        {
            var catalog = Catalog54();
            var settings = Settings54();
            var plan = ScadaPouObjectService.BuildPlan(catalog, Rows54All(), settings);
            Check(plan.PouCount == 8 && plan.InstancesPerPou == 1 && plan.InstancesSummary.Length == 0 &&
                  !plan.Summary.Contains("по шаблонам"),
                $"F157: без переопределений — поведение 1.69: 8 марок = 8 POU ({plan.Summary})");

            List<string> NamesOf(ScadaPouBuildOutput built)
            {
                var list = new List<string>();
                foreach (var (_, xml) in built.Files)
                {
                    var root = Parse51(xml).Root!;
                    list.AddRange(root.Descendants("OnePOU")
                        .Select(p => (string?)p.Attribute("NAME") ?? ""));
                }
                return list;
            }

            var plain = ScadaPouFileBuilder.Build(catalog, plan, settings);
            var names = NamesOf(plain);
            Check(plain.PouCount == 8 &&
                  names.SequenceEqual(new[] { "A1", "A2", "A3", "A4", "B1", "B2", "B3", "B4" }),
                $"F157: имена POU = марки, 8 POU ({string.Join(" | ", names)})");

            var withArgs = ScadaPouFileBuilder.Build(catalog, plan, settings, Overrides54(catalog));
            Check(NamesOf(withArgs).SequenceEqual(names) && withArgs.PouCount == plain.PouCount,
                "F157: настройки групп плана приоритетнее аргумента сборки — план без переопределений не меняется");
        }

        /// <summary>Валидация значений и прогноз POU в строках таблицы.</summary>
        private static void ValidationChecks54()
        {
            var bad = new ScadaPouTemplateSettings
            {
                TemplateName = "DVG0033", InstancesPerPouText = "abc", InstanceColumnsText = "0",
                InstanceLayoutText = "Диагонально", IncludeLabelsText = "может"
            };
            var problems = bad.Validate();
            Check(problems.Any(p => p.Contains("не число")) &&
                  problems.Any(p => p.Contains("допустимо")) &&
                  problems.Any(p => p.Contains("раскладка")) &&
                  problems.Any(p => p.Contains("ожидается 1/0")),
                $"F157: валидация находит не число, границы, раскладку и 1/0 (замечаний {problems.Count}: " +
                string.Join("; ", problems.Take(3)) + ")");
            var many = new ScadaPouTemplateSettings
            {
                TemplateName = "DVG0033", InstancesPerPouText = "4",
                MarkaCount = 3, GlobalInstancesPerPou = 1
            };
            Check(many.Validate().Any(p => p.Contains("часть экземпляров будет пустой")),
                "F157: предупреждение «марок в POU больше, чем марок шаблона»");
            var ok = new ScadaPouTemplateSettings
            {
                TemplateName = "DVG0033", InstancesPerPouText = "4", MarkaCount = 4,
                GlobalInstancesPerPou = 1, IncludeLabelsText = "0", InstanceLayoutText = "Сетка"
            };
            Check(ok.Validate().Count == 0,
                $"F157: корректная строка — без замечаний ({ok.Validate().Count})");

            var row = new ScadaPouTemplateSettings
            {
                InstancesPerPouText = "4", MarkaCount = 10, GlobalInstancesPerPou = 2
            };
            Check(row.PouCountText == "3" && row.GlobalPouCountText == "5" &&
                  row.EffectiveInstancesPerPou == 4,
                $"F157: прогноз POU «свои {row.PouCountText} (по 4) / общие {row.GlobalPouCountText} (по 2)»");
            var inherit = new ScadaPouTemplateSettings { MarkaCount = 10, GlobalInstancesPerPou = 5 };
            Check(inherit.PouCountText == "2" && inherit.GlobalPouCountText == "2",
                "F157: без своего N прогноз совпадает с общим (10 марок по 5 — 2 POU)");
        }

        /// <summary>Схема, окно, версия и документация F157.</summary>
        private static void DocsAndUiChecks54()
        {
            Check(ReadRepoFile(@"IO_PJT\Data\Schema.cs").Contains("ScadaPouTemplateSettingsTable") &&
                  ReadRepoFile(@"IO_PJT\Services\TableCreator.cs").Contains("ScadaPouTemplateSettingsTable"),
                "F157: таблица параметров по шаблонам создаётся вместе со служебными");
            Check(ReadRepoFile(@"IO_PJT\Services\SchemaDescriptions.cs")
                      .Contains("Параметры POU по шаблонам библиотеки"),
                "F157: таблица и колонки описаны в Access (SchemaDescriptions)");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("TemplateSettings") && vm.Contains("SaveTemplateSettingsCommand") &&
                  vm.Contains("ResetTemplateSettingsCommand") && vm.Contains("CopyTemplateSettingsCommand") &&
                  vm.Contains("TemplateOverrides"),
                "F157: окно читает/пишет параметры по шаблонам и передаёт их в генерацию");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Параметры по шаблонам (F157)") &&
                  win.Contains("{Binding TemplateSettings}") &&
                  win.Contains("SelectedTemplateSetting.InstancesPerPouText") &&
                  win.Contains("SelectedTemplateSetting.PouNameTemplateText") &&
                  win.Contains("ClearTemplateFieldCommand"),
                "F157: вкладка «Параметры по шаблонам» — грид, форма и кнопки «↺» наследования");
            Check(win.Contains("DataGridCheckBoxColumn") &&
                  win.Contains("IsSelected, UpdateSourceTrigger=PropertyChanged") &&
                  win.Contains("{Binding MarkaCount}") && win.Contains("{Binding PouCountText}"),
                "F157: отметки строк, «Марок» и прогноз POU в гриде шаблонов");
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("GroupSettings") && builder.Contains("templateSettings = null"),
                "F157: сборщик берёт настройки группы «контроллер × шаблон»");
            Check(AppInfo.Version == "1.77", $"F157: версия программы 1.77 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F157"), "F157: ТЗ дополнено пунктом F157");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F157"), "F157: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F157"),
                "F157: AI_SPEC описывает параметры POU по шаблонам");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F157"),
                "F157: руководство пользователя дополнено");
        }
    }
}
