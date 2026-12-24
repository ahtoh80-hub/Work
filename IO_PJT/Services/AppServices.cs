using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// РђРіСЂРµРіР°С‚ СЃР»СѓР¶Р± РїСЂРёР»РѕР¶РµРЅРёСЏ (СЃРѕР·РґР°С‘С‚СЃСЏ РѕРґРёРЅ СЂР°Р· РЅР° РѕРєРЅРѕ).
    /// РџРѕР·РІРѕР»СЏРµС‚ РѕС‚РєСЂС‹С‚СЊ РґСЂСѓРіРѕР№ С„Р°Р№Р» Р±Р°Р·С‹ Рё РїРµСЂРµРєР»СЋС‡Р°С‚СЊ С†РµР»РµРІСѓСЋ С‚Р°Р±Р»РёС†Сѓ.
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

        /// <summary>F9: СЂР°Р·Р±РѕСЂ РєР°СЂС‚С‹ Р°РґСЂРµСЃР°С†РёРё Modbus + С…СЂР°РЅРёР»РёС‰Рµ MODBUS_MAP.</summary>
        public ModbusMapService ModbusMaps { get; private set; }

        /// <summary>F9: СЃРІСЏР·С‹РІР°РЅРёРµ IO_LIST СЃ РєР°СЂС‚РѕР№ Modbus (M_-РїРѕР»СЏ).</summary>
        public ModbusLinkService ModbusLink { get; private set; }

        /// <summary>F9.11: СЂСѓС‡РЅС‹Рµ РїСЂР°РІРёР»Р° СЃРІСЏР·С‹РІР°РЅРёСЏ IO_LIST в†” MODBUS_MAP (MODBUS_LINK_RULES).</summary>
        public ModbusLinkRuleService ModbusLinkRules { get; private set; }

        /// <summary>F12: РіРµРЅРµСЂР°С†РёСЏ РїРµСЂРµС‡РЅСЏ В«РўРµС….РѕР±СЉРµРєС‚С‹В» РґР»СЏ SCADA (SCADA_TYPE_MAP + SCADA_TEHOBJ_SETTINGS).</summary>
        public ScadaTechObjectService ScadaTechObjects { get; private set; }

        /// <summary>F164: РѕР±РЅРѕРІР»РµРЅРёРµ С€РєР°Р» Рё СѓСЃС‚Р°РІРѕРє РІ XML С‚РµС…. РѕР±СЉРµРєС‚РѕРІ SCADA
        /// (SCADA_TEHOBJ_PARAM_RULES + SCADA_ISA_TYPES + РєР»СЋС‡Рё В«ObjParam.*В» РЅР°СЃС‚СЂРѕРµРє).</summary>
        public ScadaTechObjectParamService ScadaObjParams { get; private set; }

        /// <summary>F13: РїР»Р°РЅРёСЂРѕРІС‰РёРє Р±Р»РѕРєРѕРІ Modbus РґР»СЏ РіРµРЅРµСЂР°С†РёРё XML SCADA
        /// (SCADA_MB_SETTINGS + SCADA_MB_SLAVE_RULES).</summary>
        public ModbusBlockPlannerService ModbusBlocks { get; private set; }

        /// <summary>F13: РіРµРЅРµСЂР°С‚РѕСЂ XML РёР· С€Р°Р±Р»РѕРЅР° (BufScadaPOUS + С„Р°Р№Р» РїСЂРёРІСЏР·РѕРє DataOut).</summary>
        public ScadaTemplateXmlService ModbusBlocksXml { get; } = new();

        /// <summary>F65: РіРµРЅРµСЂР°С†РёСЏ СЌРєР·РµРјРїР»СЏСЂРѕРІ С‚РёРїРѕРІС‹С… Р°Р»РіРѕСЂРёС‚РјРѕРІ (SCADA_ALGO_SETTINGS +
        /// SCADA_ALGO_TEMPLATES + SCADA_ALGO_BINDINGS + TYPNO).</summary>
        public ScadaAlgoService AlgoTemplates { get; private set; }

        /// <summary>F65: РіРµРЅРµСЂР°С‚РѕСЂ XML Р»РѕРіРёС‡РµСЃРєРёС… СЃС…РµРј (Р·Р°РјРµРЅР° РјР°СЂРѕРє, РїР°РіРёРЅР°С†РёСЏ С„Р°Р№Р»РѕРІ).</summary>
        public ScadaAlgoXmlService AlgoXml { get; } = new();


        /// <summary>РўРµРєСѓС‰Р°СЏ С†РµР»РµРІР°СЏ С‚Р°Р±Р»РёС†Р° (РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ IO_LIST).</summary>
        public string CurrentTable { get; private set; }

        /// <summary>F119: РјР°СЂС€СЂСѓС‚РёР·Р°С†РёСЏ XML-С€Р°Р±Р»РѕРЅРѕРІ РїРѕ С…СЂР°РЅРёР»РёС‰Р°Рј (Р»РѕРіРёРєР° в†’ SCADA_ALGO_TEMPLATES,
        /// С‡С‚РµРЅРёРµ в†’ SCADA_DATAOUT_TEMPLATES, Р·Р°РїРёСЃСЊ в†’ SCADA_DATAIN_TEMPLATES) + РјРёРіСЂР°С†РёСЏ.</summary>
        public ScadaTemplateStore Templates { get; private set; }

        /// <summary>F141: СЃР»СѓР¶РµР±РЅС‹Рµ РЅР°СЃС‚СЂРѕР№РєРё РїСЂРёР»РѕР¶РµРЅРёСЏ (С‚Р°Р±Р»РёС†Р° APP_SETTINGS): РІС‹Р±РѕСЂ РїРѕР»РµР№
        /// Р°СѓРґРёС‚Р° РёРјРїРѕСЂС‚Р° СЃРѕС…СЂР°РЅСЏРµС‚СЃСЏ РјРµР¶РґСѓ Р·Р°РїСѓСЃРєР°РјРё Рё РµРґРµС‚ РІРјРµСЃС‚Рµ СЃ Р±Р°Р·РѕР№.</summary>
        public AppSettingsService AppSettings { get; private set; }

        /// <summary>F147: РїСЂРёРјРµРЅРµРЅРёРµ СЃРѕРїРѕСЃС‚Р°РІР»РµРЅРЅС‹С… РїРµСЂРµРёРјРµРЅРѕРІР°РЅРёР№ С‚РµРіРѕРІ (РѕРєРЅРѕ Р°РЅР°Р»РёР·Р°).</summary>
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
            TagRename = new TagRenameService(Repo, Log); // F147: РѕРєРЅРѕ Р°РЅР°Р»РёР·Р° РїРµСЂРµРёРјРµРЅРѕРІР°РЅРёР№
            ModbusMaps = new ModbusMapService(dbPath);
            ModbusLinkRules = new ModbusLinkRuleService(dbPath);
            ScadaTechObjects = new ScadaTechObjectService(dbPath);
            ScadaObjParams = new ScadaTechObjectParamService(dbPath); // F164
            ModbusBlocks = new ModbusBlockPlannerService(dbPath);
            AlgoTemplates = new ScadaAlgoService(dbPath);
            Templates = new ScadaTemplateStore(dbPath);
            ModbusLink = new ModbusLinkService(Repo, ModbusMaps, Log, Audit, ModbusLinkRules);
            Log.Info($"Р‘Р°Р·Р° РґР°РЅРЅС‹С…: {dbPath}");
            // Р“Р°СЂР°РЅС‚РёСЏ СЃР»СѓР¶РµР±РЅС‹С… С‚Р°Р±Р»РёС† (IO_LIST_Audit, MappingTemplates) РїСЂРё РѕС‚РєСЂС‹С‚РёРё Р±Р°Р·С‹
            ServiceSchema.EnsureServiceTables(dbPath);
        }

        /// <summary>РџРµСЂРµРєР»СЋС‡РёС‚СЊСЃСЏ РЅР° РґСЂСѓРіСѓСЋ С‚Р°Р±Р»РёС†Сѓ С‚РѕР№ Р¶Рµ Р±Р°Р·С‹ (РўР— F1.2) + Р°РІС‚РѕРґРѕРїРѕР»РЅРµРЅРёРµ РєРѕР»РѕРЅРѕРє.</summary>
        public void UseTable(string tableName)
        {
            CurrentTable = tableName;
            Repo.TableName = tableName;
            if (Creator.TableExists(tableName))
                Creator.EnsureColumns(tableName); // ALTER TABLE ADD РЅРµРґРѕСЃС‚Р°СЋС‰РёС… РєРѕР»РѕРЅРѕРє
            Log.Info($"Р’С‹Р±СЂР°РЅР° С‚Р°Р±Р»РёС†Р°: {tableName}");
        }

        /// <summary>РћС‚РєСЂС‹С‚СЊ РґСЂСѓРіРѕР№ С„Р°Р№Р» Р±Р°Р·С‹ Access (РўР— F1.1) Рё СЃРѕР·РґР°С‚СЊ СЃР»СѓР¶РµР±РЅС‹Рµ С‚Р°Р±Р»РёС†С‹ РїСЂРё РЅРµРѕР±С…РѕРґРёРјРѕСЃС‚Рё.</summary>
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
            TagRename = new TagRenameService(Repo, Log); // F147: РѕРєРЅРѕ Р°РЅР°Р»РёР·Р° РїРµСЂРµРёРјРµРЅРѕРІР°РЅРёР№
            ModbusMaps = new ModbusMapService(dbPath);
            ModbusLinkRules = new ModbusLinkRuleService(dbPath);
            ScadaTechObjects = new ScadaTechObjectService(dbPath);
            ScadaObjParams = new ScadaTechObjectParamService(dbPath); // F164
            ModbusBlocks = new ModbusBlockPlannerService(dbPath);
            AlgoTemplates = new ScadaAlgoService(dbPath);
            Templates = new ScadaTemplateStore(dbPath);
            ModbusLink = new ModbusLinkService(Repo, ModbusMaps, Log, Audit, ModbusLinkRules);
            Log.Info($"РћС‚РєСЂС‹С‚Р° Р±Р°Р·Р° РґР°РЅРЅС‹С…: {dbPath}");
            ServiceSchema.EnsureServiceTables(dbPath);
        }
    }
}
