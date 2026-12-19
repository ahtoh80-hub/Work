using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// F117: описания таблиц и их полей в формате Microsoft Access (DAO-свойство
    /// Description). Заполняются при создании/открытии базы и при создании таблицы:
    /// в Access они видны в конструкторе и в области навигации, а также доступны
    /// через OLE DB schema rowset (DESCRIPTION).
    /// </summary>
    public static class SchemaDescriptions
    {
        /// <summary>DAO dbText — тип свойства Description.</summary>
        private const int DbText = 10;

        /// <summary>Текст последней ошибки заполнения (для журнала/диагностики).</summary>
        public static string? LastError { get; private set; }

        /// <summary>Базы, для которых описания уже успешно заполнены в этой сессии.</summary>
        private static readonly ConcurrentDictionary<string, byte> Ensured =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Очередь DAO-работы для одного выделенного STA-потока (ACE/DAO не любит MTA).</summary>
        private static readonly BlockingCollection<Action> DaoQueue = new();
        private static readonly object DaoWorkerSync = new();
        private static Thread? _daoWorker;
        private static object? _workerEngine;

        /// <summary>Сбросить кэш после создания/изменения таблицы или колонок.</summary>
        public static void Invalidate(string dbPath) => Ensured.TryRemove(dbPath, out _);


        private static readonly Dictionary<string, string> TableMap =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [Schema.DefaultTable] =
                    "Таблица сигналов IO List: импорт из Excel, просмотр/правка, валидация, связывание с MODBUS_MAP и генерация файлов SCADA",
                [Schema.DuplicateTable] =
                    "Копии строк IO_LIST с повторяющимися тегами (структура IO_LIST без уникального индекса Tag)",
                [Schema.ModbusMapTable] =
                    "Карта адресации Modbus: строки Register Table Function 02/03/06 и параметры интерфейса станции",
                [Schema.ModbusLinkRulesTable] =
                    "Ручные правила связывания полей IO_LIST и MODBUS_MAP по маскам (применяются до встроенных ролей)",
                [Schema.ScadaTypeMapTable] =
                    "Маппинг типов данных IO_LIST (M_DataType) в типы объектов SCADA для перечня «Тех.объекты»",
                [Schema.ScadaSettingsTable] =
                    "Настройки окон генерации (Name/Value; Value — MEMO: параметры POU и COLORSTYLES любой длины; Profile — именованный вариант)",
                [Schema.ScadaLinkSettingsTable] =
                    "Настройки связывания IO_LIST с MODBUS_MAP (Name/Value)",
                [Schema.ScadaMbSettingsTable] =
                    "Настройки окна генерации блоков Modbus (XML): пакетирование, шаблоны, шаблоны имён (Name/Value)",
                [Schema.ScadaMbSlaveRulesTable] =
                    "Правила «станция Modbus → SlaveId» и параметры подключения станции (IP, протокол, UART, таймаут)",
                [Schema.ScadaMbTemplateTable] =
                    "Вставленный XML-шаблон генерации блоков Modbus (текущий код окна F13)",
                [Schema.ScadaTypnoMapTable] =
                    "Сопоставление Typno → именованный шаблон Data_Out, эталон и размер переменной",
                [Schema.ScadaDataOutTemplatesTable] =
                    "Именованные XML-шаблоны привязок Data_Out (Body; Typno ссылается на Name)",
                [Schema.ScadaMasterTemplatesTable] =
                    "Именованные мастер-шаблоны блоков Modbus TCP/RTU (Body; Protocol — TCP или RTU)",
                [Schema.ScadaDataInTemplatesTable] =
                    "Именованные XML-шаблоны привязок DataIn (вход записи в Slave; без генерации)",
                [Schema.ScadaTemplateVarsTable] =
                    "Маппинг переменных XML-шаблонов на колонки IO_LIST или литералы; Scope — masterobj/dataout/datain/logic/pouobj",
                [Schema.ScadaPouTypnoMapTable] =
                    "Привязка TYPNO к шаблону библиотеки SCADA (режим генерации логики по IO_LIST)",
                [Schema.ScadaPouTemplateSettingsTable] =
                    "Параметры POU по шаблонам библиотеки: переопределение общих настроек «Pou.*» (марки в POU, имя, раскладка, страница, ID)",
                [Schema.ScadaAlgoSettingsTable] =
                    "Настройки генерации экземпляров типовых алгоритмов (Name/Value)",
                [Schema.ScadaAlgoTemplatesTable] =
                    "Именованные XML-шаблоны логических схем (Body; FilePath — имя файла-источника; Version/SavedAt)",
                [Schema.ScadaAlgoBindingsTable] =
                    "Привязки сигналов шаблона логической схемы к строкам справочника TYPNO",
                [Schema.TypnoTable] =
                    "Справочник TYPNO: типовой алгоритм, маска, суффикс, тип объекта, шаблон и подпись",
                ["IO_LIST_Audit"] =
                    "История изменений IO_LIST: действие, поле, старое/новое значение, документ-источник, автор и время",
                ["MappingTemplates"] =
                    "Шаблоны сопоставления колонок Excel с колонками IO_LIST",
            };

        /// <summary>Общие описания колонок, используемые в нескольких таблицах.</summary>
        private static readonly Dictionary<string, string> CommonColumns =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["ID"] = "Уникальный идентификатор записи (счётчик Access, первичный ключ)",
                ["Name"] = "Имя записи, настройки или шаблона",
                ["Value"] = "Значение настройки в виде строки; смысл определяется полем Name",
                ["Profile"] = "Имя профиля настроек; пусто — профиль «По умолчанию»",
                ["Body"] = "XML-текст шаблона (MEMO; может содержать несколько строк)",
                ["FilePath"] = "Имя файла-источника шаблона БЕЗ пути (F108/F119); данные читаются только из Body",
                ["Version"] = "Версия шаблона; увеличивается при сохранении",
                ["SavedAt"] = "Дата и время последнего сохранения шаблона (yyyy-MM-dd HH:mm:ss)",
                ["Protocol"] = "Протокол связи: TCP или RTU",
                ["Template"] = "Имя шаблона (ссылка на таблицу SCADA_*_TEMPLATES)",
                ["Typno"] = "Типовой алгоритм/тип объекта (TYPNO), например PID1200-01R",
                ["Tag"] = "Тег сигнала; в IO_LIST — уникальный ключ upsert",
                ["System"] = "Система управления (DCS, SIS, GDS, РСУ, ПСБ и т.п.); контекст изменения",
                ["Service"] = "Технологическое описание сигнала (рус.)",
                ["Loop"] = "Технологический контур (Loop)",
                ["Marka"] = "Марка SCADA, сформированная по правилам F27/F12",
                ["Mask"] = "Маска сопоставления: {ИмяКолонки}, литералы, & (граница), * (wildcard)",
                ["FuncCode"] = "Function code Modbus (02/03/06); пусто — без фильтра",
                ["Signal"] = "Имя сигнала в шаблоне логической схемы",
                ["Suffix"] = "Суффикс марки или имени объекта",
                ["ObjType"] = "Тип объекта SCADA",
                ["Constructor"] = "Дополнительная часть марки (конструктор; допускаются {ИмяКолонки})",
                ["Description"] = "Текстовое описание",
                ["Units"] = "Единицы измерения",
                ["Scale"] = "Шкала/диапазон измерения",
                ["LL"] = "Нижняя-нижняя уставка",
                ["LA"] = "Нижняя уставка",
                ["HA"] = "Верхняя уставка",
                ["HH"] = "Верхняя-верхняя уставка",
                ["Source"] = "Исходное значение (например, тип данных IO_LIST)",
                ["Target"] = "Целевое значение (например, тип объекта SCADA)",
                ["Scope"] = "Область применения: master, dataout или datain",
                ["TemplateName"] = "Имя шаблона, к которому относится маппинг",
                ["Var"] = "Имя переменной XML-шаблона",
                ["IoColumn"] = "Колонка IO_LIST — источник значения переменной",
                ["Literal"] = "Литерал — значение переменной, если колонка не задана",
                ["BitMode"] = "Режим привязки: адрес или адрес/бит",
                ["BitNo"] = "Номер бита для режима адрес/бит",
                ["NameSuffix"] = "Суффикс имени объекта мастер-шаблона",
                ["Controller"] = "Имя контроллера IO_LIST (FCS/SIS/GDS)",
                ["Station"] = "Станция Modbus (Slave Station)",
                ["SlaveId"] = "Slave ID станции Modbus (1..255)",
                ["Speed"] = "Скорость обмена интерфейса (для TCP — например 100Mbps)",
                ["Timeout"] = "Таймаут ответа устройства, мс",
                ["Parity"] = "Чётность UART: 0/1 (нет/есть)",
                ["StopBit"] = "Количество стоп-бит UART",
                ["DataBit"] = "Количество бит данных UART",
                ["Reverse"] = "Признак обратного порядка байт/слов",
                ["MaxLength"] = "Максимальная длина пакета Modbus",
                ["MasterTemplate"] = "Имя мастер-шаблона блоков для станции",
                ["Generate"] = "Признак генерации пакетов станции",
                ["IOField"] = "Поле IO_LIST, к которому применяется правило",
                ["MapField"] = "Поле MODBUS_MAP, к которому применяется правило",
                ["Priority"] = "Порядок применения правила: меньше — раньше",
                ["Enabled"] = "Признак включения правила",
                ["TableName"] = "Имя таблицы, к которой относится запись",
                ["ChangeAction"] = "Тип изменения: Insert, Update, Delete, MarkedDelete, TagCleaned, Duplicate, ModbusWarning, ModbusError",
                ["FieldName"] = "Имя изменённого поля",
                ["OldValue"] = "Значение до изменения",
                ["NewValue"] = "Значение после изменения",
                ["ChangedBy"] = "Автор изменения (Windows-логин)",
                ["ChangedAt"] = "Дата и время изменения",
                ["REV_FileName"] = "Имя Excel-файла-источника",
                ["REV_Sheet"] = "Имя вкладки (листа) Excel-источника",
                ["SheetHint"] = "Подсказка по имени вкладки Excel",
                ["HeaderRow"] = "Номер строки заголовков в Excel",
                ["Mappings"] = "JSON/текст сопоставления колонок Excel и IO_LIST",
                ["Author"] = "Автор шаблона",
                ["CreatedAt"] = "Дата и время создания записи",
                ["UpdatedAt"] = "Дата и время последнего изменения записи",
                ["TYPNO"] = "Типовой алгоритм/тип объекта",
                ["Код"] = "Код сигнала из исходной таблицы",
                ["SCS"] = "Принадлежность к SCS (системе управления)",
            };

        /// <summary>Специальные описания колонок по таблицам (перекрывают CommonColumns).</summary>
        private static readonly Dictionary<string, Dictionary<string, string>> TableColumns =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [Schema.ModbusMapTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["MapFile"] = "Имя файла карты адресации Modbus",
                    ["MapSheet"] = "Имя листа Register Table Function 02/03/06",
                    ["MapRow"] = "Номер строки в листе Excel",
                    ["SlaveStation"] = "Slave-станция Modbus (Interface parameters)",
                    ["SlaveIdMain"] = "Slave ID основного подключения",
                    ["SlaveIdBackup"] = "Slave ID резервного подключения",
                    ["Speed"] = "Скорость обмена (Interface parameters)",
                    ["Timeout"] = "Таймаут ответа (Interface parameters)",
                    ["PrfDesignation"] = "Project Functional Designation — функциональное обозначение объекта ПЛК",
                    ["PlcTag"] = "PLC Tag/Variable Name — полное имя переменной ПЛК",
                    ["ObjectTag"] = "Базовый тег объекта (PLC Tag до разделителя)",
                    ["Description"] = "Описание переменной из карты Modbus",
                    ["Units"] = "Единицы измерения из карты Modbus",
                    ["Scale"] = "Шкала из карты Modbus",
                    ["LL"] = "Low Low alarm value из карты Modbus",
                    ["LA"] = "Low alarm value из карты Modbus",
                    ["HA"] = "High alarm value из карты Modbus",
                    ["HH"] = "High High alarm value из карты Modbus",
                    ["Scaling"] = "Коэффициенты масштабирования",
                    ["SigType"] = "Тип сигнала (Impulse/Permanent)",
                    ["RegType"] = "Тип регистра Modbus",
                    ["AddrBit"] = "Адрес регистра или бит из карты Modbus",
                    ["AccessType"] = "Тип доступа (Read/Write)",
                    ["DataType"] = "Тип данных Modbus",
                    ["DcsChannel"] = "Канал РСУ",
                    ["DcsTag"] = "Тег/имя переменной РСУ",
                    ["DcsFunctions"] = "Функции РСУ",
                    ["Note"] = "Примечание строки карты Modbus",
                    ["LinkTag"] = "Тег IO_LIST, сопоставленный строке карты",
                    ["LinkState"] = "Состояние связывания: привязано/не привязано/частично",
                },
                [Schema.ModbusLinkRulesTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["IOField"] = "Поле IO_LIST (Tag/Service/Typno/…), по которому проверяется маска",
                    ["MapField"] = "Поле MODBUS_MAP (PlcTag/Description/…), по которому проверяется маска",
                    ["Mask"] = "Маска сопоставления значений полей; & разделяет компоненты, * — wildcard",
                    ["FuncCode"] = "Дополнительный фильтр Function Code (пусто — без фильтра)",
                    ["Priority"] = "Порядок применения: меньшее значение — раньше",
                    ["Enabled"] = "Правило включено",
                },
                [Schema.ScadaMbSlaveRulesTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Controller"] = "Контроллер IO_LIST, к которому относится станция",
                    ["Station"] = "Станция Modbus (Slave Station)",
                    ["SlaveId"] = "Slave ID станции Modbus (1..255)",
                    ["IpMain"] = "IP-адрес основного подключения",
                    ["IpReserve"] = "IP-адрес резервного подключения",
                    ["M_IP_Main"] = "IP-адрес main из IO_LIST (для подстановки в план)",
                    ["M_IP_Reserve"] = "IP-адрес reserve из IO_LIST",
                    ["M_IP_Mask_Main"] = "Маска подсети main",
                    ["M_IP_Mask_Reserve"] = "Маска подсети reserve",
                    ["M_IP_Port_Main"] = "Порт main",
                    ["M_IP_Port_Reserve"] = "Порт reserve",
                    ["Speed"] = "Скорость обмена (для TCP/RTU)",
                    ["Parity"] = "Чётность UART",
                    ["StopBit"] = "Количество стоп-бит",
                    ["DataBit"] = "Количество бит данных",
                    ["Reverse"] = "Обратный порядок байт/слов",
                    ["Timeout"] = "Таймаут ответа, мс",
                    ["MaxLength"] = "Максимальная длина пакета Modbus",
                    ["MasterTemplate"] = "Устарело (F133): мастер-шаблон станции больше не используется — шаблон задаётся по Typno (SCADA_TYPNO_MAP)",
                    ["Reserve"] = "F133: резервирование мастер-блока — пара main + RESERVE на каждый пакет станции",
                    ["Generate"] = "Генерировать пакеты станции",
                },
                [Schema.ScadaTypnoMapTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Typno"] = "Typno из IO_LIST",
                    ["Template"] = "Имя шаблона Data_Out; пусто — основной шаблон",
                    ["Exemplar"] = "Ключ экземпляра (Disc/NAME OnePOU) в шаблоне",
                    ["Size"] = "Размер переменной: 32bit/16bit/8bit/bit/64bit; пусто — авто",
                },
                ["IO_LIST_Audit"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["TableName"] = "Имя таблицы, в которой произошло изменение",
                    ["Tag"] = "Тег изменённой записи",
                    ["ChangeAction"] = "Тип изменения: Insert/Update/Delete/MarkedDelete/TagCleaned/Duplicate/ModbusWarning/ModbusError",
                    ["FieldName"] = "Имя изменённого поля",
                    ["OldValue"] = "Значение до изменения",
                    ["NewValue"] = "Значение после изменения",
                    ["REV_FileName"] = "Файл-источник изменения",
                    ["REV_Sheet"] = "Вкладка-источник изменения",
                    ["System"] = "Система изменённой записи",
                    ["ChangedBy"] = "Автор изменения (Windows-логин)",
                    ["ChangedAt"] = "Дата и время изменения",
                },
                ["MappingTemplates"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Name"] = "Имя шаблона сопоставления",
                    ["TableName"] = "Таблица IO_LIST, для которой сохранён шаблон",
                    ["SheetHint"] = "Ожидаемое имя вкладки Excel",
                    ["HeaderRow"] = "Номер строки заголовков Excel",
                    ["Mappings"] = "Сопоставление колонок Excel и IO_LIST (JSON)",
                    ["Author"] = "Автор шаблона",
                    ["CreatedAt"] = "Дата создания",
                    ["UpdatedAt"] = "Дата последнего изменения",
                },
                [Schema.ScadaTypeMapTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Source"] = "Тип данных IO_LIST (M_DataType)",
                    ["Target"] = "Тип объекта SCADA (BOOL/INT/WORD/UINT/UDINT/REAL)",
                },
                [Schema.ScadaTemplateVarsTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Scope"] = "Область: masterobj, dataout, datain, logic или pouobj (объекты шаблона библиотеки)",
                    ["TemplateName"] = "Имя шаблона; для scope pouobj — ключ «Тип|ID» шаблона библиотеки",
                    ["Var"] = "Имя переменной XML-шаблона (для pouobj — имя объекта шаблона)",
                    ["IoColumn"] = "Колонка IO_LIST — источник значения",
                    ["Literal"] = "Литерал, если колонка не задана",
                    ["BitMode"] = "Режим: адрес или адрес/бит",
                    ["BitNo"] = "Номер бита",
                    ["NameSuffix"] = "Суффикс имени объекта мастер-шаблона",
                    ["Source"] = "Источник значения объекта шаблона (F144): {var}, IO_LIST или Литерал",
                },
                [Schema.ScadaPouTypnoMapTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Typno"] = "Typno из IO_LIST (ключ привязки)",
                    ["Template"] = "Шаблон библиотеки SCADA: «Тип|ID», имя шаблона или имя типа",
                    ["Note"] = "Примечание к привязке (источник, автор, дата)",
                },
                [Schema.ScadaPouTemplateSettingsTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["TemplateKey"] = "Ключ шаблона библиотеки «Тип|ID» (TEMPLATE/@ID)",
                    ["TemplateName"] = "Имя шаблона библиотеки (TEMPLATE/@Name)",
                    ["OwnerTypeName"] = "Имя библиотечного типа-владельца шаблона",
                    ["TemplateId"] = "ID шаблона в библиотеке (TEMPLATE/@ID)",
                    ["InstancesPerPou"] = "Марок шаблона в одном POU (1…64); пусто — общая настройка",
                    ["PouNameTemplate"] = "Шаблон имени POU ({Марка} {Шаблон} {№}…); пусто — общая настройка",
                    ["InstanceLayout"] = "Раскладка экземпляров: Вертикально/Горизонтально/Сетка",
                    ["InstanceColumns"] = "Столбцов в раскладке «Сетка»",
                    ["InstanceGapX"] = "Зазор между экземплярами по X",
                    ["InstanceGapY"] = "Зазор между экземплярами по Y",
                    ["AutoGrowPage"] = "Страница POU под раскладку: 1/0 (пусто — общая настройка)",
                    ["PouWidth"] = "Ширина страницы POU (0 — из шаблона)",
                    ["PouHeight"] = "Высота страницы POU (0 — из шаблона)",
                    ["PouPerFile"] = "POU в одном файле (0 — без ограничения)",
                    ["IncludeLabels"] = "Включать подписи схемы: 1/0",
                    ["CoveredLabelsInBlock"] = "Текст подписей из-под блоков — в блок: 1/0",
                    ["CoveredLabelsInCardBlocks"] = "…и в блоки с карточкой (T11Text входит в тег): 1/0",
                    ["DropCoveredLabels"] = "Не выводить перекрытые блоком подписи: 1/0",
                    ["BasePouId"] = "Первый ID POU для этого шаблона",
                    ["BasePouNum"] = "Первый номер POU для этого шаблона",
                    ["BaseT11Id"] = "Первый ID элементов схемы (блоки/связи/подписи)",
                    ["BaseCardId"] = "Первый ID карточек шаблона",
                    ["IdStride"] = "Шаг ID между POU",
                },
                [Schema.ScadaAlgoBindingsTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Template"] = "Имя шаблона логической схемы",
                    ["Signal"] = "Имя сигнала в шаблоне",
                    ["Mask"] = "Маска/шаблон марки из TYPNO",
                    ["Suffix"] = "Суффикс марки",
                    ["ObjType"] = "Тип объекта SCADA",
                    ["Constructor"] = "Дополнительная часть марки (структуры {ИмяКолонки})",
                },
                [Schema.TypnoTable] = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["№"] = "Порядковый номер строки справочника",
                    ["TYPNO"] = "Типовой алгоритм/тип объекта",
                    ["Маска"] = "Маска формирования марки",
                    ["Суффикс"] = "Суффикс марки",
                    ["Тип объекта"] = "Тип объекта SCADA",
                    ["TYPNO описание"] = "Описание типового алгоритма",
                    ["Шаблон"] = "Имя шаблона логической схемы",
                    ["Шаблон описание"] = "Описание шаблона",
                    ["Подпись"] = "Подпись/пояснение строки",
                },
            };

        /// <summary>Описание таблицы; для пользовательской таблицы — понятное общее описание.</summary>
        public static string TableDescription(string tableName, bool dataTable)
        {
            if (TableMap.TryGetValue(tableName, out var description)) return description;
            if (dataTable)
                return "Таблица сигналов IO List: пользовательская таблица со структурой IO_LIST (Tag и M_-поля)";
            return $"Пользовательская таблица базы данных IO_PJT: {tableName}";
        }

        /// <summary>Описание поля: специальное для таблицы, общее или из UI-реестра IO_LIST.</summary>
        public static string ColumnDescription(string tableName, string column, bool dataTable)
        {
            if (TableColumns.TryGetValue(tableName, out var tableColumns) &&
                tableColumns.TryGetValue(column, out var description))
                return description;
            if (CommonColumns.TryGetValue(column, out description)) return description;
            if (FieldDescriptions.TryGet(column, out description)) return description;
            if (dataTable && column.StartsWith("column", StringComparison.OrdinalIgnoreCase))
                return "Дополнительное поле IO_LIST для колонки Excel вне типовой структуры";
            return $"Поле {column} таблицы {tableName}: назначение не описано (пользовательское/служебное поле)";
        }

        /// <summary>
        /// F117: заполнить описания. DAO/ACE работает в выделенном STA-потоке;
        /// все вызовы ставятся в очередь, чтобы один DBEngine переиспользовался.
        /// </summary>
        public static bool Ensure(string dbPath)
        {
            if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            {
                LastError = "Файл базы данных не найден";
                return false;
            }
            if (Ensured.ContainsKey(dbPath)) return true;
            StartDaoWorker();
            bool result = false;
            using var done = new ManualResetEventSlim(false);
            DaoQueue.Add(() =>
            {
                try { result = EnsureCore(dbPath); }
                catch (Exception ex) { LastError = ex.Message; }
                finally { done.Set(); }
            });
            if (!done.Wait(TimeSpan.FromSeconds(60)))
            {
                LastError = "Таймаут заполнения описаний таблиц/полей";
                return false;
            }
            return result;
        }

        /// <summary>Один STA-поток на процесс: DBEngine создаётся один раз и живёт до выхода.</summary>
        private static void StartDaoWorker()
        {
            lock (DaoWorkerSync)
            {
                if (_daoWorker != null) return;
                _daoWorker = new Thread(() =>
                {
                    foreach (var work in DaoQueue.GetConsumingEnumerable())
                    {
                        try { work(); }
                        catch (Exception ex) { LastError = ex.Message; }
                    }
                })
                {
                    IsBackground = true,
                    Name = "F117-SchemaDescriptions"
                };
                _daoWorker.SetApartmentState(ApartmentState.STA);
                _daoWorker.Start();
            }
        }

        /// <summary>
        /// F117: идемпотентно заполнить описания таблиц/полей через DAO (Microsoft Access
        /// Database Engine). Пустые описания заполняются, уже заданные пользователем не
        /// перезаписываются. Сбой DAO не мешает работе приложения.
        /// </summary>
        private static bool EnsureCore(string dbPath)
        {
            LastError = null;
            if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            {
                LastError = "Файл базы данных не найден";
                return false;
            }
            if (Ensured.ContainsKey(dbPath)) return true;

            Type? daoType = Type.GetTypeFromProgID("DAO.DBEngine.120")
                ?? Type.GetTypeFromProgID("DAO.DBEngine.36");
            if (daoType == null)
            {
                LastError = "DAO.DBEngine не зарегистрирован (нужен Microsoft Access Database Engine)";
                return false;
            }

            object? database = null;
            bool ok = true;
            try
            {
                if (_workerEngine == null)
                    _workerEngine = Activator.CreateInstance(daoType);
                dynamic dao = _workerEngine!;
                database = dao.OpenDatabase(dbPath, false, false);
                dynamic db = database!;
                dynamic tableDefs = db.TableDefs;
                int tableCount = Convert.ToInt32(tableDefs.Count);
                for (int i = 0; i < tableCount; i++)
                {
                    try
                    {
                        dynamic table = tableDefs[i];
                        string tableName = Convert.ToString(table.Name) ?? "";
                        if (tableName.Length == 0 ||
                            tableName.StartsWith("MSys", StringComparison.OrdinalIgnoreCase) ||
                            tableName.StartsWith("~", StringComparison.Ordinal))
                            continue;

                        dynamic fields = table.Fields;
                        var fieldNames = new List<string>();
                        int fieldCount = Convert.ToInt32(fields.Count);
                        for (int j = 0; j < fieldCount; j++)
                        {
                            dynamic field = fields[j];
                            fieldNames.Add(Convert.ToString(field.Name) ?? "");
                        }

                        bool dataTable = IsDataTable(fieldNames);
                        SetDescription(table, TableDescription(tableName, dataTable));

                        for (int j = 0; j < fieldCount; j++)
                        {
                            dynamic field = fields[j];
                            string fieldName = Convert.ToString(field.Name) ?? "";
                            SetDescription(field,
                                ColumnDescription(tableName, fieldName, dataTable));
                        }
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        LastError = ex.Message;
                    }
                }
            }
            catch (Exception ex)
            {
                ok = false;
                LastError = ex.Message;
            }
            finally
            {
                if (database != null)
                {
                    try { ((dynamic)database).Close(); } catch { /* уже закрыта */ }
                    try { Marshal.ReleaseComObject(database); } catch { /* ignore */ }
                }
            }
            if (ok) Ensured[dbPath] = 0;
            return ok;
        }


        /// <summary>Записать DAO-свойство Description, если оно пустое/отсутствует.</summary>
        private static bool SetDescription(dynamic target, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            object? propertyObj = null;
            try
            {
                dynamic properties = target.Properties;
                try
                {
                    propertyObj = properties["Description"];
                    dynamic existing = propertyObj!;
                    string current = Convert.ToString(existing.Value) ?? "";
                    if (current.Trim().Length > 0) return false;
                    existing.Value = text;
                    return true;
                }
                catch (Exception)
                {
                    propertyObj = null;
                }

                propertyObj = target.CreateProperty("Description", DbText, text, false);
                dynamic created = propertyObj!;
                properties.Append(created);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>Таблица содержит структуру IO_LIST (Tag + M_-поля), включая копии и backup-таблицы.</summary>
        private static bool IsDataTable(IEnumerable<string> columns)
        {
            var set = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
            return set.Contains("Tag") && set.Contains("M_PlcTag") && set.Contains("M_Address");
        }
    }
}
