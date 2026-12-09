using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 28. F129: недопустимые символы XML и разбор экспорта POU ============

        private static void Test28_F129XmlGuard()
        {
            Log("=== Тест 28: F129 — недопустимые символы XML / импорт экспорта POU ===");

            // 1) находка 0x08 внутри значения атрибута (как KLPath="ПАЗ<EBSM=" в экспорте SCADA)
            string bad = TzPouXml(withBadChar: true);
            var report = XmlTextGuard.Validate(bad);
            Check(report.Issues.Count == 1 && report.Issues[0].Code == 0x08,
                $"F129: найден 0x08 (факт {report.Issues.Count} находок)");
            Check(report.Issues[0].Attribute == "KLPath",
                $"F129: атрибут находки — KLPath (факт «{report.Issues[0].Attribute}»)");
            Check(report.Issues[0].Line > 0 && report.Issues[0].Column > 0,
                $"F129: строка/позиция (факт {report.Issues[0].Line}:{report.Issues[0].Column})");
            Check(report.Issues[0].Context.Contains("⟨0x08⟩") && report.Issues[0].Context.Contains("ПАЗ"),
                "F129: пример с маркером ⟨0x08⟩ и русским текстом вокруг");
            Check(report.Issues[0].Suggested == "\\b" && XmlTextGuard.EscapeOf(0x0C) == "\\f" &&
                  XmlTextGuard.EscapeOf(0x01) == "\\x01",
                "F129: escape-замена 0x08 → \\b, 0x0C → \\f, 0x01 → \\x01");
            Check(report.IssueSummary.Contains("0x08") && report.IssueSummary.Contains("KLPath"),
                "F129: сводка содержит код и атрибут (для статуса/журнала)");

            // 2) замена недопустимых символов сохраняет русский текст
            string fixedBody = XmlTextGuard.ApplyEscapes(bad, report);
            Check(!fixedBody.Contains((char)8) && fixedBody.Contains("KLPath=\"ПАЗ\\bEBSM\""),
                "F129: после замены KLPath=\"ПАЗ\\bEBSM\", самого 0x08 нет");
            Check(XmlTextGuard.Validate(fixedBody).Issues.Count == 0 &&
                  XmlTextGuard.TryParse(fixedBody, out var fixedDoc, out _) && fixedDoc?.Root != null,
                "F129: после замены XML разбирается без находок");

            // 3) числовая ссылка «&#8;» недопустима так же
            var refReport = XmlTextGuard.Validate("<a>t&#8;x</a>");
            Check(refReport.Issues.Count == 1 && refReport.Issues[0].IsCharRef &&
                  refReport.Issues[0].Suggested == "\\b",
                "F129: ссылка &#8; распознана как недопустимая (замена на \\b)");

            // 4) кириллица — допустимый текст XML
            Check(XmlTextGuard.Validate("<rec Info=\"Пользовательская\"/>").Issues.Count == 0,
                "F129: русские буквы в XML допустимы (находок нет)");

            // 5) декодирование смешанной кодировки: UTF-8 + cp1251 в одном файле
            byte[] mixed = MixedEncodingBytes();
            string decoded = XmlTextGuard.Decode(mixed, out var decReport);
            Check(decoded.Contains("ПАЗ") && decoded.Contains("Пользовательская"),
                "F129: смешанный файл декодирован — русский текст сохранён (UTF-8 + cp1251)");
            Check(decReport.Notes.Any(n => n.Contains("cp1251")),
                "F129: примечание о кодировке в отчёте");
            Check(XmlTextGuard.Validate(decoded).Issues.Count == 0,
                "F129: в декодированном тексте недопустимых символов нет");

            // 6) чтение файла целиком (ReadTextFile)
            string path = Path.Combine(Path.GetTempPath(), $"f129_{Guid.NewGuid():N}.xml");
            File.WriteAllBytes(path, mixed);
            string fileText = XmlTextGuard.ReadTextFile(path, out var fileReport);
            File.Delete(path);
            Check(fileText.Contains("Пользовательская") && fileReport.Notes.Count > 0,
                "F129: ReadTextFile читает файл с cp1251 и сообщает кодировку");

            // 7) структурная ошибка — текстом, без исключения
            Check(!XmlTextGuard.TryParse("<broken", out _, out var errReport) &&
                  errReport.Error.Length > 0,
                "F129: неразбираемый XML — ошибка текстом (без исключения)");
            Check(!XmlTextGuard.IsSavable("<a><b></a>", out var brokenReport) &&
                  brokenReport.Error.Length > 0,
                "F129: незакрытый тег — тело не сохраняемое (ошибка в отчёте)");

            // 8) объекты экспорта POU с НЕСКОЛЬКИМИ цепочками (как 242134234234.xml)
            var svc = new ScadaDataOutXmlService();
            var objects = svc.ParseTemplateObjects(TzPouXml(), out string objError);
            var names = objects.Select(o => o.Name).ToList();
            Check(objError.Length == 0 && objects.Count == 7,
                $"F129: из multi-chain POU найдено 7 объектов (факт {objects.Count}: {objError})");
            Check(names.Contains("_1000_Z_9000.Kvit") && names.Contains("TRUE") && names.Contains("FALSE") &&
                  names.Contains("_1000_Z_9000CAUSES_1_32") &&
                  names.Contains("_1000_Z_9000_FIX_CAUSES.act_causes"),
                "F129: имена объектов из экспорта POU (_1000_Z_9000.Kvit, TRUE/FALSE, CAUSES_1_32 …)");
            Check(!names.Any(n => n.IndexOf(".DataOut[", StringComparison.OrdinalIgnoreCase) >= 0),
                "F129: блок-источник .DataOut[ в объекты не попадает");
            var chain = svc.Parse(TzPouXml());
            Check(!chain.Valid && chain.Error.Length > 0,
                $"F129: Parse по-прежнему строг к цепочкам (ошибка: {chain.Error})");
            Check(svc.ParseTemplateObjects(bad, out _).Count == 7,
                "F129: тело с 0x08 разбирается после замены на \\b (объекты находятся)");

            // 9) регресс обычного шаблона: объекты и валидность цепочек — как раньше
            var regObjects = svc.ParseTemplateObjects(BitDataTemplateXml(), out string regError);
            Check(regError.Length == 0 && regObjects.Count > 0 && svc.Parse(BitDataTemplateXml()).Valid,
                $"F129: регресс BOOL/INT-шаблона — {regObjects.Count} объектов, разбор валиден");

            // 10) предпросмотр POU (F128) терпим к 0x08 — предупреждение вместо ошибки
            var layout = TemplatePouLayout.BuildPages(bad);
            Check(layout.Error.Length == 0 && layout.Pages.Count == 1 && layout.Warning.Contains("0x08"),
                $"F129: предпросмотр POU разобран с предупреждением (warning: {layout.Warning})");

            // 11) живой экспорт SCADA (если файл есть): 3 недопустимых символа 0x08, 7 объектов
            string live = @"C:\Users\Reshetov\Downloads\242134234234.xml";
            if (File.Exists(live))
            {
                string liveText = XmlTextGuard.ReadTextFile(live, out _);
                var liveIssues = XmlTextGuard.Validate(liveText);
                Check(liveText.Contains("Пользовательская"),
                    "F129 (242134234234.xml): 16 байт cp1251 прочитаны по-русски");
                Check(liveIssues.Issues.Count == 3 && liveIssues.Issues.All(i => i.Code == 0x08),
                    $"F129 (242134234234.xml): найдено 3 × 0x08 (факт {liveIssues.Issues.Count})");
                var liveObjects = svc.ParseTemplateObjects(liveText, out string liveError);
                Check(liveError.Length == 0 && liveObjects.Count == 7,
                    $"F129 (242134234234.xml): 7 объектов data-шаблона (факт {liveObjects.Count}: {liveError})");
                Console.WriteLine("    объекты: " + string.Join(" | ", liveObjects.Select(o => o.Name)));
            }
            else
            {
                Log("F129: файл 242134234234.xml не найден — проверка на реальном экспорте пропущена");
            }

            // 12) шлюз записи в БД: шаблон с 0x08 не пишется
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                bool dataOutRejected = false;
                try { app.ModbusBlocks.SaveDataOutTemplate("TPL_F129_BAD", bad, ""); }
                catch (TemplateXmlException) { dataOutRejected = true; }
                Check(dataOutRejected &&
                      !app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TPL_F129_BAD"),
                    "F129: SaveDataOutTemplate отклоняет тело с 0x08 — строки в БД нет");
                bool logicRejected = false;
                try { app.Templates.SaveLogic("TPL_F129_LOGIC", bad); }
                catch (TemplateXmlException) { logicRejected = true; }
                Check(logicRejected &&
                      !app.AlgoTemplates.LoadTemplates().Any(t => t.Name == "TPL_F129_LOGIC"),
                    "F129: SaveLogic отклоняет тело с 0x08 — строки в БД нет");
                bool inlineRejected = false;
                try { app.ModbusBlocks.SaveInlineTemplate("current", bad); }
                catch (TemplateXmlException) { inlineRejected = true; }
                Check(inlineRejected, "F129: SaveInlineTemplate отклоняет тело с 0x08");
                app.ModbusBlocks.SaveDataOutTemplate("TPL_F129_OK", BitDataTemplateXml(), "");
                Check(app.ModbusBlocks.LoadDataOutTemplates().Any(t => t.Name == "TPL_F129_OK"),
                    "F129: корректный шаблон сохраняется как раньше");
            }
            finally { DeleteDb(db); }
        }

        /// <summary>Экспорт POU с несколькими независимыми цепочками (аналог 242134234234.xml):
        /// 7 блоков-переменных 31/34 + блок-источник .DataOut[ и одна связь между цепочками.</summary>
        private static string TzPouXml(bool withBadChar = false)
        {
            string klPath = withBadChar ? "ПАЗ" + (char)8 + "EBSM" : "ПАЗ\\bEBSM";
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScadaPOUS><Common/>" +
                   "<POUS><OnePOU ID=\"1001\" NAME=\"TZ_1\" Disc=\"1000-Z-9000\">" +
                   "<PARAMS WIDTH=\"900\" HEIGHT=\"600\"/><ISAGraf><Blocks>" +
                   Blk("37", "34", "TRUE") + Blk("38", "34", "FALSE") +
                   Blk("39", "31", "_1000_Z_9000.Kvit") + Blk("40", "31", "_1000_Z_9000.Nakl") +
                   Blk("41", "31", "_1000_Z_9000_FIX_CAUSES.N_causes") +
                   Blk("42", "31", "_1000_Z_9000_FIX_CAUSES.act_causes") +
                   Blk("43", "31", "_1000_Z_9000CAUSES_1_32") +
                   Blk("44", "31", "_1000_Z_9000.DataOut[0]") +
                   "</Blocks><Links><Link><PointList PL=\"(90,60);(140,60);\"/>" +
                   "<FirstPoint FP=\"39|False|0|0,0,100,20\"/>" +
                   "<LastPoint LP=\"40|True|0|0,0,100,20\"/></Link></Links></ISAGraf></OnePOU></POUS>" +
                   "<ISACARDSINFO><rec ID=\"1\" Info=\"Пользовательская\" " +
                   "LibName=\"Пользовательская\" KLPath=\"" + klPath + "\"/></ISACARDSINFO>" +
                   "</BufScadaPOUS>";
        }

        private static string Blk(string id, string type, string info)
        {
            int n = int.Parse(id);
            return $"<Block T11ID=\"{id}\" GROBJTYPE=\"{type}\" Info=\"{info}\">" +
                   $"<Graphics X=\"{10 + n}\" Y=\"{20 + n}\" WIDTH=\"100\" HEIGHT=\"20\"/>" +
                   "<Params T11Text=\"\"/></Block>";
        }

        /// <summary>Байты «смешанного» файла: UTF-8 текст + 16 байт cp1251 («Пользовательская»).</summary>
        private static byte[] MixedEncodingBytes()
        {
            var utf8 = System.Text.Encoding.UTF8;
            byte[] head = utf8.GetBytes(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScadaPOUS><POUS><OnePOU NAME=\"X\" Disc=\"T\">" +
                "<ISAGraf><Blocks><Block T11ID=\"1\" GROBJTYPE=\"34\" Info=\"ПАЗ\"/></Blocks></ISAGraf>" +
                "<GrObj><OnePrim><PARAMS>[TEXT]=ПАЗ</PARAMS></OnePrim></GrObj></OnePOU></POUS>" +
                "<ISAOBJSINFO><rec ID=\"1\" Info=\"");
            byte[] cp1251 =
            {
                0xCF, 0xEE, 0xEB, 0xFC, 0xE7, 0xEE, 0xE2, 0xE0,
                0xF2, 0xE5, 0xEB, 0xFC, 0xF1, 0xEA, 0xE0, 0xFF
            };
            byte[] tail = utf8.GetBytes("\" LibName=\"Пользовательская\"/></ISAOBJSINFO></BufScadaPOUS>");
            var all = new byte[head.Length + cp1251.Length + tail.Length];
            Buffer.BlockCopy(head, 0, all, 0, head.Length);
            Buffer.BlockCopy(cp1251, 0, all, head.Length, cp1251.Length);
            Buffer.BlockCopy(tail, 0, all, head.Length + cp1251.Length, tail.Length);
            return all;
        }
    }
}

