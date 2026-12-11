using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Globalization;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// История изменений полей (ТЗ F7): таблица IO_LIST_Audit в той же базе.
    /// Фиксирует «что на что менялось»: старое → новое значение каждого поля.
    /// </summary>
    public sealed class AuditService : IAuditService
    {
        private readonly string _dbPath;
        private readonly IEventLogger? _log;
        private readonly object _sync = new();
        private readonly List<Pending> _buffer = new();
        private bool _batch;

        /// <summary>Запись, ожидающая пакетной вставки (F2.9); F147 — плюс процент совпадения.</summary>
        private readonly struct Pending
        {
            public readonly string TableName;
            public readonly string? Tag;
            public readonly AuditAction Action;
            public readonly string Field;
            public readonly string? Old;
            public readonly string? New;
            public readonly string? FileName;
            public readonly string? Sheet;
            public readonly string? System;
            public readonly int? MatchPercent;

            public Pending(string tableName, string? tag, AuditAction action, string field,
                string? oldValue, string? newValue, string? fileName, string? sheet, string? system,
                int? matchPercent)
            {
                TableName = tableName;
                Tag = tag;
                Action = action;
                Field = field;
                Old = oldValue;
                New = newValue;
                FileName = fileName;
                Sheet = sheet;
                System = system;
                MatchPercent = matchPercent;
            }
        }

        /// <param name="dbPath">Путь к базе Access.</param>
        /// <param name="log">Журнал событий (F9.9): при выключенном аудите сюда пишется
        /// минимизированная информация — только имена Tag, в которых что-то изменилось.</param>
        public AuditService(string dbPath, IEventLogger? log = null)
        {
            _dbPath = dbPath;
            _log = log;
        }

        /// <summary>F9.9: глобальный переключатель аудита (по умолчанию включён; переключается
        /// чекбоксом окна импорта карты Modbus). При выключении записи в IO_LIST_Audit не
        /// выполняются: единичные изменения фиксируются в журнале событий минимально
        /// («изменён тег …» без значений), пакетные (импорт) — одной сводной строкой
        /// со списком затронутых Tag.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>F141: набор полей, участвующих в аудите («Поля аудита…» окна импорта).
        /// null — не настроено: пишутся все поля (прежнее поведение). Фильтр действует только
        /// на действия Insert/Update/Delete по колонкам профиля; служебные события
        /// (CriticalError, MarkedDelete, Restore, Duplicate, TagCleaned, «(все записи)»,
        /// «Строка карты») и колонки вне набора Known пишутся всегда. На запись данных не влияет.
        /// Устанавливается на время импорта (ImportService/ModbusImportService) и
        /// восстанавливается в finally.</summary>
        public AuditFieldSet? Fields { get; set; }

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>Windows-логин текущего пользователя (домен\логин).</summary>
        public static string CurrentUser =>
            $"{Environment.UserDomainName}\\{Environment.UserName}";

        /// <summary>Записать одно изменение поля. В пакетном режиме (F2.9) — только буфер, без обращений к БД.
        /// fileName/sheet (F7.6/F7.7) — контекст документа (файл + вкладка), system — система.</summary>
        public void Record(string tableName, string? tag, AuditAction action,
                           string field, string? oldValue, string? newValue,
                           string? fileName = null, string? system = null, string? sheet = null,
                           int? matchPercent = null)
        {
            // F141: поле исключено из аудита («Поля аудита…») — в историю не пишется.
            // Данные при этом уже записаны: фильтр ограничивает только IO_LIST_Audit.
            if (!IsFieldAudited(field, action)) return;
            lock (_sync)
            {
                if (_batch)
                {
                    _buffer.Add(new Pending(tableName, tag, action, field, oldValue, newValue,
                        fileName, sheet, system, matchPercent));
                    return;
                }
            }
            // F9.9: аудит выключен — в IO_LIST_Audit ничего; в журнал событий минимальная запись
            // (только затронутый Tag, без значений полей); пакетный режим пишет сводку в EndBatch
            if (!Enabled)
            {
                if (!string.IsNullOrWhiteSpace(tag))
                    _log?.Info($"Аудит выключен: изменён тег «{tag}» — в историю не записано");
                return;
            }
            // Гарантия: служебные таблицы создаются автоматически при записи (решение п.3)
            ServiceSchema.EnsureServiceTables(_dbPath);
            try
            {
                InsertRecord(tableName, tag, action, field, oldValue, newValue, fileName, system, sheet, matchPercent);
            }
            catch (System.Data.OleDb.OleDbException ex) when (IsTableMissing(ex))
            {
                // Таблицу удалили во время работы — пересоздаём и повторяем запись
                ServiceSchema.Reset(_dbPath);
                ServiceSchema.EnsureServiceTables(_dbPath);
                InsertRecord(tableName, tag, action, field, oldValue, newValue, fileName, system, sheet, matchPercent);
            }
        }

        private const string InsertSql = @"INSERT INTO IO_LIST_Audit
                (TableName, Tag, ChangeAction, FieldName, OldValue, NewValue, REV_FileName, REV_Sheet, [System], MatchPercent, ChangedBy, ChangedAt)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)";

        /// <summary>F141/F147.1: пропуск записи аудита по настройке «Поля аудита…». Фильтр применяется
        /// только к изменениям полей данных (Insert/Update/Delete): служебные действия и поля вне
        /// набора Known (критичные ошибки, пометки удаления, восстановление, задвоения) пишутся всегда.
        /// F147.1: генерируемые программой колонки (Schema.AutoColumns — PTag_* из значения Tag и
        /// REV_FileName/REV_Sheet/REV_RowNumber/REV_Author/REV_DateEntered/REV_DateModified из
        /// документа) в историю изменений НЕ пишутся никогда: они производные от Tag и файла-источника,
        /// отслеживание Tag и документа достаточно. Служебные события с FieldName = «REV_Description»
        /// (MarkedDelete) — это действие, а не изменение колонки, и сохраняются.</summary>
        private bool IsFieldAudited(string field, AuditAction action)
        {
            if (action != AuditAction.Insert && action != AuditAction.Update && action != AuditAction.Delete)
                return true; // событие, а не «шум» изменения полей
            if (IsGeneratedColumn(field))
                return false; // F147.1: PTag_*/REV_* — производные, в аудите не нужны
            var set = Fields;
            if (set == null) return true; // не настроено — все поля (прежнее поведение)
            return set.IsAudited(field);
        }

        /// <summary>F147.1: колонка генерируется программой (Schema.AutoColumns): PTag_* рассчитываются
        /// из Tag, REV_FileName/REV_Sheet/REV_RowNumber/REV_Author/REV_DateEntered/REV_DateModified —
        /// из документа и служебных дат. Аудит таких полей не ведётся (достаточно Tag и документа).</summary>
        private static bool IsGeneratedColumn(string field)
        {
            if (string.IsNullOrWhiteSpace(field)) return false;
            foreach (var c in Schema.AutoColumns)
                if (string.Equals(c, field.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void InsertRecord(string tableName, string? tag, AuditAction action,
                                  string field, string? oldValue, string? newValue,
                                  string? fileName, string? system, string? sheet, int? matchPercent)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var cmd = new OleDbCommand(InsertSql, cn);
            FillParams(cmd, tableName, tag, action, field, oldValue, newValue, fileName, system, sheet, matchPercent);
            cmd.ExecuteNonQuery();
        }

        private static void FillParams(OleDbCommand cmd, string tableName, string? tag, AuditAction action,
                                       string field, string? oldValue, string? newValue,
                                       string? fileName, string? system, string? sheet, int? matchPercent)
        {
            OleDbArgs.Add(cmd, tableName);
            OleDbArgs.Add(cmd, tag);
            OleDbArgs.Add(cmd, action.ToString());
            OleDbArgs.Add(cmd, field);
            OleDbArgs.Add(cmd, oldValue);
            OleDbArgs.Add(cmd, newValue);
            OleDbArgs.Add(cmd, fileName); // F7.6: REV_FileName — документ-источник изменения
            OleDbArgs.Add(cmd, sheet);    // F7.7: REV_Sheet — вкладка-источник (F2.16)
            OleDbArgs.Add(cmd, system);  // F7.6: System — система изменения
            OleDbArgs.Add(cmd, matchPercent); // F147: совпадение пары «переименование тега», %
            OleDbArgs.Add(cmd, CurrentUser);
            OleDbArgs.Add(cmd, DateTime.Now);
        }

        // ===== Пакетный режим (F2.9): импорт пишет аудит одной транзакцией =====

        /// <summary>Начать пакет: Record() только буферизуется (без открытия соединений).</summary>
        public void BeginBatch()
        {
            lock (_sync)
            {
                _buffer.Clear();
                _batch = true;
            }
        }

        /// <summary>Записать буфер одним соединением и одной транзакцией. Идемпотентно.</summary>
        public void EndBatch()
        {
            List<Pending> pending;
            lock (_sync)
            {
                _batch = false;
                if (_buffer.Count == 0) return;
                pending = new List<Pending>(_buffer);
                _buffer.Clear();
            }

            // F9.9: аудит выключен — пакет не пишется в IO_LIST_Audit; в журнал событий одна
            // сводная строка: только имена затронутых Tag (минимизация, без значений полей)
            if (!Enabled)
            {
                var tags = pending.Select(x => x.Tag)
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Select(t => t!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (tags.Count > 0)
                {
                    const int shown = 20;
                    string list = tags.Count <= shown
                        ? string.Join(", ", tags)
                        : string.Join(", ", tags.Take(shown)) + $", … (+{tags.Count - shown})";
                    _log?.Info($"Аудит выключен: изменения в {tags.Count} тег(ах) не записаны в историю: {list}");
                }
                return;
            }
            ServiceSchema.EnsureServiceTables(_dbPath);
            try
            {
                WriteMany(pending);
            }
            catch (OleDbException ex) when (IsTableMissing(ex))
            {
                // Таблицу удалили во время работы — пересоздаём и повторяем запись пакета
                ServiceSchema.Reset(_dbPath);
                ServiceSchema.EnsureServiceTables(_dbPath);
                WriteMany(pending);
            }
        }

        /// <summary>Отменить пакет: очистить буфер (данные аудита ещё не писались).</summary>
        public void DiscardBatch()
        {
            lock (_sync)
            {
                _batch = false;
                _buffer.Clear();
            }
        }

        /// <summary>Пакетная вставка: одно соединение + одна транзакция на весь буфер.</summary>
        private void WriteMany(List<Pending> items)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            using var cmd = new OleDbCommand(InsertSql, cn, tr);
            foreach (var it in items)
            {
                cmd.Parameters.Clear();
                FillParams(cmd, it.TableName, it.Tag, it.Action, it.Field, it.Old, it.New,
                    it.FileName, it.System, it.Sheet, it.MatchPercent);
                cmd.ExecuteNonQuery();
            }
            tr.Commit();
        }

        /// <summary>Сообщение «таблица не найдена» (её удалили вне приложения).</summary>
        private static bool IsTableMissing(OleDbException ex) =>
            ex.Message.Contains("find", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("не может найти") || ex.Message.Contains("не найден");

        /// <summary>Выборка истории с фильтрами (Tag, поле, документ REV_FileName, вкладка REV_Sheet,
        /// система, период — F7.6/F7.7).</summary>
        public List<AuditRecord> GetHistory(string? tag = null, string? field = null,
                                            string? fileName = null, string? system = null,
                                            DateTime? from = null, DateTime? to = null,
                                            string? sheet = null)
        {
            ServiceSchema.EnsureServiceTables(_dbPath);
            var result = new List<AuditRecord>();
            string sql = "SELECT ID, TableName, Tag, ChangeAction, FieldName, OldValue, NewValue, REV_FileName, REV_Sheet, [System], MatchPercent, ChangedBy, ChangedAt FROM IO_LIST_Audit WHERE 1=1";
            if (!string.IsNullOrWhiteSpace(tag)) sql += " AND Tag LIKE ?";
            if (!string.IsNullOrWhiteSpace(field)) sql += " AND FieldName = ?";
            if (!string.IsNullOrWhiteSpace(fileName)) sql += " AND REV_FileName LIKE ?";
            if (!string.IsNullOrWhiteSpace(sheet)) sql += " AND REV_Sheet LIKE ?"; // F7.7
            if (!string.IsNullOrWhiteSpace(system)) sql += " AND [System] LIKE ?";
            if (from.HasValue) sql += " AND ChangedAt >= ?";
            if (to.HasValue) sql += " AND ChangedAt <= ?";
            sql += " ORDER BY ChangedAt DESC, ID DESC";

            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var cmd = new OleDbCommand(sql, cn);
            if (!string.IsNullOrWhiteSpace(tag)) cmd.Parameters.AddWithValue("?", "%" + tag + "%");
            if (!string.IsNullOrWhiteSpace(field)) cmd.Parameters.AddWithValue("?", field);
            if (!string.IsNullOrWhiteSpace(fileName)) cmd.Parameters.AddWithValue("?", "%" + fileName + "%");
            if (!string.IsNullOrWhiteSpace(sheet)) cmd.Parameters.AddWithValue("?", "%" + sheet + "%");
            if (!string.IsNullOrWhiteSpace(system)) cmd.Parameters.AddWithValue("?", "%" + system + "%");
            if (from.HasValue) OleDbArgs.Add(cmd, from.Value);
            if (to.HasValue) OleDbArgs.Add(cmd, to.Value);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new AuditRecord
                {
                    Id = Convert.ToInt64(reader["ID"]),
                    TableName = reader["TableName"]?.ToString() ?? "",
                    Tag = reader["Tag"] as string,
                    Action = Enum.TryParse(reader["ChangeAction"]?.ToString() ?? "", true, out AuditAction act)
                        ? act : AuditAction.Update,
                    FieldName = reader["FieldName"]?.ToString() ?? "",
                    OldValue = reader["OldValue"] as string,
                    NewValue = reader["NewValue"] as string,
                    FileName = reader["REV_FileName"] as string, // F7.6: документ-источник
                    Sheet = reader["REV_Sheet"] as string,        // F7.7: вкладка-источник (F2.16)
                    System = reader["System"] as string,         // F7.6: система
                    MatchPercent = reader["MatchPercent"] == DBNull.Value // F147: совпадение пары, %
                        ? null : Convert.ToInt32(reader["MatchPercent"]),
                    ChangedBy = reader["ChangedBy"]?.ToString() ?? "",
                    ChangedAt = reader["ChangedAt"] is DateTime dt ? dt : DateTime.MinValue
                });
            }
            return result;
        }

        /// <summary>F7.8: агрегат истории для отчёта: COUNT по комбинации «документ → поле → действие»
        /// (SQL GROUP BY — считает вся таблица, а не только отображаемые 500 записей истории).
        /// Фильтры — те же, что у GetHistory.</summary>
        public List<AuditSummary> GetSummary(string? tag = null, string? field = null,
                                             string? fileName = null, string? system = null,
                                             DateTime? from = null, DateTime? to = null,
                                             string? sheet = null)
        {
            ServiceSchema.EnsureServiceTables(_dbPath);
            var result = new List<AuditSummary>();
            string sql = "SELECT REV_FileName, REV_Sheet, FieldName, ChangeAction, COUNT(*) AS Cnt " +
                         "FROM IO_LIST_Audit WHERE 1=1";
            if (!string.IsNullOrWhiteSpace(tag)) sql += " AND Tag LIKE ?";
            if (!string.IsNullOrWhiteSpace(field)) sql += " AND FieldName = ?";
            if (!string.IsNullOrWhiteSpace(fileName)) sql += " AND REV_FileName LIKE ?";
            if (!string.IsNullOrWhiteSpace(sheet)) sql += " AND REV_Sheet LIKE ?"; // F7.7
            if (!string.IsNullOrWhiteSpace(system)) sql += " AND [System] LIKE ?";
            if (from.HasValue) sql += " AND ChangedAt >= ?";
            if (to.HasValue) sql += " AND ChangedAt <= ?";
            sql += " GROUP BY REV_FileName, REV_Sheet, FieldName, ChangeAction" +
                   " ORDER BY REV_FileName, REV_Sheet, FieldName";

            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var cmd = new OleDbCommand(sql, cn);
            if (!string.IsNullOrWhiteSpace(tag)) cmd.Parameters.AddWithValue("?", "%" + tag + "%");
            if (!string.IsNullOrWhiteSpace(field)) cmd.Parameters.AddWithValue("?", field);
            if (!string.IsNullOrWhiteSpace(fileName)) cmd.Parameters.AddWithValue("?", "%" + fileName + "%");
            if (!string.IsNullOrWhiteSpace(sheet)) cmd.Parameters.AddWithValue("?", "%" + sheet + "%");
            if (!string.IsNullOrWhiteSpace(system)) cmd.Parameters.AddWithValue("?", "%" + system + "%");
            if (from.HasValue) OleDbArgs.Add(cmd, from.Value);
            if (to.HasValue) OleDbArgs.Add(cmd, to.Value);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new AuditSummary
                {
                    FileName = reader["REV_FileName"] as string,
                    Sheet = reader["REV_Sheet"] as string,
                    Field = reader["FieldName"]?.ToString() ?? "",
                    Action = Enum.TryParse(reader["ChangeAction"]?.ToString() ?? "", true, out AuditAction act)
                        ? act : AuditAction.Update,
                    Count = Convert.ToInt32(reader["Cnt"])
                });
            }
            return result;
        }
    }
}
