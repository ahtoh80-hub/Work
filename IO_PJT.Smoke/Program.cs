using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    /// <summary>Смоук-тесты IO_PJT — сквозные проверки основного функционала (см. ТЗ.md):
    /// 1 схема БД, 2 импорт/upsert IO_LIST + аудит, 3 импорт карты MODBUS_MAP (сравнение),
    /// 4 маски связывания, 5 связывание + адресация, 6 план блоков, 7 генерация XML,
    /// 8 объекты мастер-шаблона (F101), 15–17 F115/F116/F117. Внешние файлы не нужны: данные
    /// создаются в коде, БД — временная .accdb в %TEMP%. Код выхода: 0 — всё OK, 1 — есть FAIL.</summary>
    public static partial class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool cond, string name)
        {
            if (cond) { _passed++; Console.WriteLine($"  OK   {name}"); }
            else { _failed++; Console.WriteLine($"  FAIL {name}"); }
        }

        private static void Log(string message)
        {
            Console.WriteLine($"  LOG  {message}");
        }

        /// <summary>Каждый тест изолирован: исключение = FAIL теста, остальные продолжают работу.</summary>
        private static void RunTest(string title, Action body)
        {
            Console.WriteLine($"== {title} ==");
            try { body(); }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"  FAIL исключение: {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"  LOG  стек: {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
            }
        }

        public static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            RunTest("1. Схема БД и реестр колонок", TestSchema);
            RunTest("2. IO_LIST: upsert и аудит", TestIoListUpsert);
            RunTest("3. Импорт карты MODBUS_MAP (сравнение)", TestMapImport);
            RunTest("4. Маски связывания", TestMasks);
            RunTest("5. Связывание и адресация Modbus", TestLinkAndAddressing);
            RunTest("6. План блоков (пакеты)", TestBlockPlan);
            RunTest("7. Генерация XML мастер-блоков", TestGenerateXml);
            RunTest("8. Объекты мастер-шаблона (F101)", TestMasterObjects);
            RunTest("9. Реальный мастер-шаблон", TestRealTemplate);
            RunTest("10. БАГ: объекты мастер-шаблона с .Busy/.Error", Test10_MasterObjectsBug);
            RunTest("10.1. Простая проверка методов маппинга", Test10_MasterObjectsBugSimple);
            RunTest("11. F105: удаление непривязанных битовых объектов", Test11_UnboundBits);
            RunTest("12. F106: точка в именах не заменяется на _", Test12_DotName);
            RunTest("13. F108: шаблоны только из БД (без внешних путей)", Test13_TemplatesFromDb);
            RunTest("14. F113: M_Bit из M_Address", Test14_FillBitFromAddress);
            RunTest("15. F115: master-объекты в логических шаблонах", Test15_F115LogicMasterObjects);
            RunTest("16. F116: шаблоны Typno при «Сохранить настройки»", Test16_F116TypnoTemplatePreserve);
            RunTest("17. F117: описания таблиц/полей Access", Test17_F117SchemaDescriptions);
            RunTest("19. F119: логика только в SCADA_ALGO_TEMPLATES", Test19_F119LogicTemplates);
            RunTest("20. F120: пустой «Эталон» Typno (тип по M_DataType)", Test20_F120TypnoEmptyExemplar);
            RunTest("21. F121: тип по умолчанию в SCADA_TYPE_MAP", Test21_F121TypeMapDefault);
            RunTest("22. F123: мастер-шаблон Modbus по Typno", Test22_F123TypnoMasterTemplate);
            RunTest("23. F124: M_Typno для Modbus", Test23_F124MTypnoModbus);
            RunTest("24. F125: TCP/RTU-шаблоны по протоколу", Test24_F125MasterTemplateDefaults);
            RunTest("25. F126: минимальная достаточность данных", Test25_F126MissingFields);
            RunTest("26. F127: копирование настроек объектов", Test26_F127CopyProps);
            RunTest("27. F128: предпросмотр POU шаблона", Test27_F128PouPreview);
            RunTest("28. F129: недопустимые символы XML / экспорт POU", Test28_F129XmlGuard);
            RunTest("29. F130: пропорциональное растягивание колонок таблиц", Test29_F130GridStretch);
            RunTest("30. F131: таблица привязок — имя, ползунок, опечатки", Test30_F131BindingsTable);
            RunTest("31. F132: main+RESERVE — один юнит мастера", Test31_F132MergedReserveUnit);
            RunTest("32. F133: резервирование станции вместо мастер-шаблона", Test32_F133StationReserveFlag);
            RunTest("33. F134: активные шаблоны в перечнях, легаси-миграция", Test33_F134TemplateLibrary);
            RunTest("34. F136: порты предпросмотра POU и шрифт подписей", Test34_F136PouPreviewPorts);
            RunTest("35. F137: предпросмотр POU по строке превью", Test35_F137GeneratedPreview);
            RunTest("36. F138: перенос удаляемых сигналов в IO_LIST_DEL", Test36_F138DeletedArchive);
            RunTest("37. F139: идентичность документа «файл + вкладка»", Test37_F139DocumentIdentity);
            RunTest("38. F140: архив IO_LIST_DEL — просмотр и восстановление", Test38_F140DeletedRestore);
            RunTest("39. F141: поля, участвующие в аудите импорта", Test39_F141AuditFields);
            RunTest("40. F142: библиотека типов SCADA и структура схем", Test40_F142ScadaLibrary);
            RunTest("41. F143: привязка карточек мастеров (склейка проходов)", Test41_F143CardBinding);
            RunTest("42. F144: объекты шаблонов библиотеки и генерация POU", Test42_F144PouObjects);
            RunTest("43. F145: {M_BusBlock} в объектах data-шаблонов", Test43_F145BusBlockToken);
            RunTest("44. F146: выгрузка аудита в Excel по полям", Test44_F146AuditFieldExport);
            RunTest("45. F147: переименование тегов (удалённый ↔ добавленный)", Test45_F147TagRename);
            RunTest("46. F148: перечень тех.объектов в .xls (97-2003)", Test46_F148TechObjectXls);
            RunTest("47. F149: замена шаблона при импорте (ревизия, маппинг, разделители)", Test47_F149TemplateReplace);
            RunTest("48. F150: одна кнопка сохранения, имя мастера в шаблонах, «По шаблону»", Test48_F150MasterNames);
            RunTest("49. F152: «рука» и зум колесом мыши в предпросмотре POU", Test49_F152PouPreviewPan);
            RunTest("50. F153: руководство пользователя в HTML и кнопка Help", Test50_F153HtmlManual);
            RunTest("51. F154: полный POU по перечню тех.объектов (карточки, IV, Classic-формат)", Test51_F154FullPou);
            RunTest("52. F155: несколько марок в одном POU (имя POU, раскладка)", Test52_F155MultiInstance);
            RunTest("53. F156: палитра цветовых стилей (COLORSTYLES) в POU", Test53_F156ColorStyles);
            RunTest("54. F157: параметры POU по шаблонам (общие + переопределения)", Test54_F157TemplateSettings);
            RunTest("55. F159: рамки и линии шаблона — графика POU, а не блоки FBD", Test55_F159GraphicLayer);
            RunTest("56. F160: имя доп-стиля ID 160 — «№», а не «N?»", Test56_F160StyleName);
            RunTest("57. F161: текст перекрытой подписи — только в безопасный блок", Test57_F161CoveredLabels);
            RunTest("58. F163: код для вставки в POU (.txt, формат копирования SCADA)", Test58_F163ClipboardPou);
            RunTest("59. F164: шкалы и уставки в XML тех. объектов", Test59_F164ObjParams);
            RunTest("60. F165: объединение разных шаблонов одного классификатора на одном POU", Test60_F165MergedPou);
            Console.WriteLine($"ИТОГО: OK {_passed}, FAIL {_failed}");
            return _failed == 0 ? 0 : 1;
        }

        // ===== общие помощники =====

        private static string NewDbPath() =>
            Path.Combine(Path.GetTempPath(), $"iosmoke_{Guid.NewGuid():N}.accdb");

        private static void DeleteDb(string path)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); // освободить handle ACE
            try { File.Delete(path); } catch { /* мог остаться lock */ }
        }

        /// <summary>Новая БД: служебные таблицы + IO_LIST + MODBUS_MAP.</summary>
        private static TableCreator CreateDb(string path)
        {
            var creator = new TableCreator(path);
            creator.CreateDatabase();
            creator.EnsureServiceTables();
            creator.CreateDataTable(Schema.DefaultTable);
            new ModbusMapService(path).EnsureTable();
            return creator;
        }

        private static IoPoint MakePoint(string tag, string ioType, string service) => new()
        {
            Identification = new Identification { Tag = tag, IoType = ioType, System = "РСУ" },
            Signal = new Signal { Service = service },
            Revision = new Revision { FileName = "smoke.xlsx", Sheet = "ALL" }
        };

        private const string Ip10 = "192.168.4.10(Default)\n255.255.255.0\nport 502";
        private const string Ip12 = "192.168.4.12(Default)\n255.255.255.0\nport 502";
    }
}
