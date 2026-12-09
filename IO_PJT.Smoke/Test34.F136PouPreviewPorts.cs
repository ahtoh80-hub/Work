using System;
using System.Linq;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 34. F136: порты предпросмотра POU и шрифт подписей ============

        private static void Test34_F136PouPreviewPorts()
        {
            Log("=== Тест 34: F136 — имена входов/выходов и стиль подписей в предпросмотре POU ===");
            var doc = TemplatePouLayout.BuildPages(PortsTemplateXml());
            Check(doc.Error.Length == 0 && doc.Pages.Count == 1,
                $"F136: шаблон с портами разобран (ошибка: «{doc.Error}»)");
            if (doc.Error.Length > 0) return;
            var page = doc.Pages[0];

            var master = page.Blocks.FirstOrDefault(b => b.T11Id == "900001");
            var and = page.Blocks.FirstOrDefault(b => b.T11Id == "900003");
            var tag = page.Blocks.FirstOrDefault(b => b.T11Id == "900002");
            Check(master != null && and != null && tag != null, "F136: блоки шаблона найдены");
            if (master == null || and == null || tag == null) return;

            // --- выходы: имя из 3-го поля FirstPoint FP, координаты — первая точка PL
            var result = master.Outputs.FirstOrDefault(p => p.Name == "Result");
            Check(result != null && result.X == 640 && result.Y == 70,
                $"F136: выход Result стоит на якоре связи (факт {result?.X},{result?.Y})");
            Check(master.Outputs.Count == 1,
                $"F136: повторная связь того же выхода не дублирует подпись (факт {master.Outputs.Count})");

            // --- входы: имя из 3-го поля LastPoint LP, координаты — последняя точка PL
            var inputReal = master.Inputs.FirstOrDefault(p => p.Name == "input_real");
            Check(inputReal != null && inputReal.X == 470 && inputReal.Y == 30,
                $"F136: вход input_real стоит на якоре связи (факт {inputReal?.X},{inputReal?.Y})");
            Check(and.Inputs.Any(p => p.Name == "SET1" && p.X == 300 && p.Y == 230),
                "F136: связь без PointList — подпись входа на левом ребре блока (фолбэк)");

            // --- числовые пины ISaGRAF («0», «1») не подписываются, но считаются
            Check(!and.Inputs.Any(p => p.Name == "0") && !tag.Outputs.Any(p => p.Name == "1"),
                "F136: числовые пины (0, 1) не попадают в подписи");
            Check(page.NumericPortCount == 2,
                $"F136: скрытые числовые пины посчитаны для статуса (факт {page.NumericPortCount})");
            Check(page.PortCount == 3 && doc.PortCount == 3,
                $"F136: показанных портов 3 (Result, input_real, SET1), факт {page.PortCount}");
            Check(master.Ci == 5 && master.Co == 1 && and.Ci == 2 && and.Co == 1,
                "F136: количество пинов CI/CO прочитано из Params");
            Check(master.IsFunctional && and.IsFunctional && !tag.IsFunctional,
                "F136: функциональные блоки (35/36/37) отличаются от тегов (31)");

            // --- подписи: [TEXT] без служебных ключей, настройки текста применены
            Check(page.Prims.Count == 4, $"F136: подписей 4 (факт {page.Prims.Count})");
            if (page.Prims.Count < 4) return;
            var p1 = page.Prims[0];
            Check(p1.Text == "Comment, AdressComment, TypeComment, StationComment",
                $"F136: в подписи только [TEXT] (факт «{p1.Text}»)");
            Check(!p1.Text.Contains("[FONTID]") && !p1.Text.Contains("[USERFONT]") && !p1.Text.Contains('\n'),
                "F136: ключи [FONTID]/[USERFONT]/[HINT]/[DELTAST]/[LINEHEIGHT] не попадают в текст");
            Check(p1.FontFamily == "Arial" && Math.Abs(p1.FontSizePt - 8) < 0.01 &&
                  Math.Abs(p1.FontSize - 10.67) < 0.01,
                $"F136: 8pt Arial → {p1.FontSize:0.##}px (факт {p1.FontFamily} {p1.FontSizePt}pt {p1.FontSize}px)");
            Check(Math.Abs(p1.LineHeight - 14) < 0.01 && p1.CharSpacing == 2 && !p1.Bold && !p1.Italic,
                "F136: высота строки [LINEHEIGHT]=14, [DELTAST]=2, начертание обычное");
            Check(p1.ColorHex == "#FF000000", $"F136: цвет 0 → чёрный (факт {p1.ColorHex})");

            var p2 = page.Prims[1];
            Check(p2.Text == "LOOP" && p2.FontFamily == "Trebuchet MS" &&
                  Math.Abs(p2.FontSizePt - 16) < 0.01 && Math.Abs(p2.FontSize - 21.33) < 0.01,
                $"F136: 16pt Trebuchet MS → {p2.FontSize:0.##}px (факт {p2.FontFamily} {p2.FontSize}px)");
            Check(p2.ColorHex == "#FFF0F0F0" && p2.LineHeight == 0 && p2.Hint == "подсказка",
                $"F136: цвет 15790320 → {p2.ColorHex}, [LINEHEIGHT]=0 = авто, [HINT] отдельно");

            var p3 = page.Prims[2];
            Check(p3.Bold && Math.Abs(p3.FontSizePt - 10) < 0.01 && p3.ColorHex == "#FF080000",
                $"F136: флаг 1 = жирный, COLORREF -16777208 → {p3.ColorHex}");
            var p4 = page.Prims[3];
            Check(p4.Text == "Без настроек" && p4.FontFamily == PouTextStyle.DefaultFontFamily &&
                  Math.Abs(p4.FontSizePt - PouTextStyle.DefaultSizePt) < 0.01 &&
                  p4.LineHeight == 0 && p4.CharSpacing == 0,
                "F136: подпись без ключей — значения по умолчанию (8pt Arial, авто-высота)");

            StyleParserChecks();
            PreviewWindowChecks();
            PortLabelAboveLineChecks();
        }

        /// <summary>F136: подпись пина стоит НАД линией связи — линия не перечёркивает имя
        /// входа/выхода (низ текста выше пина на `PortLabelLineGap`).</summary>
        private static void PortLabelAboveLineChecks()
        {
            Check(TemplatePouLayout.PortLabelLineGap == 2,
                $"F136: зазор «подпись над линией» = {TemplatePouLayout.PortLabelLineGap}px");
            var doc = TemplatePouLayout.BuildPages(AboveLineTemplateXml());
            Check(doc.Error.Length == 0 && doc.Pages.Count == 1,
                $"F136: шаблон для проверки «над линией» разобран (ошибка: «{doc.Error}»)");
            if (doc.Error.Length > 0) return;
            var page = doc.Pages[0];
            // линия на y=20, блоки начинаются с y=100: подпись (12px + зазор 2) уходит выше линии
            Check(page.MinY == 20 - TemplatePouLayout.PortLabelHeight - TemplatePouLayout.PortLabelLineGap,
                $"F136: область предпросмотра учитывает подпись ВЫШЕ линии (MinY={page.MinY})");
            var src = page.Blocks.FirstOrDefault(b => b.T11Id == "910001");
            Check(src != null && src.Outputs.Count == 1 && src.Outputs[0].Y == 20 &&
                  page.MinY + TemplatePouLayout.PortLabelHeight + TemplatePouLayout.PortLabelLineGap == 20,
                "F136: низ подписи выхода ровно на 2px выше линии (нет пересечения имени)");
            string code = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml.cs");
            Check(code.Contains("port.Y - oy - tb.DesiredSize.Height - TemplatePouLayout.PortLabelLineGap"),
                "F136: окно ставит подпись над линией (SetTop = Y − высота текста − зазор)");
        }

        /// <summary>F136: минимальный шаблон, где якорь связи выше всех блоков.</summary>
        private static string AboveLineTemplateXml() => (
            "<?xml version='1.0' encoding='UTF-8'?><BufScadaPOUS><Common/>" +
            "<POUS><OnePOU ID='3101' NAME='ABOVE_LINE'><PARAMS WIDTH='800' HEIGHT='600'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='910001' GROBJTYPE='36' Info='SRC'><Graphics X='100' Y='100' WIDTH='100' HEIGHT='60'/>" +
            "<Params T11Text='' CI='1' CO='1' IsaObjId='1' cardId='0'/></Block>" +
            "<Block T11ID='910002' GROBJTYPE='36' Info='DST'><Graphics X='300' Y='100' WIDTH='100' HEIGHT='60'/>" +
            "<Params T11Text='' CI='1' CO='1' IsaObjId='1' cardId='0'/></Block>" +
            "</Blocks><Links>" +
            "<Link><PointList PL='(200,20);(300,20);'/><FirstPoint FP='910001|False|Result|0,0,100,20'/>" +
            "<LastPoint LP='910002|True|IN1|0,0,100,20'/></Link>" +
            "</Links></ISAGraf><GrObj/></OnePOU></POUS><ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>")
            .Replace('\'', '"');

        /// <summary>F136: шаблон с функциональными блоками (мастер 36, оператор 35), именованными
        /// пинами в FP/LP, связью без PointList и подписями с разными [USERFONT].</summary>
        private static string PortsTemplateXml() => (
            "<?xml version='1.0' encoding='UTF-8'?><BufScadaPOUS><Common/>" +
            "<POUS><OnePOU ID='3001' NAME='MB_AI_REAL32'><PARAMS WIDTH='1200' HEIGHT='800'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='900001' GROBJTYPE='36' Info='MB_TO_REAL_CPU850'>" +
            "<Graphics X='470' Y='10' WIDTH='170' HEIGHT='120'/>" +
            "<Params T11Text='' CI='5' CO='1' IsaObjId='18419' cardId='0'/></Block>" +
            "<Block T11ID='900002' GROBJTYPE='31' Info='NAME_PACK_TCP.DataOut[0]'>" +
            "<Graphics X='70' Y='20' WIDTH='280' HEIGHT='20'/>" +
            "<Params T11Text='.DataOut[0]' CI='1' CO='1' IsaObjId='17573' cardId='806077'><IV/></Params></Block>" +
            "<Block T11ID='900003' GROBJTYPE='35' Info='AND'>" +
            "<Graphics X='300' Y='200' WIDTH='80' HEIGHT='60'/>" +
            "<Params T11Text='' CI='2' CO='1' IsaObjId='-4' cardId='0'/></Block>" +
            "</Blocks><Links>" +
            "<Link><PointList PL='(350,30);(470,30);'/><FirstPoint FP='900002|False|1|0,0,100,20'/>" +
            "<LastPoint LP='900001|True|input_real|0,0,100,20'/></Link>" +
            "<Link><PointList PL='(640,70);(780,70);'/><FirstPoint FP='900001|False|Result|0,0,100,20'/>" +
            "<LastPoint LP='900003|True|0|0,0,100,20'/></Link>" +
            "<Link><FirstPoint FP='900001|False|Result|0,0,100,20'/>" +
            "<LastPoint LP='900003|True|SET1|0,0,100,20'/></Link>" +
            "</Links></ISAGraf><GrObj>" +
            "<OnePrim SourceT11ID='900001' X='760' Y='30' WIDTH='316' HEIGHT='13' OBJTYPE='1'>" +
            "<PARAMS>[TEXT]=Comment, AdressComment, TypeComment, StationComment\n[FONTID]=0\n" +
            "[USERFONT]=8;Arial;0;0;\n[HINT]=\n[DELTAST]=2\n[LINEHEIGHT]=14</PARAMS></OnePrim>" +
            "<OnePrim X='760' Y='60' WIDTH='100' HEIGHT='20'><PARAMS>[TEXT]=LOOP\n[FONTID]=0\n" +
            "[USERFONT]=16;Trebuchet MS;0;15790320;\n[HINT]=подсказка\n[DELTAST]=2\n[LINEHEIGHT]=0</PARAMS></OnePrim>" +
            "<OnePrim X='760' Y='90' WIDTH='100' HEIGHT='20'><PARAMS>[TEXT]=RED\n[USERFONT]=10;Arial;1;-16777208;\n" +
            "[LINEHEIGHT]=14</PARAMS></OnePrim>" +
            "<OnePrim X='760' Y='120' WIDTH='100' HEIGHT='20'><PARAMS>[TEXT]=Без настроек</PARAMS></OnePrim>" +
            "</GrObj></OnePOU></POUS><ISAOBJSINFO/><ISACARDSINFO/></BufScadaPOUS>").Replace('\'', '"');

        /// <summary>F136: разбор PARAMS подписи — многострочный [TEXT], флаги начертания, COLORREF.</summary>
        private static void StyleParserChecks()
        {
            var multi = PouPreviewTextStyle.Parse(
                "[TEXT]=Строка1\nСтрока2\n[FONTID]=0\n[USERFONT]=9;Arial;2;0;\n[HINT]=\n[DELTAST]=2\n[LINEHEIGHT]=16");
            Check(multi.Text == "Строка1\nСтрока2",
                $"F136: многострочный [TEXT] сохраняется (факт «{multi.Text.Replace("\n", "\\n")}»)");
            Check(multi.Italic && !multi.Bold && Math.Abs(multi.FontSizePt - 9) < 0.01 &&
                  Math.Abs(multi.LineHeight - 16) < 0.01 && multi.FontId == "0",
                "F136: флаг 2 = курсив, 9pt, высота строки 16, [FONTID] отдельно");
            var none = PouPreviewTextStyle.Parse("");
            Check(none.Text.Length == 0 && none.FontFamily == "Arial" && none.ColorHex == "#FF000000",
                "F136: пустые PARAMS — подпись пуста, шрифт по умолчанию");
            var comma = PouPreviewTextStyle.Parse("[TEXT]=X\n[USERFONT]=12,5;Arial;0;0;");
            Check(Math.Abs(comma.FontSizePt - 12.5) < 0.01,
                $"F136: десятичная запятая в размере шрифта (факт {comma.FontSizePt})");
            Check(PouPreviewTextStyle.ColorRefToHex(0) == "#FF000000" &&
                  PouPreviewTextStyle.ColorRefToHex(15790320) == "#FFF0F0F0" &&
                  PouPreviewTextStyle.ColorRefToHex(255) == "#FFFF0000",
                "F136: COLORREF 0x00BBGGRR → #AARRGGBB (0 — чёрный, 255 — красный, 15790320 — серый)");
        }

        /// <summary>F136: окно предпросмотра — переключатель портов и применение настроек текста.</summary>
        private static void PreviewWindowChecks()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml");
            string code = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml.cs");
            Check(xaml.Length > 0 && code.Length > 0, "F136: файлы окна предпросмотра найдены");
            if (xaml.Length == 0 || code.Length == 0) return;
            Check(xaml.Contains("x:Name=\"PortsCheck\"") && xaml.Contains("Content=\"Порты\""),
                "F136: в окне появился переключатель «Порты»");
            Check(code.Contains("AddPort(") && code.Contains("TemplatePouLayout.PortLabelFontSize"),
                "F136: подписи пинов рисуются тем же размером, что учтён в области предпросмотра");
            Check(code.Contains("MakeFontFamily(") && code.Contains("p.LineHeight") &&
                  code.Contains("p.ColorHex") && code.Contains("FontWeights.Bold"),
                "F136: при отрисовке подписи применяются гарнитура/насыщенность/цвет/высота строки");
            Check(code.Contains("PortNames(b.Inputs)") && code.Contains("PortNames(b.Outputs)"),
                "F136: подсказка блока перечисляет входы и выходы");
            RealTemplatePortChecks();
        }

        /// <summary>F136: проверка на реальных шаблонах репозитория (Work\_Шаблоны).</summary>
        private static void RealTemplatePortChecks()
        {
            string dir = @"Work\_Шаблоны";
            if (!System.IO.Directory.Exists(dir)) dir = System.IO.Path.Combine("..", dir);
            if (!System.IO.Directory.Exists(dir)) { Check(false, "F136: папка Work\\_Шаблоны найдена"); return; }
            var files = System.IO.Directory.GetFiles(dir, "*.xml");
            Check(files.Length >= 10, $"F136: шаблоны репозитория найдены (файлов {files.Length})");

            string ai = System.IO.Path.Combine(dir, "MB_AI_REAL32.xml");
            Check(System.IO.File.Exists(ai), "F136: реальный шаблон MB_AI_REAL32.xml найден");
            if (System.IO.File.Exists(ai))
            {
                var doc = TemplatePouLayout.BuildPages(System.IO.File.ReadAllText(ai));
                Check(doc.Error.Length == 0 && doc.Pages.Count > 0,
                    $"F136: реальный шаблон разобран (ошибка: «{doc.Error}»)");
                var page = doc.Pages.FirstOrDefault();
                var master = page?.Blocks.FirstOrDefault(b => b.T11Id == "2523763");
                Check(master != null && master.Ci == 5 && master.Co == 1,
                    $"F136: реальный мастер MB_TO_REAL_CPU850: CI={master?.Ci}, CO={master?.Co}");
                Check(master != null && master.Outputs.Count == 1 && master.Outputs[0].Name == "Result",
                    "F136: реальный мастер — единственный выход Result");
                Check(master != null && new[] { "Byte_0", "Byte_1", "Byte_2", "Byte_3", "bytes_order" }
                          .All(n => master.Inputs.Any(p => p.Name == n)),
                    "F136: реальный мастер — входы Byte_0…Byte_3 и bytes_order");
                var prim = page?.Prims.FirstOrDefault();
                Check(prim != null && prim.Text == "Comment, AdressComment, TypeComment, StationComment" &&
                      prim.FontFamily == "Arial" && prim.FontSizePt == 8 &&
                      Math.Abs(prim.LineHeight - 14) < 0.01 && prim.CharSpacing == 2,
                    "F136: реальная подпись — только [TEXT], 8pt Arial, высота строки 14, DELTAST 2");
            }

            int prims = 0, polluted = 0, ports = 0;
            foreach (var f in files)
            {
                var d = TemplatePouLayout.BuildPages(System.IO.File.ReadAllText(f));
                foreach (var pg in d.Pages)
                {
                    prims += pg.Prims.Count;
                    polluted += pg.Prims.Count(p => p.Text.Contains('['));
                    ports += pg.PortCount;
                }
            }
            Check(prims > 0 && polluted == 0,
                $"F136: ни в одной подписи репозитория нет ключей настройки (подписей {prims}, с «[» — {polluted})");
            Check(ports > 0, $"F136: именованные порты найдены в реальных шаблонах (всего {ports})");
        }
    }
}
