using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 15. F115: master-объекты не попадают в логические data-шаблоны ============
        private static void Test15_F115LogicMasterObjects()
        {
            var parser = new ScadaDataOutXmlService();
            string simpleTpl = SimpleLogicTemplateXml();
            var info = parser.Parse(simpleTpl);
            var objects = parser.ParseTemplateObjects(simpleTpl)
                .Select(o => o.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(info.Valid && ScadaDataOutXmlService.IsSimpleTemplate(info),
                "F115: простой шаблон распознан как логика");
            Check(!objects.Contains("NAME_PACK_TCP_MAINE.Busy") && objects.Count == 2,
                "F115: объекты логики берутся только из XML шаблона, без master-объектов");

            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var store = new ModbusBlockPlannerService(db);

                // Имитация старых строк F52: master-объекты сохранены как dataout-маппинг логики.
                store.SaveTemplateVars("dataout", "MB_DI_TO_LOOP", new[]
                {
                    new MbTemplateVar { Var = "DCSTAG_IN", IoColumn = "{M_Marka}" },
                    new MbTemplateVar { Var = "DCS_LOOP_TAG", IoColumn = "column10" },
                    new MbTemplateVar { Var = "0" },
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE.Busy" },
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE.Error" },
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE_LINK" }
                });
                store.SaveTemplateVars("masterobj", "ModbusTCP_reserv_v0", new[]
                {
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE.Busy" },
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE.Error" },
                    new MbTemplateVar { Var = "NAME_PACK_TCP_MAINE_LINK" }
                });

                var masterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "0", "NAME_PACK_TCP_MAINE.Busy", "NAME_PACK_TCP_MAINE.Error", "NAME_PACK_TCP_MAINE_LINK" };
                var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "DCSTAG_IN", "DCS_LOOP_TAG", "LOOP(Text)" };

                int removed = store.CleanupMasterObjectRows(
                    "dataout", "MB_DI_TO_LOOP", masterNames, allowed);
                Check(removed == 4, $"F115: очищено master-строк логики (факт {removed})");

                var dataout = store.LoadTemplateVarsAll("dataout", out _);
                var left = dataout.TryGetValue("MB_DI_TO_LOOP", out var rows)
                    ? rows.Select(v => v.Var).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Check(left.SetEquals(new[] { "DCSTAG_IN", "DCS_LOOP_TAG" }),
                    "F115: в логическом шаблоне остались только его собственные объекты");

                var master = store.LoadTemplateVarsAll("masterobj", out _);
                Check(master.TryGetValue("ModbusTCP_reserv_v0", out var masterRows) &&
                      masterRows.Count == 3,
                    "F115: masterobj-строки не затронуты очисткой");
            }
            finally { DeleteDb(db); }
        }
    }
}
