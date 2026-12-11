using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// Агрегат служб приложения (создаётся один раз на окно).
    /// Позволяет открыть другой файл базы и переключать целевую таблицу.
    /// </summary>
    public sealed class AppServices
    {
        public string DbPath { get; private set; }
        public EventLogger Log { get; } = new();
        public TableCreator Creator { get; private set; }
        public AuditService Audit { get; private set; }
        public Validator Validator { get; } = new();
        public MappingService Mapping { get; private set; }
        public ExcelExportService Exporter { get; } = new();
        public BackupService Backup { get; private set; }
        public IIOListRepository Repo { get; private set; }
        public ImportService Import { get; private set; }

        /// <summary>F9: разбор карты адресации Modbus + хранилище MODBUS_MAP.</summary>
        public ModbusMapService ModbusMaps { get; private set; }

        /// <summary>F9: связывание IO_LIST с картой Modbus (M_-поля).</summary>
        public ModbusLinkService ModbusLink { get; private set; }

        /// <summary>F9.11: ручные правила связывания IO_LIST ↔ MODBUS_MAP (MODBUS_LINK_RULES).</summary>
        public ModbusLinkRuleService ModbusLinkRules { get; private set; }

        /// <summary>F12: генерация перечня «Тех.объекты» для SCADA (SCADA_TYPE_MAP + SCADA_TEHOBJ_SETTINGS).</summary>
        public ScadaTechObjectService ScadaTechObjects { get; private set; }

        /// <summary>F13: планировщик блоков Modbus для генерации XML SCADA
        /// (SCADA_MB_SETTINGS + SCADA_MB_SLAVE_RULES).</summary>
        public ModbusBlockPlannerService ModbusBlocks { get; private set; }

        /// <summary>F13: генератор XML из шаблона (BufScadaPOUS + файл привязок DataOut).</summary>
        public ScadaTemplateXmlService ModbusBlocksXml { get; } = new();

        /// <summary>F65: генерация экземпляров типовых алгоритмов (SCADA_ALGO_SETTINGS +
        /// SCADA_ALGO_TEMPLATES + SCADA_ALGO_BINDINGS + TYPNO).</summary>
        public ScadaAlgoService AlgoTemplates { get; private set; }

        /// <summary>F65: генератор XML логических схем (замена марок, пагинация файлов).</summary>
        public ScadaAlgoXmlService AlgoXml { get; } = new();


        /// <summary>Текущая целевая таблица (по умолчанию IO_LIST).</summary>
        public string CurrentTable { get; private set; }

        /// <summary>F119: маршрутизация XML-шаблонов по хранилищам (логика → SCADA_ALGO_TEMPLATES,
        /// чтение → SCADA_DATAOUT_TEMPLATES, запись → SCADA_DATAIN_TEMPLATES) + миграция.</summary>
        public ScadaTemplateStore Templates { get; private set; }

        /// <summary>F141: служебные настройки приложения (таблица APP_SETTINGS): выбор полей
        /// аудита импорта сохраняется между запусками и едет вместе с базой.</summary>
        public AppSettingsService AppSettings { get; private set; }

        /// <summary>F147: применение сопоставленных переименований тегов (окно анализа).</summary>
        public TagRenameService TagRename { get; private set; }

        public AppServices(string dbPath)
        {
            DbPath = dbPath;
            Creator = new TableCreator(dbPath);
            Audit = new AuditService(dbPath, Log);
            Mapping = new MappingService(dbPath);
            Backup = new BackupService(dbPath);
            AppSettings = new AppSettingsService(dbPath);
            CurrentTable = Schema.DefaultTable;
            Repo = new IOListRepository(dbPath, CurrentTable, Audit, Log);
            Import = new ImportService(Repo, Validator, Log);
            TagRename = new TagRenameService(Repo, Log); // F147: окно анализа переименований
            ModbusMaps = new ModbusMapService(dbPath);
            ModbusLinkRules = new ModbusLinkRuleService(dbPath);
            ScadaTechObjects = new ScadaTechObjectService(dbPath);
            ModbusBlocks = new ModbusBlockPlannerService(dbPath);
            AlgoTemplates = new ScadaAlgoService(dbPath);
            Templates = new ScadaTemplateStore(dbPath);
            ModbusLink = new ModbusLinkService(Repo, ModbusMaps, Log, Audit, ModbusLinkRules);
            Log.Info($"База данных: {dbPath}");
            // Гарантия служебных таблиц (IO_LIST_Audit, MappingTemplates) при открытии базы
            ServiceSchema.EnsureServiceTables(dbPath);
        }

        /// <summary>Переключиться на другую таблицу той же базы (ТЗ F1.2) + автодополнение колонок.</summary>
        public void UseTable(string tableName)
        {
            CurrentTable = tableName;
            Repo.TableName = tableName;
            if (Creator.TableExists(tableName))
                Creator.EnsureColumns(tableName); // ALTER TABLE ADD недостающих колонок
            Log.Info($"Выбрана таблица: {tableName}");
        }

        /// <summary>Открыть другой файл базы Access (ТЗ F1.1) и создать служебные таблицы при необходимости.</summary>
        public void UseDatabase(string dbPath)
        {
            DbPath = dbPath;
            if (!Creator.DatabaseExists())
            {
                Creator = new TableCreator(dbPath);
                Creator.CreateDatabase();
            }
            Creator = new TableCreator(dbPath);
            Audit = new AuditService(dbPath, Log);
            Mapping = new MappingService(dbPath);
            Backup = new BackupService(dbPath);
            AppSettings = new AppSettingsService(dbPath);
            CurrentTable = Schema.DefaultTable;
            Repo = new IOListRepository(dbPath, CurrentTable, Audit, Log);
            Import = new ImportService(Repo, Validator, Log);
            TagRename = new TagRenameService(Repo, Log); // F147: окно анализа переименований
            ModbusMaps = new ModbusMapService(dbPath);
            ModbusLinkRules = new ModbusLinkRuleService(dbPath);
            ScadaTechObjects = new ScadaTechObjectService(dbPath);
            ModbusBlocks = new ModbusBlockPlannerService(dbPath);
            AlgoTemplates = new ScadaAlgoService(dbPath);
            Templates = new ScadaTemplateStore(dbPath);
            ModbusLink = new ModbusLinkService(Repo, ModbusMaps, Log, Audit, ModbusLinkRules);
            Log.Info($"Открыта база данных: {dbPath}");
            ServiceSchema.EnsureServiceTables(dbPath);
        }
    }
}
