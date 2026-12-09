using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 31. F132: main+RESERVE в одном юните мастера ============

        /// <summary>F132: шаблон, в котором main и RESERVE связаны ОБЩЕЙ логикой (одна
        /// компонента, 6 блоков): REQ → SlaveId обоих мастеров, AND собирает .Busy обоих,
        /// выходы AND → Mode мастеров. Такой юнит = один пакет Modbus с резервированным
        /// соединением к тем же данным (не путать с F73: два отдельных юнита).</summary>
        private static string MergedReserveTemplateXml() => (
            "<?xml version='1.0' encoding='UTF-8'?><BufScadaPOUS><Common/>" +
            "<POUS><OnePOU ID='3001' NAME='MB_TCP_MASTER_PAIR'><PARAMS WIDTH='1000' HEIGHT='1000'/>" +
            "<ISAGraf><Blocks>" +
            "<Block T11ID='771001' GROBJTYPE='37' Info='NAME_PACK_TCP_MAINE'>" +
            "<Graphics X='440' Y='130' WIDTH='150' HEIGHT='310'/>" +
            "<Params T11Text='' CI='7' CO='6' IsaObjId='17573' cardId='771010'><IV/></Params></Block>" +
            "<Block T11ID='771002' GROBJTYPE='37' Info='NAME_PACK_TCP_RESERVE'>" +
            "<Graphics X='440' Y='530' WIDTH='150' HEIGHT='310'/>" +
            "<Params T11Text='' CI='7' CO='6' IsaObjId='17573' cardId='771011'><IV/></Params></Block>" +
            "<Block T11ID='771003' GROBJTYPE='31' Info='NAME_PACK_TCP_REQ'>" +
            "<Graphics X='180' Y='360' WIDTH='190' HEIGHT='20'/>" +
            "<Params T11Text='' CI='1' CO='1' IsaObjId='-13' cardId='771012'><IV>1</IV></Params></Block>" +
            "<Block T11ID='771004' GROBJTYPE='31' Info='NAME_PACK_TCP_MAINE.Busy'>" +
            "<Graphics X='180' Y='180' WIDTH='190' HEIGHT='20'/>" +
            "<Params T11Text='.Busy' CI='1' CO='1' IsaObjId='-9' cardId='771013'><IV/></Params></Block>" +
            "<Block T11ID='771005' GROBJTYPE='31' Info='NAME_PACK_TCP_RESERVE.Busy'>" +
            "<Graphics X='180' Y='300' WIDTH='190' HEIGHT='20'/>" +
            "<Params T11Text='.Busy' CI='1' CO='1' IsaObjId='-9' cardId='771014'><IV/></Params></Block>" +
            "<Block T11ID='771006' GROBJTYPE='36' Info='AND'>" +
            "<Graphics X='240' Y='420' WIDTH='60' HEIGHT='60'/>" +
            "<Params T11Text='' CI='2' CO='2' IsaObjId='0' cardId='0'><IV/></Params></Block>" +
            "</Blocks><Links>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(370,370);(440,200);'/><FirstPoint FP='771003|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771001|True|SlaveId|0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(370,370);(440,600);'/><FirstPoint FP='771003|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771002|True|SlaveId|0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(370,190);(240,440);'/><FirstPoint FP='771004|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771006|True|IN1|0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(370,310);(240,460);'/><FirstPoint FP='771005|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771006|True|IN2|0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(300,450);(440,250);'/><FirstPoint FP='771006|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771001|True|Mode|0,0,100,20'/></Link>" +
            "<Link Negative='false' asPointer='false' UserEdit='false' Color='0' GetBitNum='-1' ConvertTo='0'>" +
            "<PointList PL='(300,480);(440,650);'/><FirstPoint FP='771006|False|0|0,0,100,20'/>" +
            "<LastPoint LP='771002|True|Mode|0,0,100,20'/></Link>" +
            "</Links></ISAGraf></OnePOU></POUS>" +
            "<ISAOBJSINFO><rec ID='17573' Info='MB_TCP_MASTER' LibName='TenixRtLib'/></ISAOBJSINFO>" +
            "<ISACARDSINFO>" +
            "<rec ID='771010' Info='NAME_PACK_TCP_MAINE' IsRetain='-1' Name='' SSize='0' KLPath=''/>" +
            "<rec ID='771011' Info='NAME_PACK_TCP_RESERVE' IsRetain='-1' Name='' SSize='0' KLPath=''/>" +
            "<rec ID='771012' Info='NAME_PACK_TCP_REQ' IsRetain='-1' Name='' SSize='0' KLPath=''/>" +
            "<rec ID='771013' Info='NAME_PACK_TCP_MAINE.Busy' IsRetain='-1' Name='' SSize='0' KLPath=''/>" +
            "<rec ID='771014' Info='NAME_PACK_TCP_RESERVE.Busy' IsRetain='-1' Name='' SSize='0' KLPath=''/>" +
            "</ISACARDSINFO></BufScadaPOUS>").Replace('\'', '"');

        /// <summary>F132: тот же шаблон + третий мастер в общей компоненте (неоднозначный
        /// юнит — 3 мастера: размножение запрещено, Parse невалиден).</summary>
        private static string ThreeMastersTemplateXml()
        {
            string t = MergedReserveTemplateXml();
            t = t.Replace("<Block T11ID=\"771006\"",
                "<Block T11ID=\"771007\" GROBJTYPE=\"37\" Info=\"NAME_PACK_TCP_THIRD\">" +
                "<Graphics X=\"700\" Y=\"900\" WIDTH=\"150\" HEIGHT=\"310\"/>" +
                "<Params T11Text=\"\" CI=\"7\" CO=\"6\" IsaObjId=\"17573\" cardId=\"771016\"><IV/></Params></Block>" +
                "<Block T11ID=\"771006\"");
            return t.Replace("</Links>",
                "<Link Negative=\"false\" asPointer=\"false\" UserEdit=\"false\" Color=\"0\" GetBitNum=\"-1\" ConvertTo=\"0\">" +
                "<PointList PL=\"(370,380);(700,950);\"/><FirstPoint FP=\"771003|False|0|0,0,100,20\"/>" +
                "<LastPoint LP=\"771007|True|SlaveId|0,0,100,20\"/></Link></Links>");
        }

        private static void Test31_F132MergedReserveUnit()
        {
            Log("=== Тест 31: F132 — main+RESERVE одной компонентой = один юнит пакета ===");
            var svc = new ScadaTemplateXmlService();
            string tpl = MergedReserveTemplateXml();

            // —— 1. анализ шаблона (публичный API AnalyzeUnits) ——
            var xdoc = XDocument.Parse(tpl);
            var graf = xdoc.Root!.Element("POUS")!.Element("OnePOU")!.Element("ISAGraf")!;
            var units = ScadaTemplateXmlService.AnalyzeUnits(graf, xdoc.Root!);
            Check(units.Units.Count == 1 && units.Units[0].IsPair,
                $"F132: одна компонента = один юнит main+RESERVE (юнитов {units.Units.Count})");
            Check(units.Units[0].BlockT11.Count == 6,
                $"F132: в юнит входит вся обвязка — 6 блоков (факт {units.Units[0].BlockT11.Count})");

            // —— 2. Parse: шаблон валиден, резерв внутри юнита ——
            var info = svc.Parse(tpl);
            Check(info.Valid, $"F132: шаблон валиден — нет «все мастеры связаны между собой» (ошибка: {info.Error})");
            Check(info.MasterCount == 2 && info.UnitCount == 1 && info.ReserveInUnit && info.Splittable,
                $"F132: мастеров {info.MasterCount}, юнитов {info.UnitCount}, reserveInUnit {info.ReserveInUnit}");
            Check(info.Summary.Contains("резерв"), $"F132: сводка сообщает о резервном юните («{info.Summary}»)");

            // —— 3. генерация: один кластер на main-пакет, twin не отдельный кластер ——
            var packets = MasterPackets();
            // F68: twin-пакет несёт свою копию привязок (как AddReserveTwin в планировщике)
            packets[1].Bindings.Add(new MbBinding
            {
                Tag = "1130-MXA-01501A", Address = 10, Offset = 0, BlockName = packets[1].MasterName,
                DataType = "BOOL", Typno = "P101-T"
            });
            var gen = svc.Write(packets, tpl, new ScadaMbGenSettings());
            var doc = XDocument.Parse(gen.PousXml);
            var blocks = doc.Root!.Descendants("Block").ToList();
            var masterBlocks = blocks.Where(b => (string?)b.Attribute("GROBJTYPE") == "37").ToList();
            var masterNames = masterBlocks.Select(b => (string?)b.Attribute("Info")).ToList();
            Check(gen.ClusterCount == 1 && masterBlocks.Count == 2,
                $"F132: 1 кластер и 2 мастера в нём (кластеров {gen.ClusterCount}, мастеров {masterBlocks.Count})");
            Check(masterNames.Contains("_MB_X_MAIN") && masterNames.Contains("_MB_X_RESERVE"),
                $"F132: имена мастеров из плана main/twin (факт {string.Join(", ", masterNames)})");
            int outLinks = doc.Root.Descendants("Link").Count();
            Check(blocks.Count == 6 && outLinks == 6,
                $"F132: обвязка клонирована один раз — 6 блоков / 6 связей (факт {blocks.Count}/{outLinks})");

            // —— 4. IV: main — параметры пакета, RESERVE — резервного подключения (twin) ——
            string IvOf(string name)
            {
                var b = masterBlocks.FirstOrDefault(x => (string?)x.Attribute("Info") == name);
                return b?.Element("Params")?.Element("IV")?.Value ?? "";
            }
            var ivMain = IvOf("_MB_X_MAIN").Split(',');
            var ivRes = IvOf("_MB_X_RESERVE").Split(',');
            Check(ivMain.Length >= 21 && ivRes.Length >= 21,
                $"F132: IV обоих мастеров заполнены (позиций {ivMain.Length}/{ivRes.Length})");
            Check(ivMain.Length >= 21 && ivRes.Length >= 21 &&
                  ivMain[1] == "7" && ivRes[1] == "8" && ivMain[19] == "10" && ivRes[19] == "11",
                $"F132: SlaveId/IP RESERVE из резервного подключения " +
                $"(main {ivMain[1]}/{ivMain[19]}, reserve {ivRes[1]}/{ivRes[19]})");

            // —— 5. имена логики: токены подменены для обеих сторон ——
            Check(blocks.Any(b => (string?)b.Attribute("Info") == "_MB_X_MAIN.Busy") &&
                  blocks.Any(b => (string?)b.Attribute("Info") == "_MB_X_RESERVE.Busy"),
                "F132: объекты .Busy обеих сторон переименованы по именам мастеров пакета");
            Check(!gen.PousXml.Contains("NAME_PACK_TCP_MAINE") && !gen.PousXml.Contains("NAME_PACK_TCP_RESERVE"),
                "F132: токенов шаблона в результате не осталось");

            // —— 6. метаданные и файл привязок — оба мастера пары ——
            Check(gen.MasterMeta.ContainsKey("_MB_X_MAIN") && gen.MasterMeta.ContainsKey("_MB_X_RESERVE"),
                $"F132: MasterMeta содержит обе стороны (факт {string.Join(", ", gen.MasterMeta.Keys)})");
            Check(gen.BindingsXml.Contains("_MB_X_MAIN.DataOut[") &&
                  gen.BindingsXml.Contains("_MB_X_RESERVE.DataOut["),
                "F132: файл привязок содержит DataOut обоих мастеров");

            // —— 7. без резервного подключения: RESERVE клонирован с параметрами main ——
            var solo = new MbPacketPlan
            {
                No = 1, MasterName = "_MB_X_MAIN",
                Ip1 = 192, Ip2 = 168, Ip3 = 4, Ip4 = 10, Port = 502,
                SlaveId = 7, FuncCode = 3, Address = 10, Count = 5, TimeoutMs = 150
            };
            solo.Bindings.Add(new MbBinding
            {
                Tag = "1130-MXA-01501A", Address = 10, Offset = 0, BlockName = "_MB_X_MAIN",
                DataType = "BOOL", Typno = "P101-T"
            });
            var genSolo = svc.Write(new List<MbPacketPlan> { solo }, tpl, new ScadaMbGenSettings());
            var soloDoc = XDocument.Parse(genSolo.PousXml);
            var soloMasters = soloDoc.Root!.Descendants("Block")
                .Where(b => (string?)b.Attribute("GROBJTYPE") == "37").ToList();
            var soloNames = soloMasters.Select(b => (string?)b.Attribute("Info")).ToList();
            Check(soloMasters.Count == 2 && soloNames.Contains("_MB_X_MAIN_reserve"),
                $"F132: без twin резервный мастер получает имя «{string.Join(", ", soloNames)}»");
            var soloIv = soloMasters.FirstOrDefault(b => (string?)b.Attribute("Info") == "_MB_X_MAIN_reserve")
                ?.Element("Params")?.Element("IV")?.Value.Split(',') ?? Array.Empty<string>();
            Check(soloIv.Length >= 21 && soloIv[19] == "10",
                $"F132: без twin IV резервного мастера — параметры main (IpOctet_4 {soloIv.ElementAtOrDefault(19)})");
            Check(genSolo.Warnings.Any(w => w.Contains("F132") && w.Contains("нет резервного подключения")),
                "F132: предупреждение «RESERVE клонирован с параметрами main»");

            // —— 8. 3 мастера в одной компоненте — не юнит (отказ с понятным текстом) ——
            string three = ThreeMastersTemplateXml();
            var badInfo = svc.Parse(three);
            Check(!badInfo.Valid && badInfo.Error.Contains("юнит"),
                $"F132: 3 мастера в компоненте — шаблон невалиден («{badInfo.Error}»)");
            bool threw = false;
            try { svc.Write(packets, three, new ScadaMbGenSettings()); }
            catch (InvalidOperationException) { threw = true; }
            Check(threw, "F132: Write такого шаблона → InvalidOperationException (как раньше)");

            // —— 9. непригодный шаблон одной группы не обрушивает экспорт ——
            var byPacket = new Dictionary<MbPacketPlan, string> { [packets[0]] = three };
            var split = svc.WriteProtocolSplit(packets, null, tpl, null, new ScadaMbGenSettings(),
                null, "", null, byPacket);
            Check(split.Warnings.Any(w => w.Contains("F132") && w.Contains("не сгенерированы")),
                $"F132: группа с непригодным шаблоном пропущена с предупреждением " +
                $"({split.Warnings.Count(w => w.Contains("F132"))} шт.)");
            Check(split.PousXml.Contains("<BufScadaPOUS"), "F132: результат раздельного экспорта — корректный XML");

            // —— 10. реальный шаблон ModbusTCP_reserv_by_change_v0 из БД Work (копия в %TEMP%) ——
            string srcDb = System.IO.File.Exists(@"Work\BD Modbus 1130-K-301AB.accdb")
                ? @"Work\BD Modbus 1130-K-301AB.accdb"
                : @"..\Work\BD Modbus 1130-K-301AB.accdb";
            if (!System.IO.File.Exists(srcDb))
            {
                Log("F132 (БД): файл БД Work не найден — проверка на реальном шаблоне пропущена");
                return;
            }
            string tmpDb = NewDbPath();
            try
            {
                System.IO.File.Copy(srcDb, tmpDb, true); // оригинал не трогаем
                var app = new AppServices(tmpDb);
                var tpls = app.ModbusBlocks.LoadMasterTemplates();
                var real = tpls.FirstOrDefault(t => t.Name == "ModbusTCP_reserv_by_change_v0");
                Check(real != null,
                    $"F132 (БД): шаблон ModbusTCP_reserv_by_change_v0 найден (всего шаблонов {tpls.Count})");
                if (real != null)
                {
                    var ri = svc.Parse(real.Body);
                    Check(ri.Valid && ri.UnitCount == 1 && ri.ReserveInUnit && ri.MasterCount == 2,
                        $"F132 (БД): один юнит main+RESERVE вместо ошибки (ошибка: {ri.Error})");
                    var rgen = svc.Write(MasterPackets(), real.Body, new ScadaMbGenSettings());
                    var rdoc = XDocument.Parse(rgen.PousXml);
                    int rMasters = ScadaTemplateXmlService.FindMasterElements(rdoc).Count;
                    Check(rgen.ClusterCount == 1 && rMasters == 2,
                        $"F132 (БД): генерация прошла — кластеров {rgen.ClusterCount}, мастеров {rMasters}");
                }
                var oldTpl = tpls.FirstOrDefault(t => t.Name == "ModbusTCP_reserv_v0");
                if (oldTpl != null)
                {
                    var oi = svc.Parse(oldTpl.Body);
                    Check(oi.Valid && oi.UnitCount == 2 && !oi.ReserveInUnit,
                        $"F132 (БД): регресс — «{oldTpl.Name}» по-прежнему 2 юнита мастера " +
                        $"(юнитов {oi.UnitCount}, reserveInUnit {oi.ReserveInUnit})");
                }
                else Log("F132 (БД): шаблон ModbusTCP_reserv_v0 в БД не найден — регресс не проверен");
            }
            finally
            {
                DeleteDb(tmpDb);
            }
        }
    }
}
