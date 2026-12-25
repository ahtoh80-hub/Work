using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F164: обновление шкал и уставок в XML тех. объектов SCADA (окно «SCADA →
    /// Обновление шкал и уставок (XML тех. объектов)…»). Объект ↔ точка IO_LIST — по Марке
    /// (Tag → MakeMarka, либо M_Marka/KKS), значения — из полей IO LIST (Range_MIN/Range_MAX/
    /// LL/L/H/HH/Eng_Unit/…) с сохранением числа знаков источника; отсутствующие значения —
    /// из умолчаний. Запись — в упакованное <c>IsaCard/@INITIALVALUE</c> (порядок полей типа по
    /// каталогу TACSfbl) и, по включённым правилам, в атрибуты <c>PARAM</c> (S0/S100/M/ED_IZM).
    /// Структура XML не меняется — правятся только значения.</summary>
    public sealed partial class ScadaTechObjectParamService
    {
        private readonly string _dbPath;

        public ScadaTechObjectParamService(string dbPath) => _dbPath = dbPath;

        /// <summary>Каталог типов: встроенный сид + кэш SCADA_ISA_TYPES + (при заданном пути)
        /// файл библиотеки TACSfbl.</summary>
        public ScadaIsaTypeCatalog LoadCatalog(ScadaObjParamSettings settings, List<string>? warnings = null)
        {
            var catalog = ScadaIsaTypeCatalog.BuiltIn();
            try
            {
                var cached = ScadaIsaTypeCatalog.LoadFromDb(_dbPath);
                if (cached.Count > 0) catalog.MergeFrom(cached);
            }
            catch (Exception ex)
            {
                warnings?.Add($"кэш каталога типов не прочитан: {ex.Message}");
            }
            string path = (settings.TypeCatalogPath ?? "").Trim();
            if (path.Length > 0)
            {
                try { catalog.MergeFrom(ScadaIsaTypeCatalog.LoadFile(path)); }
                catch (Exception ex) { warnings?.Add($"каталог типов: {ex.Message}"); }
            }
            return catalog;
        }

        /// <summary>Проверить объекты и построить план правок (без записи файла).</summary>
        public ScadaObjParamResult Build(ScadaTechObjectXmlSnapshot snapshot, IEnumerable<IoPoint> points,
            ScadaObjParamSettings settings, IReadOnlyList<ScadaObjParamRule> rules,
            ScadaIsaTypeCatalog catalog)
        {
            var result = new ScadaObjParamResult();
            var index = new ScadaObjParamPointIndex(points, settings);
            var byTemplate = new Dictionary<string, List<ScadaObjParamRule>>(StringComparer.OrdinalIgnoreCase);
            var wildcard = new List<ScadaObjParamRule>();
            foreach (var rule in rules)
            {
                if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.Target)) continue;
                if (rule.Source == ScadaObjParamSources.Keep) continue;
                string t = (rule.Template ?? "").Trim();
                if (t.Length == 0 || t == "*") { wildcard.Add(rule); continue; }
                if (!byTemplate.TryGetValue(t, out var list))
                    byTemplate[t] = list = new List<ScadaObjParamRule>();
                list.Add(rule);
            }

            var warnedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in snapshot.Objects)
            {
                result.Objects++;
                if (!MatchesFilters(obj, settings)) continue;

                var objRules = new List<ScadaObjParamRule>();
                if (byTemplate.TryGetValue(obj.Template, out var tmpl)) objRules.AddRange(tmpl);
                objRules.AddRange(wildcard);
                if (objRules.Count == 0) { result.ObjectsSkippedRules++; continue; }
                objRules.Sort((a, b) => a.Priority.CompareTo(b.Priority));
                string wsigValue = BuildWsigMask(objRules, settings);

                var point = index.Find(obj.Marka, settings);
                if (point != null) result.ObjectsMatched++; else result.ObjectsNoPoint++;

                var plan = new ScadaObjParamObjectPlan
                {
                    Index = obj.Index,
                    Marka = obj.Marka,
                    Template = obj.Template
                };
                var codecs = new Dictionary<XElement, (ScadaIsaInitValue Value, string Type)>();
                bool needCards = objRules.Any(r => ScadaObjParamTargets.IsIsa(r.Target));

                foreach (var rule in objRules)
                {
                    if (ScadaObjParamTargets.IsIsa(rule.Target) ||
                        ScadaObjParamTargets.IsCalc(rule.Target))
                    {
                        string field = ScadaObjParamTargets.IsIsa(rule.Target)
                            ? ScadaObjParamTargets.IsaField(rule.Target)
                            : ScadaObjParamTargets.CalcName(rule.Target);
                        ApplyIsaRule(result, obj, rule, field, point, settings, catalog, codecs,
                            warnedTypes, wsigValue);
                    }
                    else if (ScadaObjParamTargets.IsParam(rule.Target))
                    {
                        ApplyParamRule(result, obj, rule, point, settings, plan, wsigValue);
                    }
                    else
                    {
                        result.NoParam++;
                        result.Rows.Add(MakeRow(obj, rule, "", "", "", ScadaObjParamStates.NoParam));
                        result.Warnings.Add($"{obj.Marka}/{rule.Param}: цель «{rule.Target}» — " +
                                            "ожидается Isa:Поле, PARAM:Атрибут или Calc:Имя");
                    }
                }

                if (needCards)
                {
                    foreach (var kv in codecs)
                    {
                        plan.Cards.Add(new ScadaObjParamCardPlan
                        {
                            TypeName = kv.Value.Type,
                            OldValue = (string?)kv.Key.Attribute("INITIALVALUE") ?? "",
                            NewValue = kv.Value.Value.Render()
                        });
                    }
                }
                result.Plans.Add(plan);
            }
            return result;
        }

        /// <summary>Правило с целью Isa:Поле — правка упакованного INITIALVALUE карты.</summary>
        private static void ApplyIsaRule(ScadaObjParamResult result, ScadaTechObjectXmlObject obj,
            ScadaObjParamRule rule, string field, IoPoint? point, ScadaObjParamSettings settings,
            ScadaIsaTypeCatalog catalog, Dictionary<XElement, (ScadaIsaInitValue Value, string Type)> codecs,
            HashSet<string> warnedTypes, string wsigValue)
        {
            var (card, def, typeName) = FindCard(obj, field, catalog);
            if (card == null || def == null)
            {
                result.NoParam++;
                result.Rows.Add(MakeRow(obj, rule, "", "", "", ScadaObjParamStates.NoParam));
                if (typeName.Length > 0 && warnedTypes.Add(typeName))
                    result.Warnings.Add($"{typeName}: тип ISA не описан в каталоге — поле {field} не правится");
                return;
            }
            if (!codecs.TryGetValue(card, out var entry))
            {
                string ivText = (string?)card.Attribute("INITIALVALUE") ?? "";
                if (!ScadaIsaInitValue.TryParse(ivText, out var parsed, out string? parseError))
                {
                    result.ObjectsSkippedType++;
                    result.Warnings.Add($"{obj.Marka}/{typeName}: INITIALVALUE не разобран ({parseError})");
                    result.Rows.Add(MakeRow(obj, rule, "", ivText, "", ScadaObjParamStates.Error, typeName));
                    return;
                }
                entry = (parsed, typeName);
                codecs[card] = entry;
            }

            int slot = def.IndexOf(field)!.Value;
            string oldValue = entry.Value.GetRaw(slot) ?? "";
            if (!ScadaObjParamResolver.TryResolve(rule, point, obj.Marka, settings, out string raw,
                    out string state, out _, wsigValue))
            {
                CountSkip(result, state);
                result.Rows.Add(MakeRow(obj, rule, rule.Field, oldValue, "", state, typeName));
                return;
            }
            if (!ScadaObjParamResolver.TryNormalizeValue(raw, def.SlotType(slot), out string value,
                    out string? normError))
            {
                result.Errors++;
                result.Warnings.Add($"{obj.Marka}/{rule.Param}: {normError}");
                result.Rows.Add(MakeRow(obj, rule, rule.Field, oldValue, raw, ScadaObjParamStates.Error, typeName));
                return;
            }

            var row = MakeRow(obj, rule, rule.Field, oldValue, value, "", typeName);
            if (string.Equals(oldValue, value, StringComparison.Ordinal))
            {
                result.Unchanged++;
                row.State = ScadaObjParamStates.Unchanged;
            }
            else if (!entry.Value.TrySetRaw(slot, value, out string? setError))
            {
                result.Errors++;
                result.Warnings.Add($"{obj.Marka}/{rule.Param}: {setError}");
                row.State = ScadaObjParamStates.Error;
            }
            else
            {
                result.Changed++;
                if (state == ScadaObjParamStates.DefaultUsed) result.DefaultsUsed++;
                row.State = state == ScadaObjParamStates.DefaultUsed
                    ? ScadaObjParamStates.DefaultUsed
                    : ScadaObjParamStates.Changed;
            }
            result.Rows.Add(row);
        }

        /// <summary>Правило с целью PARAM:Атрибут — правка паспорта канала (S0/S100/M/KA/KB/ED_IZM).</summary>
        private static void ApplyParamRule(ScadaObjParamResult result, ScadaTechObjectXmlObject obj,
            ScadaObjParamRule rule, IoPoint? point, ScadaObjParamSettings settings,
            ScadaObjParamObjectPlan plan, string wsigValue)
        {
            string attr = ScadaObjParamTargets.ParamAttribute(rule.Target);
            if (!obj.Params.TryGetValue(rule.Param, out var paramEl))
            {
                result.NoParam++;
                result.Rows.Add(MakeRow(obj, rule, "", "", "", ScadaObjParamStates.NoParam));
                return;
            }
            string oldValue = (string?)paramEl.Attribute(attr) ?? "";
            if (!ScadaObjParamResolver.TryResolve(rule, point, obj.Marka, settings, out string raw,
                    out string state, out _, wsigValue))
            {
                CountSkip(result, state);
                result.Rows.Add(MakeRow(obj, rule, rule.Field, oldValue, "", state));
                return;
            }
            if (!ScadaObjParamResolver.TryNormalizeValue(raw, attr, out string value, out string? normError))
            {
                result.Errors++;
                result.Warnings.Add($"{obj.Marka}/{rule.Param}.{attr}: {normError}");
                result.Rows.Add(MakeRow(obj, rule, rule.Field, oldValue, raw, ScadaObjParamStates.Error));
                return;
            }

            var row = MakeRow(obj, rule, rule.Field, oldValue, value, "");
            if (string.Equals(oldValue, value, StringComparison.Ordinal))
            {
                result.Unchanged++;
                row.State = ScadaObjParamStates.Unchanged;
            }
            else
            {
                result.Changed++;
                if (state == ScadaObjParamStates.DefaultUsed) result.DefaultsUsed++;
                row.State = state == ScadaObjParamStates.DefaultUsed
                    ? ScadaObjParamStates.DefaultUsed
                    : ScadaObjParamStates.Changed;
                var edit = plan.AttrEdits.FirstOrDefault(e =>
                    string.Equals(e.Param, rule.Param, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(e.Attribute, attr, StringComparison.OrdinalIgnoreCase));
                if (edit == null)
                {
                    plan.AttrEdits.Add(new ScadaObjParamAttrEdit
                    {
                        Param = rule.Param,
                        Attribute = attr,
                        OldValue = oldValue,
                        NewValue = value
                    });
                }
                else edit.NewValue = value;
            }
            result.Rows.Add(row);
        }

        /// <summary>F164.1: маска Wsig (USINT, поле битовой упаковки использования пределов):
        /// 0 — нижняя аварийная (<c>An</c>), 1 — нижняя предаварийная (<c>PAn</c>),
        /// 2 — нижняя предупредительная (<c>Pn</c>), 3 — верхняя предупредительная (<c>Pv</c>),
        /// 4 — верхняя предаварийная (<c>PAv</c>), 5 — верхняя аварийная (<c>Av</c>),
        /// 6 — контроль достоверности по скорости изменения сигнала. Биты 0…5 собираются по
        /// ВКЛЮЧЁННЫМ правилам уставок объекта; явно заданная маска (<see cref="ScadaObjParamSettings.WsigMask"/>)
        /// имеет приоритет, при выключенном «авто» и пустой маске — «вычисление не задано».</summary>
        public static string BuildWsigMask(IEnumerable<ScadaObjParamRule> rules, ScadaObjParamSettings settings)
        {
            string explicitMask = (settings.WsigMask ?? "").Trim();
            if (explicitMask.Length > 0) return explicitMask;
            if (!settings.WsigAuto) return "";
            int mask = 0;
            foreach (var rule in rules)
            {
                if (!rule.Enabled || rule.Source == ScadaObjParamSources.Keep) continue;
                string field = ScadaObjParamTargets.IsaField(rule.Target).ToUpperInvariant();
                int bit = field switch
                {
                    "AN" => 0,
                    "PAN" => 1,
                    "PN" => 2,
                    "PV" => 3,
                    "PAV" => 4,
                    "AV" => 5,
                    _ => -1
                };
                if (bit >= 0) mask |= 1 << bit;
            }
            if (settings.WsigRateControl) mask |= 1 << 6;
            return mask.ToString();
        }

        private static void CountSkip(ScadaObjParamResult result, string state)
        {
            switch (state)
            {
                case ScadaObjParamStates.NoPoint: result.NoPoint++; break;
                case ScadaObjParamStates.CalcPending: result.CalcPending++; break;
                default: result.NoField++; break;
            }
        }

        private static ScadaObjParamRow MakeRow(ScadaTechObjectXmlObject obj, ScadaObjParamRule rule,
            string field, string oldValue, string newValue, string state, string typeName = "") => new()
        {
            ObjectIndex = obj.Index,
            Marka = obj.Marka,
            Template = obj.Template,
            TypeName = typeName,
            Param = rule.Param,
            Target = rule.Target,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            State = state
        };

        private static bool MatchesFilters(ScadaTechObjectXmlObject obj, ScadaObjParamSettings settings)
        {
            string marka = (settings.MarkaFilter ?? "").Trim();
            if (marka.Length > 0 && obj.Marka.IndexOf(marka, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            string tpl = (settings.TemplateFilter ?? "").Trim();
            if (tpl.Length > 0 && obj.Template.IndexOf(tpl, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return true;
        }

        /// <summary>Карта объекта, в типе которой есть поле (первая подходящая; тип — из TYPENAME).</summary>
        private static (XElement? Card, ScadaIsaTypeDef? Def, string TypeName) FindCard(
            ScadaTechObjectXmlObject obj, string field, ScadaIsaTypeCatalog catalog)
        {
            foreach (var card in obj.IsaCards)
            {
                string type = (string?)card.Attribute("TYPENAME") ?? "";
                if (!catalog.TryGet(type, out var def)) continue;
                if (def.IndexOf(field) is int) return (card, def, type);
            }
            string unknown = obj.IsaCards
                .Select(c => (string?)c.Attribute("TYPENAME") ?? "")
                .FirstOrDefault(t => t.Length > 0 && !catalog.TryGet(t, out _)) ?? "";
            return (null, null, unknown);
        }
    }
}
