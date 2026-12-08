using System;
using IO_PJT.Models;
using IO_PJT.ViewModels;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 24. F125: TCP/RTU-шаблоны без ComboBox ============

        /// <summary>F125: генерация берёт первый мастер-шаблон нужного протокола из перечня.</summary>
        private static void Test24_F125MasterTemplateDefaults()
        {
            Log("=== Тест 24: F125 — TCP/RTU-шаблоны по протоколу ===");
            var tcp = new MbMasterTemplate { Name = "T1", Protocol = "TCP" };
            var rtu = new MbMasterTemplate { Name = "R1", Protocol = "RTU" };
            var list = new[] { tcp, rtu };
            var s = new ScadaMbGenSettings();
            ScadaModbusBlocksViewModel.ApplyDefaultMasterTemplateNames(list, s);
            Check(s.MasterTcpTemplateName == "T1" && s.MasterRtuTemplateName == "R1",
                $"F125: пустые настройки → первый TCP/RTU-шаблон ({s.MasterTcpTemplateName}/{s.MasterRtuTemplateName})");
            s = new ScadaMbGenSettings { MasterTcpTemplateName = "T1", MasterRtuTemplateName = "R1" };
            ScadaModbusBlocksViewModel.ApplyDefaultMasterTemplateNames(list, s);
            Check(s.MasterTcpTemplateName == "T1" && s.MasterRtuTemplateName == "R1",
                "F125: выбранные вручную (валидные) имена сохраняются");
            s = new ScadaMbGenSettings { MasterTcpTemplateName = "GONE", MasterRtuTemplateName = "GONE2" };
            ScadaModbusBlocksViewModel.ApplyDefaultMasterTemplateNames(list, s);
            Check(s.MasterTcpTemplateName == "T1" && s.MasterRtuTemplateName == "R1",
                "F125: удалённое имя заменяется шаблоном своего протокола");
        }
    }
}
