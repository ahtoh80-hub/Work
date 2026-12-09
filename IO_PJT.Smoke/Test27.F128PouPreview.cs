using System;
using System.Linq;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 27. F128: предпросмотр POU ============

        private static void Test27_F128PouPreview()
        {
            Log("=== Тест 27: F128 — предпросмотр POU ===");
            var doc = TemplatePouLayout.BuildPages(BitDataTemplateXml());
            Check(doc.Error.Length == 0 && doc.Pages.Count == 2,
                $"F128: разобраны 2 эталона BOOL/INT (факт {doc.Pages.Count})");
            var b = doc.Pages.FirstOrDefault(p => p.TypeKey == "BOOL");
            Check(b != null && b.Blocks.Count == 4 && b.Links.Count == 3 &&
                  b.Blocks.Any(x => x.Info == "TAG_IN") && b.Blocks.Any(x => x.Info == "BIT1") &&
                  b.Blocks.Any(x => x.X == 40 && x.Y == 40),
                "F128: блоки/связи/имена/координаты эталона BOOL");
            var m = TemplatePouLayout.BuildPages(MasterTemplateXml());
            Check(m.Error.Length == 0 && m.Pages.Count == 1 &&
                  m.Pages[0].Blocks.Any(x => x.GroBjType == "37") &&
                  m.Pages[0].Blocks.Any(x => x.Info == "SLAVEID"),
                "F128: мастер-шаблон — блок 37 и объект SLAVEID");
            var bad = TemplatePouLayout.BuildPages("<broken");
            Check(bad.Error.Length > 0 && bad.Pages.Count == 0, "F128: битый XML — ошибка без исключения");
            var empty = TemplatePouLayout.BuildPages("");
            Check(empty.Error.Length > 0, "F128: пустой шаблон — ошибка");
        }
    }
}
