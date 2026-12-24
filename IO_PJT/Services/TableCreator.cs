using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// Создание базы Access и таблиц по DDL из раздела Б8 IOclass.md (ТЗ F1).
    /// Имя таблицы данных может быть любым, по умолчанию — IO_LIST.
    /// </summary>
    public sealed class TableCreator : ITableCreator
    {
        private readonly string _dbPath;

        public TableCreator(string dbPath) => _dbPath = dbPath;

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>Строка соединения без таймаутов — для ADOX (Catalog.Create не принимает
        /// дополнительные ключи OLE DB вроде Connect Timeout).</summary>
        private string ConnStrRaw => $"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={_dbPath};";

        /// <summary>Файл базы существует.</summary>
        public bool DatabaseExists() => File.Exists(_dbPath);

        /// <summary>Создать базу с нуля + служебные таблицы (аудит и шаблоны маппинга).</summary>
        public void CreateDatabase()
        {
            if (DatabaseExists()) return;

            // Способ создания .accdb — ADOX (Microsoft Access Database Engine)
            Type? catalogType = Type.GetTypeFromProgID("ADOX.Catalog")
                ?? throw new InvalidOperationException(
                    "Провайдер ADOX недоступен. Установите Microsoft Access Database Engine (ACE OLEDB).");

            object? catalog = Activator.CreateInstance(catalogType);
            try
            {
                dynamic cat = catalog!;
                cat.Create(ConnStrRaw);
            }
            finally
            {
                if (catalog != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(catalog);
            }

            // Служебные таблицы: история изменений и шаблоны маппинга
            Execute(Schema.CreateAuditTable);
            Execute(Schema.CreateMappingTemplatesTable);
        }

        /// <summary>Список пользовательских таблиц базы (без системных MSys*).</summary>
        public IReadOnlyList<string> GetTableNames()
        {
            var result = new List<string>();
            using var cn = Open();
            var dt = cn.GetSchema("Tables", new[] { null, null, null, "TABLE" });
            foreach (DataRow row in dt.Rows)
            {
                string name = row["TABLE_NAME"]?.ToString() ?? "";
                if (!name.StartsWith("~") && !name.StartsWith("MSys"))
                    result.Add(name);
            }
            return result;
        }

        /// <summary>Проверка существования таблицы.</summary>
        public bool TableExists(string tableName)
        {
            using var cn = Open();
            var dt = cn.GetSchema("Tables", new[] { null, null, tableName, "TABLE" });
            return dt.Rows.Count > 0;
        }

        /// <summary>Создать таблицу данных с нуля (F1.3): структура + уникальный индекс Tag.</summary>
        public void CreateDataTable(string tableName)
        {
            if (TableExists(tableName))
                throw new InvalidOperationException($"Таблица [{tableName}] уже существует — укажите другое имя.");

            Execute(Schema.CreateTable(tableName));
            Execute(Schema.CreateTagIndex(tableName)); // ключевое поле Tag (F4.3)
        }

        /// <summary>F2.17: гарантия таблицы копий IO_LIST_DublicateTag — структура = IO_LIST,
        /// но без уникального индекса Tag (все копии повторяющихся тегов). Идемпотентно;
        /// вызывается перед импортом, чтобы копии писались без сбоев.</summary>
        public void EnsureDuplicateTagTable()
        {
            if (!DatabaseExists()) return;
            if (!TableExists(Schema.DuplicateTable))
            {
                Execute(Schema.CreateTable(Schema.DuplicateTable)); // без CreateTagIndex — копии без ограничения
            }
            else
                EnsureColumns(Schema.DuplicateTable); // миграция: недостающие колонки (как у IO_LIST)
        }

        /// <summary>F138: гарантия таблицы перенесённых удаляемых сигналов IO_LIST_DEL — структура =
        /// IO_LIST (все колонки + ID), без уникального индекса Tag (история переносов: тег может
        /// попасть повторно). F140: плюс служебная колонка SRC_Table (таблица-источник строки).
        /// Идемпотентно; вызывается перед импортом и при открытии базы, чтобы перенос удаляемых
        /// строк (замена документов / режим «Заменить») не падал без таблицы.</summary>
        public void EnsureDeletedTable()
        {
            if (!DatabaseExists()) return;
            if (!TableExists(Schema.DeletedTable))
            {
                Execute(Schema.CreateTable(Schema.DeletedTable)); // без CreateTagIndex — история, не справочник
            }
            else
                EnsureColumns(Schema.DeletedTable); // миграция: недостающие колонки (как у IO_LIST)

            // F140: служебные колонки источника — миграция архивов, созданных в F138
            var cols = new HashSet<string>(GetColumns(Schema.DeletedTable), StringComparer.OrdinalIgnoreCase);
            if (!cols.Contains(Schema.DeletedSourceColumn))
                Execute($"ALTER TABLE [{Schema.DeletedTable}] ADD COLUMN {Schema.DeletedSourceColumnDdl}");
            if (!cols.Contains(Schema.DeletedSourceIdColumn))
                Execute($"ALTER TABLE [{Schema.DeletedTable}] ADD COLUMN {Schema.DeletedSourceIdColumnDdl}");
        }

        /// <summary>Колонки таблицы в порядке следования.</summary>
        public IReadOnlyList<string> GetColumns(string tableName)
        {
            var result = new List<string>();
            using var cn = Open();
            var dt = cn.GetSchema("Columns", new[] { null, null, tableName, null });
            var rows = dt.Select(null, "ORDINAL_POSITION");
            foreach (DataRow row in rows)
                result.Add(row["COLUMN_NAME"]?.ToString() ?? "");
            return result;
        }

        /// <summary>F155.1: длины текстовых колонок (CHARACTER_MAXIMUM_LENGTH; 0 — MEMO/не текст).
        /// Одно чтение схемы на таблицу — дешевле для ACE OLEDB, чем запрос на каждую колонку.</summary>
        public Dictionary<string, int> GetColumnLengths(string tableName)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using var cn = Open();
            var dt = cn.GetSchema("Columns", new[] { null, null, tableName, null });
            foreach (DataRow row in dt.Rows)
            {
                string name = row["COLUMN_NAME"]?.ToString() ?? "";
                if (name.Length == 0) continue;
                object? len = dt.Columns.Contains("CHARACTER_MAXIMUM_LENGTH")
                    ? row["CHARACTER_MAXIMUM_LENGTH"]
                    : null;
                result[name] = len == null || len == DBNull.Value ? 0 : Convert.ToInt32(len);
            }
            return result;
        }

        /// <summary>F155.1: максимальная длина текстовой колонки (255 у TEXT(255);
        /// 0 — MEMO/не текст), нужна для миграций «расширить колонку».</summary>
        public int GetColumnLength(string tableName, string columnName) =>
            GetColumnLengths(tableName).TryGetValue(columnName, out int length) ? length : 0;

        /// <summary>
        /// Гарантия служебных таблиц: создаёт IO_LIST_Audit и MappingTemplates,
        /// если их нет (идемпотентно). Вызывается ServiceSchema перед записью.
        /// Существующие таблицы аудита дополняются контекстными колонками (F7.6, ALTER TABLE ADD).
        /// </summary>
        public void EnsureServiceTables()
        {
            if (!DatabaseExists()) return;
            // F45: одно перечисление таблиц (GetTableNames) вместо ~20 отдельных TableExists —
            // каждый открывал соединение и запрашивал GetSchema (медленно у ACE OLEDB); окно F13
            // зовёт EnsureTables на каждом чтении настроек/правил/маппинга шаблонов
            var tables = new HashSet<string>(GetTableNames(), StringComparer.OrdinalIgnoreCase);
            if (!tables.Contains("IO_LIST_Audit"))
            {
                Execute(Schema.CreateAuditTable);
            }
            else
            {
                // F7.6: миграция старых таблиц аудита — добавить REV_FileName/System при отсутствии
                var auditCols = new HashSet<string>(GetColumns("IO_LIST_Audit"), StringComparer.OrdinalIgnoreCase);
                foreach (var col in Schema.AuditContextColumns)
                    if (!auditCols.Contains(col))
                        Execute($"ALTER TABLE [IO_LIST_Audit] ADD COLUMN [{col}] TEXT(255)");
                // F147: процент совпадения пары «переименование тега» (числовая колонка аудита)
                foreach (var col in Schema.AuditNumericColumns)
                    if (!auditCols.Contains(col))
                        Execute($"ALTER TABLE [IO_LIST_Audit] ADD COLUMN [{col}] LONG");
            }
            if (!tables.Contains("MappingTemplates"))
                Execute(Schema.CreateMappingTemplatesTable);
            // F138/F140: таблица перенесённых удаляемых сигналов (полная копия строк IO_LIST +
            // служебная SRC_Table) — гарантия, чтобы перенос при импорте и восстановление не
            // зависели от того, открывали ли окно импорта. EnsureDeletedTable идемпотентен и
            // добавляет колонки в архив, созданный в F138.
            EnsureDeletedTable();
            if (!tables.Contains(Schema.ModbusMapTable))
            {
                Execute(Schema.CreateModbusMapTable);
            }
            else
            {
                // F9.3: миграция старых MODBUS_MAP — добавить LinkTag/LinkState при отсутствии
                var mapCols = new HashSet<string>(GetColumns(Schema.ModbusMapTable), StringComparer.OrdinalIgnoreCase);
                if (!mapCols.Contains("LinkTag"))
                    Execute($"ALTER TABLE [{Schema.ModbusMapTable}] ADD COLUMN [LinkTag] TEXT(255)");
                if (!mapCols.Contains("LinkState"))
                    Execute($"ALTER TABLE [{Schema.ModbusMapTable}] ADD COLUMN [LinkState] TEXT(255)");
            }
            // F9.11: ручные правила связывания IO_LIST ↔ MODBUS_MAP (окно «Правила связывания Modbus…»)
            if (!tables.Contains(Schema.ModbusLinkRulesTable))
                Execute(Schema.CreateModbusLinkRulesTable);
            else
            {
                // п.10: миграция — колонка Mask (маска сопоставления) в старых базах
                var lrCols = new HashSet<string>(GetColumns(Schema.ModbusLinkRulesTable),
                    StringComparer.OrdinalIgnoreCase);
                if (!lrCols.Contains("Mask"))
                    Execute($"ALTER TABLE [{Schema.ModbusLinkRulesTable}] ADD COLUMN [Mask] TEXT(255)");
                // F99: шаблоны TagPattern/ValuePattern заменены маской — физически удаляются
                // из существующих баз (данные шаблонов не переносятся: связывание их не
                // использовало). Повтор безопасен: проверяем наличие колонки; сбой (база
                // занята и т.п.) не мешает открытию — удаление повторится при следующем запуске.
                foreach (var old in new[] { "TagPattern", "ValuePattern" })
                    if (lrCols.Contains(old))
                        try { Execute($"ALTER TABLE [{Schema.ModbusLinkRulesTable}] DROP COLUMN [{old}]"); }
                        catch (Exception) { /* повтор при следующем открытии */ }
            }
            // F69: настройки связывания — поле-источник Service (SCADA_LINK_SETTINGS)
            if (!tables.Contains(Schema.ScadaLinkSettingsTable))
                Execute(Schema.CreateScadaLinkSettingsTable);
            // F12: таблицы генерации перечня «Тех.объекты» (SCADA → меню SCADA)
            if (!tables.Contains(Schema.ScadaTypeMapTable))
            {
                Execute(Schema.CreateScadaTypeMapTable);
                SeedScadaTypeMap();
            }
            if (!tables.Contains(Schema.ScadaSettingsTable))
                Execute(Schema.CreateScadaSettingsTable);
            else
            {
                // F57: миграция старых баз — колонка Profile (именованные варианты настроек)
                // F155.1: и расширение [Value] до MEMO — одно чтение схемы на обе проверки
                var stCols = GetColumnLengths(Schema.ScadaSettingsTable);
                if (!stCols.ContainsKey("Profile"))
                    Execute($"ALTER TABLE [{Schema.ScadaSettingsTable}] ADD COLUMN [Profile] TEXT(255)");
                // F155.1: [Value] создавалась как TEXT(255), а COLORSTYLES проекта SCADA —
                // 15+ записей (несколько килобайт): сохранение параметров POU падало целиком
                // («The field is too small to accept the amount of data you attempted to add»).
                // Колонка расширяется до MEMO; сбой (база занята) не мешает открытию — повтор
                // при следующем открытии.
                if (stCols.TryGetValue("Value", out int valueLen) && valueLen > 0)
                    try { Execute($"ALTER TABLE [{Schema.ScadaSettingsTable}] ALTER COLUMN [Value] MEMO"); }
                    catch (Exception) { /* повторим при следующем открытии базы */ }
            }
            // F13: таблицы генерации блоков Modbus (XML) (окно «Генерация блоков Modbus (XML)…»)
            if (!tables.Contains(Schema.ScadaMbSettingsTable))
                Execute(Schema.CreateScadaMbSettingsTable);
            if (!tables.Contains(Schema.ScadaMbSlaveRulesTable))
                Execute(Schema.CreateScadaMbSlaveRulesTable);
            else
            {
                // F21: миграция — параметры станции (IP main/reserve, протокол, скорость,
                // UART, таймаут, макс. длина) в старых базах (Station/SlaveId)
                var srCols = new HashSet<string>(GetColumns(Schema.ScadaMbSlaveRulesTable),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var (col, type) in new (string, string)[]
                {
                    ("Controller", "TEXT(255)"), // F37: контроллер IO_LIST (Identification.Controller)
                    ("IpMain", "TEXT(255)"), ("IpReserve", "TEXT(255)"),
                    ("M_IP_Main", "TEXT(255)"), ("M_IP_Reserve", "TEXT(255)"),
                    ("M_IP_Mask_Main", "TEXT(255)"), ("M_IP_Mask_Reserve", "TEXT(255)"),
                    ("M_IP_Port_Main", "TEXT(20)"), ("M_IP_Port_Reserve", "TEXT(20)"),
                    ("Protocol", "TEXT(10)"),
                    ("Speed", "TEXT(50)"), ("Parity", "YESNO"), ("StopBit", "LONG"),
                    ("DataBit", "LONG"), ("Reverse", "YESNO"), ("Timeout", "LONG"),
                    ("MaxLength", "LONG"),
                    ("MasterTemplate", "TEXT(255)"), // F29 (устарело, см. F133)
                    ("Generate", "YESNO") // F53: галочка «Генерировать» (NULL → true при чтении): шаблон пакетов станции
                })
                    if (!srCols.Contains(col))
                        Execute($"ALTER TABLE [{Schema.ScadaMbSlaveRulesTable}] ADD COLUMN [{col}] {type}");
                if (!srCols.Contains("Reserve"))
                {
                    Execute($"ALTER TABLE [{Schema.ScadaMbSlaveRulesTable}] ADD COLUMN [Reserve] YESNO");
                    // F133: у существующих станций резервирование включено — историческое
                    // поведение (пара main+RESERVE создавалась при заполненном резервном IP)
                    Execute($"UPDATE [{Schema.ScadaMbSlaveRulesTable}] SET [Reserve] = True");
                }
            }
            if (!tables.Contains(Schema.ScadaMbTemplateTable))
                Execute(Schema.CreateScadaMbTemplateTable);
            // F14: ручное сопоставление «Typno → эталон шаблона привязок Data_Out»
            if (!tables.Contains(Schema.ScadaTypnoMapTable))
                Execute(Schema.CreateScadaTypnoMapTable);
            else
            {
                // F16: миграция — колонка Template (имя именованного шаблона Data_Out)
                var tnCols = new HashSet<string>(GetColumns(Schema.ScadaTypnoMapTable), StringComparer.OrdinalIgnoreCase);
                if (!tnCols.Contains("Template"))
                    Execute($"ALTER TABLE [{Schema.ScadaTypnoMapTable}] ADD COLUMN [Template] TEXT(255)");
                // F33: миграция — колонка Size (размер переменной: 32bit/16bit/8bit/bit/64bit)
                if (!tnCols.Contains("Size"))
                    Execute($"ALTER TABLE [{Schema.ScadaTypnoMapTable}] ADD COLUMN [Size] TEXT(10)");
                // F123: миграция — мастер-шаблон Modbus-блока для Typno
                if (!tnCols.Contains("MasterTemplate"))
                    Execute($"ALTER TABLE [{Schema.ScadaTypnoMapTable}] ADD COLUMN [MasterTemplate] TEXT(255)");
            }
            // F16: именованные шаблоны привязок Data_Out (имя → XML-текст, Typno → имя)
            if (!tables.Contains(Schema.ScadaDataOutTemplatesTable))
                Execute(Schema.CreateScadaDataOutTemplatesTable);
            else
                EnsureTemplateMetaColumns(Schema.ScadaDataOutTemplatesTable, withMode: true); // F81/F119.8
            // F22: мастер-шаблоны блоков (TCP/RTU) и шаблоны привязок DataIn
            if (!tables.Contains(Schema.ScadaMasterTemplatesTable))
                Execute(Schema.CreateScadaMasterTemplatesTable);
            else
                EnsureTemplateMetaColumns(Schema.ScadaMasterTemplatesTable); // F81: Version/SavedAt
            if (!tables.Contains(Schema.ScadaDataInTemplatesTable))
                Execute(Schema.CreateScadaDataInTemplatesTable);
            else
                EnsureTemplateMetaColumns(Schema.ScadaDataInTemplatesTable, withMode: true); // F81/F119.8
            // F23: маппинг «переменная шаблона → колонка IO_LIST/литерал»
            if (!tables.Contains(Schema.ScadaTemplateVarsTable))
                Execute(Schema.CreateScadaTemplateVarsTable);
            else
            {
                // F80: миграция старых баз — режим привязки «Адрес»/«Адрес/бит» и номер бита
                var tvCols = new HashSet<string>(GetColumns(Schema.ScadaTemplateVarsTable),
                    StringComparer.OrdinalIgnoreCase);
                if (!tvCols.Contains("BitMode"))
                    Execute($"ALTER TABLE [{Schema.ScadaTemplateVarsTable}] ADD COLUMN [BitMode] TEXT(10)");
                if (!tvCols.Contains("BitNo"))
                    Execute($"ALTER TABLE [{Schema.ScadaTemplateVarsTable}] ADD COLUMN [BitNo] TEXT(4)");
                // F101: окончание имени объекта мастер-шаблона
                if (!tvCols.Contains("NameSuffix"))
                    Execute($"ALTER TABLE [{Schema.ScadaTemplateVarsTable}] ADD COLUMN [NameSuffix] TEXT(255)");
                // F144: режим привязки объекта шаблона библиотеки (scope «pouobj»)
                if (!tvCols.Contains("Source"))
                    Execute($"ALTER TABLE [{Schema.ScadaTemplateVarsTable}] ADD COLUMN [Source] TEXT(30)");
            }
            // F144: привязка TYPNO → шаблон библиотеки SCADA (режим генерации логики по IO_LIST)
            if (!tables.Contains(Schema.ScadaPouTypnoMapTable))
                Execute(Schema.CreateScadaPouTypnoMapTable);
            // F157: параметры POU по шаблонам библиотеки (переопределение общих «Pou.*»;
            // пустое значение = наследовать общую настройку)
            if (!tables.Contains(Schema.ScadaPouTemplateSettingsTable))
                Execute(Schema.CreateScadaPouTemplateSettingsTable);
            else
            {
                // F161: миграция баз 1.70–1.73 — правило текста перекрытых подписей
                // (писать ли в блок с карточкой; не выводить подпись вовсе)
                var tsCols = new HashSet<string>(GetColumns(Schema.ScadaPouTemplateSettingsTable),
                    StringComparer.OrdinalIgnoreCase);
                if (!tsCols.Contains("CoveredLabelsInCardBlocks"))
                    Execute($"ALTER TABLE [{Schema.ScadaPouTemplateSettingsTable}] " +
                            "ADD COLUMN [CoveredLabelsInCardBlocks] TEXT(255)");
                if (!tsCols.Contains("DropCoveredLabels"))
                    Execute($"ALTER TABLE [{Schema.ScadaPouTemplateSettingsTable}] " +
                            "ADD COLUMN [DropCoveredLabels] TEXT(255)");
            }

            // F164: правила правки шкал/уставок в XML тех. объектов (SCADA → «Обновление шкал
            // и уставок…») и кэш каталога типов ISA (разбор IsaCard/@INITIALVALUE)
            if (!tables.Contains(Schema.ScadaObjParamRulesTable))
                Execute(Schema.CreateScadaObjParamRulesTable);
            else
            {
                var opCols = new HashSet<string>(GetColumns(Schema.ScadaObjParamRulesTable),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var (col, type) in new (string, string)[]
                {
                    ("Profile", "TEXT(255)"), ("Template", "TEXT(255)"), ("Param", "TEXT(255)"),
                    ("Target", "TEXT(255)"), ("Source", "TEXT(30)"), ("Field", "TEXT(255)"),
                    ("Literal", "MEMO"), ("DefaultValue", "TEXT(255)"),
                    ("Enabled", "YESNO"), ("Priority", "LONG"), ("Note", "TEXT(255)")
                })
                    if (!opCols.Contains(col))
                        Execute($"ALTER TABLE [{Schema.ScadaObjParamRulesTable}] ADD COLUMN [{col}] {type}");
            }
            if (!tables.Contains(Schema.ScadaIsaTypesTable))
                Execute(Schema.CreateScadaIsaTypesTable);

            // F65: генерация экземпляров типовых алгоритмов — настройки, шаблоны, привязки,
            // таблица описаний TYPNO (создаётся только при отсутствии — в рабочих базах
            // уже заполнена, существующие строки не трогаются)
            if (!tables.Contains(Schema.ScadaAlgoSettingsTable))
                Execute(Schema.CreateScadaAlgoSettingsTable);
            if (!tables.Contains(Schema.ScadaAlgoTemplatesTable))
                Execute(Schema.CreateScadaAlgoTemplatesTable);
            else
                EnsureTemplateMetaColumns(Schema.ScadaAlgoTemplatesTable, withMode: true); // F119.8: Version/SavedAt/Mode
            if (!tables.Contains(Schema.ScadaAlgoBindingsTable))
                Execute(Schema.CreateScadaAlgoBindingsTable);
            // F141: таблица настроек приложения (ключ → значение): выбор полей аудита импорта
            // сохраняется между запусками и едет вместе с базой. Идемпотентно.
            if (!tables.Contains(Schema.AppSettingsTable))
            {
                Execute(Schema.CreateAppSettingsTable);
                try { Execute(Schema.CreateAppSettingsIndex); }
                catch (Exception) { /* индекс уже есть / сбой — не блокирует работу настроек */ }
            }
            if (!tables.Contains(Schema.TypnoTable))
                Execute(Schema.CreateTypnoTable);
        }

        /// <summary>F81: миграция таблиц шаблонов — колонки Version (LONG) и SavedAt (TEXT(20))
        /// для старых баз (версия и дата последнего сохранения шаблона).</summary>
        private void EnsureTemplateMetaColumns(string tableName, bool withMode = false)
        {
            var cols = new HashSet<string>(GetColumns(tableName), StringComparer.OrdinalIgnoreCase);
            if (!cols.Contains("Version"))
                Execute($"ALTER TABLE [{tableName}] ADD COLUMN [Version] LONG");
            if (!cols.Contains("SavedAt"))
                Execute($"ALTER TABLE [{tableName}] ADD COLUMN [SavedAt] TEXT(20)");
            if (withMode && !cols.Contains("Mode"))
                Execute($"ALTER TABLE [{tableName}] ADD COLUMN [Mode] TEXT(30)"); // F119.8
        }

        /// <summary>F12: сидирование маппинга типов IO List → SCADA по умолчанию
        /// (раздел 2.5.4 спецификации; выполняется только при создании таблицы).</summary>
        private void SeedScadaTypeMap()
        {
            using var cn = Open();
            using var ins = new OleDbCommand(
                $"INSERT INTO [{Schema.ScadaTypeMapTable}] ([Source], [Target]) VALUES (?, ?)", cn);
            foreach (var (source, target) in Schema.DefaultScadaTypeMap)
            {
                ins.Parameters.Clear();
                OleDbArgs.Add(ins, source);
                OleDbArgs.Add(ins, target);
                ins.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Автодополнение структуры существующей таблицы: недостающие колонки
        /// добавляются через ALTER TABLE ADD по типам из Б8 (Schema.SqlTypeFor).
        /// </summary>
        public void EnsureColumns(string tableName)
        {
            if (!TableExists(tableName)) return;
            var existing = new HashSet<string>(GetColumns(tableName), StringComparer.OrdinalIgnoreCase);
            bool addedMTypno = false;
            foreach (var col in Schema.DataColumns)
            {
                if (!existing.Contains(col))
                {
                    Execute($"ALTER TABLE [{tableName}] ADD COLUMN [{col}] {Schema.SqlTypeFor(col)}");
                    if (col == "M_Typno") addedMTypno = true; // F124
                }
            }
            // F124: M_Typno (Modbus) заполняется текущим Typno; Typno остаётся для логики
            if (addedMTypno)
                Execute($"UPDATE [{tableName}] SET [M_Typno] = [Typno] " +
                        "WHERE ([M_Typno] IS NULL OR [M_Typno] = '') AND [Typno] IS NOT NULL AND [Typno] <> ''");
        }

        private OleDbConnection Open()
        {
            var cn = new OleDbConnection(ConnStr);
            cn.Open();
            return cn;
        }

        /// <summary>F133: миграция/обслуживание БД — выполнить SQL (нужен тестам миграции
        /// колонок; боевые операции идут через Ensure* -методы).</summary>
        public void ExecuteSql(string sql) => Execute(sql);

        private void Execute(string sql)
        {
            using var cn = Open();
            using var cmd = new OleDbCommand(sql, cn);
            cmd.ExecuteNonQuery();
        }
    }
}
