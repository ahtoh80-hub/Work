using System;
using System.Data;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 17. F117: описания таблиц/полей Access ============
        private static void Test17_F117SchemaDescriptions()
        {
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                Check(SchemaDescriptions.Ensure(db), "F117: DAO заполнил описания без ошибок");

                using var cn = DbProbe.OpenConnection(db);
                var tableSchema = cn.GetSchema("Tables");
                var columnSchema = cn.GetSchema("Columns");

                var tables = creator.GetTableNames();
                int missingTables = 0;
                int missingColumns = 0;
                int checkedColumns = 0;
                foreach (var table in tables)
                {
                    if (string.IsNullOrWhiteSpace(Description(tableSchema, table, null)))
                        missingTables++;

                    foreach (var column in creator.GetColumns(table))
                    {
                        checkedColumns++;
                        if (string.IsNullOrWhiteSpace(Description(columnSchema, table, column)))
                            missingColumns++;
                    }
                }

                Check(tables.Count > 0 && missingTables == 0,
                    $"F117: описание есть у всех таблиц ({tables.Count - missingTables}/{tables.Count})");
                Check(checkedColumns > 0 && missingColumns == 0,
                    $"F117: описание есть у всех полей ({checkedColumns - missingColumns}/{checkedColumns})");
                Check((Description(columnSchema, Schema.DefaultTable, "Tag") ?? "")
                        .Contains("Тег", StringComparison.OrdinalIgnoreCase),
                    "F117: IO_LIST.Tag имеет осмысленное описание");
                Check((Description(tableSchema, Schema.ModbusMapTable, null) ?? "")
                        .Contains("Modbus", StringComparison.OrdinalIgnoreCase),
                    "F117: MODBUS_MAP имеет описание таблицы");
                Check((Description(columnSchema, Schema.ModbusMapTable, "PlcTag") ?? "")
                        .Length > 10,
                    "F117: MODBUS_MAP.PlcTag имеет описание");

                creator.CreateDataTable("F117_CUSTOM");
                SchemaDescriptions.Invalidate(db);
                Check(SchemaDescriptions.Ensure(db), "F117: повторное заполнение идемпотентно");
                using var cn2 = DbProbe.OpenConnection(db);
                var customColumns = cn2.GetSchema("Columns");
                Check(!string.IsNullOrWhiteSpace(Description(customColumns, "F117_CUSTOM", "Tag")),
                    "F117: новая таблица получила описания полей");
            }
            finally { DeleteDb(db); }
        }

        /// <summary>F117: прочитать DESCRIPTION из OLE DB schema rowset.</summary>
        private static string? Description(DataTable schema, string table, string? column)
        {
            string filter = $"TABLE_NAME = '{table.Replace("'", "''")}'";
            if (column != null)
                filter += $" AND COLUMN_NAME = '{column.Replace("'", "''")}'";
            var rows = schema.Select(filter);
            return rows.Length == 0 ? null : Convert.ToString(rows[0]["DESCRIPTION"]);
        }
    }
}
