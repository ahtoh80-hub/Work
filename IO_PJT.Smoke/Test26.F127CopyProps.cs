using System;
using System.Collections.Generic;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 26. F127: копирование настроек объектов ============

        private static void Test26_F127CopyProps()
        {
            Log("=== Тест 26: F127 — копирование настроек объектов ===");
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                var vm = new ScadaModbusBlocksViewModel(app);
                var src = new MbDataTemplateVarRow { TemplateName = "A", Var = "DCSTAG", IoColumn = "{M_Marka}", Literal = "L1", BitMode = "Адрес/бит", BitNo = "3" };
                var p = ScadaModbusBlocksViewModel.ObjectProps(src);
                Check(p.IoColumn == "{M_Marka}" && p.Literal == "L1" && p.BitMode == "Адрес/бит" && p.BitNo == "3",
                    "F127: копируются все настройки (Адрес/бит + бит)");
                var addr = new MbDataTemplateVarRow { TemplateName = "A", Var = "X", BitMode = "Адрес", BitNo = "5" };
                var pa = ScadaModbusBlocksViewModel.ObjectProps(addr);
                Check(pa.BitMode == "Адрес" && pa.BitNo.Length == 0,
                    "F127: при режиме «Адрес» бит не копируется");
                var t = new MbDataTemplateVarRow { TemplateName = "B", Var = "DCSTAG" };
                bool skipped = ScadaModbusBlocksViewModel.ApplyObjectProps(t, p);
                Check(!skipped && t.IoColumn == "{M_Marka}" && t.Literal == "L1" && t.BitMode == "Адрес/бит" && t.BitNo == "3",
                    "F127: вставка режима «Адрес/бит» вместе с битом");
                var tagRow = new MbDataTemplateVarRow { TemplateName = "T", Var = "DCSTAG", ModeEditable = false };
                bool skipped2 = ScadaModbusBlocksViewModel.ApplyObjectProps(tagRow, p);
                Check(skipped2 && tagRow.IoColumn == "{M_Marka}" && tagRow.Literal == "L1" && tagRow.BitMode.Length == 0 && tagRow.BitNo.Length == 0,
                    "F127: у Tagname режим/бит пропущены, колонка/литерал вставлены");
                var rows = new List<MbDataTemplateVarRow>
                {
                    new() { TemplateName = "B", Var = "DCSTAG" },
                    new() { TemplateName = "B", Var = "DCS_LOOP_TAG" },
                    new() { TemplateName = "B", Var = "OTHER" }
                };
                var map = new Dictionary<string, ScadaModbusBlocksViewModel.DataVarProps>(StringComparer.OrdinalIgnoreCase) { ["dcstag"] = p };
                var res = ScadaModbusBlocksViewModel.ApplyTemplateProps(rows, map);
                Check(res.Applied == 1 && res.Skipped == 2 && rows[0].IoColumn == "{M_Marka}" && rows[1].IoColumn.Length == 0,
                    $"F127: вставка шаблона — только совпавшие имена ({res.Applied}/{res.Skipped})");
                vm.DataTemplateVars.Clear();
                var a1 = new MbDataTemplateVarRow { TemplateName = "A", Var = "DCSTAG", IoColumn = "{M_Marka}", BitMode = "Адрес" };
                var b1 = new MbDataTemplateVarRow { TemplateName = "B", Var = "DCSTAG" };
                vm.DataTemplateVars.Add(a1); vm.DataTemplateVars.Add(b1);
                vm.CopyObjectPropsCommand.Execute(a1);
                vm.PasteObjectPropsCommand.Execute(b1);
                Check(b1.IoColumn == "{M_Marka}" && (vm.StatusText ?? "").Contains("Вставлены"),
                    "F127: команды копирования/вставки свойства объекта");
                var notify = new MbDataTemplateVarRow { TemplateName = "B", Var = "N" };
                int changed = 0;
                notify.PropertyChanged += (_, e) => { if (e.PropertyName == "IoColumn" || e.PropertyName == "Literal") changed++; };
                ScadaModbusBlocksViewModel.ApplyObjectProps(notify, p);
                Check(changed >= 2, "F127.1: вставка уведомляет грид об изменении (INPC IoColumn/Literal)");
            }
            finally { DeleteDb(db); }
        }
    }
}
