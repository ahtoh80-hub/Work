using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// Репозиторий таблицы данных (OleDb/ACE): CRUD, upsert по Tag, поиск (ТЗ F3/F4).
    /// Каждое изменение поля фиксируется в IO_LIST_Audit (ТЗ F7).
    /// </summary>
    public sealed class IOListRepository : IIOListRepository
    {
        private readonly string _dbPath;
        private readonly IAuditService _audit;
        private readonly IEventLogger _log;

        public string TableName { get; set; }

        public IOListRepository(string dbPath, string tableName, IAuditService audit, IEventLogger log)
        {
            _dbPath = dbPath;
            TableName = tableName;
            _audit = audit;
            _log = log;
        }

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>Список колонок в квадратных скобках (защита от зарезервированных имён: Loop, System, L...).</summary>
        private static string ColList =>
            "ID, " + string.Join(", ", FieldRegistry.Columns.Select(c => $"[{c}]"));

        /// <summary>F140: список колонок данных без ID (ID архива — собственный счётчик, исходный
        /// ID хранится в SRC_ID): для копирования строк в IO_LIST_DEL и обратно.</summary>
        private static string DataColList =>
            string.Join(", ", FieldRegistry.Columns.Select(c => $"[{c}]"));

        private static string ParamList => string.Join(", ", FieldRegistry.Columns.Select(_ => "?"));

        private OleDbConnection Open()
        {
            var cn = new OleDbConnection(ConnStr);
            cn.Open();
            return cn;
        }

        // ===== Сессия массовой записи (F2.9) =====

        private OleDbConnection? _sessionCn;
        private OleDbTransaction? _sessionTr;

        /// <summary>Область соединения: в сессии возвращает сессионное соединение (не закрывать),
        /// вне сессии — новое (закрывать). Замена «using var cn = Open()».</summary>
        private readonly struct CnScope : IDisposable
        {
            private readonly OleDbConnection? _owned;
            public OleDbConnection Cn { get; }
            public CnScope(OleDbConnection cn, bool owned)
            {
                Cn = cn;
                _owned = owned ? cn : null;
            }
            public void Dispose() => _owned?.Dispose();
        }

        private CnScope Scope() => new CnScope(_sessionCn ?? Open(), _sessionCn == null);

        /// <summary>Команда на соединении: в сессии (F2.9) привязывается к сессионной транзакции.
        /// CommandTimeout (часть C): занятая база даёт ошибку быстро, а не через 30 с ожидания.</summary>
        private OleDbCommand Cmd(string sql, OleDbConnection cn)
        {
            var cmd = _sessionTr == null ? new OleDbCommand(sql, cn) : new OleDbCommand(sql, cn, _sessionTr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            return cmd;
        }

        /// <summary>Начать сессию импорта: одно соединение + одна транзакция + пакет аудита. Идемпотентно.</summary>
        public void BeginSession()
        {
            if (_sessionCn != null) return;
            _sessionCn = new OleDbConnection(ConnStr);
            _sessionCn.Open();
            _sessionTr = _sessionCn.BeginTransaction();
            _audit.BeginBatch();
        }

        /// <summary>Завершить сессию: COMMIT данных + запись батча аудита одной транзакцией. Идемпотентно.</summary>
        public void EndSession()
        {
            if (_sessionCn == null) return;
            try
            {
                _sessionTr?.Commit();
            }
            finally
            {
                _sessionTr?.Dispose();
                _sessionTr = null;
                _sessionCn.Dispose();
                _sessionCn = null;
            }
            _audit.EndBatch(); // после COMMIT данных — батч аудита пишется своей транзакцией
        }

        /// <summary>Отменить сессию: ROLLBACK данных + отброс батча аудита. Идемпотентно.</summary>
        public void AbortSession()
        {
            if (_sessionCn == null) return;
            try
            {
                try { _sessionTr?.Rollback(); }
                catch { /* соединение могло уже разорваться из-за ошибки */ }
            }
            finally
            {
                _sessionTr?.Dispose();
                _sessionTr = null;
                _sessionCn.Dispose();
                _sessionCn = null;
            }
            _audit.DiscardBatch();
        }

        /// <summary>Построчный Info-лог: в сессии (F2.9) подавляется — иначе 1300+ сообщений на импорт.</summary>
        private void LogRowInfo(string msg)
        {
            if (_sessionCn == null) _log.Info(msg);
        }

        /// <summary>Прочитать запись из DataRecord в модель (приведение типов — в FieldRegistry).</summary>
        private static IoPoint ReadPoint(IDataRecord rd)
        {
            var p = new IoPoint { Id = Convert.ToInt64(rd["ID"]) };
            foreach (var f in FieldRegistry.Fields)
            {
                int ord = rd.GetOrdinal(f.Column);
                object? v = rd.IsDBNull(ord) ? null : rd.GetValue(ord);
                f.Set(p, v);
            }
            return p;
        }

        /// <summary>Экранирование спецсимволов LIKE для Access (%, _, [).</summary>
        private static string Esc(string s) =>
            s.Replace("[", "[[]").Replace("%", "[%]").Replace("*", "[*]");

        // ================== Чтение (F3) ==================

        /// <summary>Все записи, упорядоченные по Area, Loop, Tag (F3.1).</summary>
        public List<IoPoint> GetAll()
        {
            var list = new List<IoPoint>();
            using var scope = Scope(); var cn = scope.Cn;
            string sql = $"SELECT {ColList} FROM [{TableName}] ORDER BY [Area], [Loop], [Tag]";
            using var cmd = Cmd(sql, cn);
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(ReadPoint(rd));
            return list;
        }

        /// <summary>Точный поиск по уникальному тегу (F3.2).</summary>
        public IoPoint? GetByTag(string tag)
        {
            using var scope = Scope(); var cn = scope.Cn;
            string sql = $"SELECT {ColList} FROM [{TableName}] WHERE [Tag] = ?";
            using var cmd = Cmd(sql, cn);
            OleDbArgs.Add(cmd, tag);
            using var rd = cmd.ExecuteReader();
            return rd.Read() ? ReadPoint(rd) : null;
        }

        /// <summary>Подстрочный поиск по Tag, Service, Loop, InstrumentType (F3.3).</summary>
        public List<IoPoint> Search(string term)
        {
            var list = new List<IoPoint>();
            using var scope = Scope(); var cn = scope.Cn;
            string pattern = "%" + Esc(term) + "%";
            string sql = $"SELECT {ColList} FROM [{TableName}] WHERE [Tag] LIKE ? OR [Service] LIKE ? " +
                         "OR [Loop] LIKE ? OR [InstrumentType] LIKE ? ORDER BY [Area], [Loop], [Tag]";
            using var cmd = Cmd(sql, cn);
            for (int i = 0; i < 4; i++) cmd.Parameters.AddWithValue("?", pattern);
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(ReadPoint(rd));
            return list;
        }

        /// <summary>Фильтр по системе (F3.4; значение System произвольное — DCS, РСУ, ПСБ и т.п.; точное совпадение).</summary>
        public List<IoPoint> GetBySystem(string system)
        {
            var list = new List<IoPoint>();
            using var scope = Scope(); var cn = scope.Cn;
            string sql = $"SELECT {ColList} FROM [{TableName}] WHERE [System] = ? ORDER BY [Area], [Loop], [Tag]";
            using var cmd = Cmd(sql, cn);
            cmd.Parameters.AddWithValue("?", system);
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(ReadPoint(rd));
            return list;
        }

        /// <summary>Уникальные непустые значения System (F3.4): список фильтра главного окна; System произвольный (DCS, РСУ, ПСБ и т.п.).</summary>
        public List<string> GetSystems()
        {
            var list = new List<string>();
            using var scope = Scope(); var cn = scope.Cn;
            string sql = $"SELECT DISTINCT [System] FROM [{TableName}] " +
                         "WHERE [System] IS NOT NULL AND TRIM([System]) <> '' ORDER BY [System]";
            using var cmd = Cmd(sql, cn);
            using var rd = cmd.ExecuteReader();
            while (rd.Read() && !rd.IsDBNull(0))
            {
                string s = rd.GetString(0).Trim();
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }

        /// <summary>Количество записей (F3.4).</summary>
        public int Count()
        {
            using var scope = Scope(); var cn = scope.Cn;
            using var cmd = Cmd($"SELECT COUNT(*) FROM [{TableName}]", cn);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        // ================== Запись (F4) и аудит (F7) ==================

        /// <summary>
        /// Писать изменения в IO_LIST_Audit (галочка «Импорт с аудитом», F2.7).
        /// false — Insert/Update/Clear не создают записей истории.
        /// </summary>
        public bool WriteAudit { get; set; } = true;

        /// <summary>F141: набор полей, участвующих в аудите («Поля аудита…» окна импорта).
        /// null — все поля; данные пишутся полностью в любом случае (фильтр — только история).</summary>
        public AuditFieldSet? AuditFields
        {
            get => _audit.Fields;
            set => _audit.Fields = value;
        }

        /// <summary>Значение поля в строковом виде для журнала аудита.</summary>
        private static string? ToAuditString(object? v) =>
            v == null || v is DBNull ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Служебные поля: даты внесения/изменения проставляются программой (Б8, п.4/9).</summary>
        private static void Prepare(IoPoint p, bool isInsert)
        {
            p.Revision ??= new Revision();
            if (isInsert && p.Revision.DateEntered == null)
                p.Revision.DateEntered = DateTime.Now;
            p.Revision.DateModified = DateTime.Now;
        }

        /// <summary>Чтение записи по ID (для сравнения «старое → новое»).</summary>
        private IoPoint? GetById(OleDbConnection cn, long id)
        {
            string sql = $"SELECT {ColList} FROM [{TableName}] WHERE [ID] = ?";
            using var cmd = Cmd(sql, cn);
            OleDbArgs.Add(cmd, id);
            using var rd = cmd.ExecuteReader();
            return rd.Read() ? ReadPoint(rd) : null;
        }

        /// <summary>Добавить параметры всех полей модели в команду (порядок = FieldRegistry).</summary>
        private static void AddFieldParameters(OleDbCommand cmd, IoPoint p)
        {
            foreach (var f in FieldRegistry.Fields)
                OleDbArgs.Add(cmd, f.Get(p));
        }

        /// <summary>Изменённые поля данных (без авто-колонок, F2.8): старое/новое значение.</summary>
        private static List<(FieldDef Field, string? Old, string? New)> ComputeDataChanges(
            IoPoint oldP, IoPoint newP, IReadOnlySet<string>? mappedColumns = null)
        {
            var changes = new List<(FieldDef Field, string? Old, string? New)>();
            foreach (var f in FieldRegistry.Fields)
            {
                // служебные колонки не инициируют запись и не попадают в аудит
                if (Schema.AutoColumns.Contains(f.Column)) continue;
                if (mappedColumns != null && !mappedColumns.Contains(f.Column)) continue; // F2.10: немаппленные колонки Excel не трогаем
                string? o = ToAuditString(f.Get(oldP));
                string? n = ToAuditString(f.Get(newP));
                if (!string.Equals(o, n, StringComparison.Ordinal))
                    changes.Add((f, o, n));
            }
            return changes;
        }

        /// <summary>
        /// Частичный UPDATE: только изменившиеся колонки + служебные (PTag_*/REV_*,
        /// кроме REV_DateEntered — дата внесения сохраняется, прежнее затирание исправлено).
        /// </summary>
        private void UpdatePartial(IoPoint oldP, IoPoint p,
            List<(FieldDef Field, string? Old, string? New)> changes)
        {
            p.Revision ??= new Revision();
            p.Revision.DateEntered ??= oldP.Revision?.DateEntered;
            p.Revision.DateModified = DateTime.Now;

            var columns = changes.Select(c => c.Field.Column)
                .Union(Schema.AutoColumns.Where(c => c != "REV_DateEntered"))
                .ToList();

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                string sets = string.Join(", ", columns.Select(c => $"[{c}] = ?"));
                string sql = $"UPDATE [{TableName}] SET {sets} WHERE [ID] = ?";
                using (var cmd = new OleDbCommand(sql, cn, tr))
                {
                    foreach (var col in columns)
                        OleDbArgs.Add(cmd, FieldRegistry.GetValue(p, col));
                    OleDbArgs.Add(cmd, p.Id);
                    cmd.ExecuteNonQuery();
                }
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка частичного обновления ID={p.Id}: {ex.Message}");
                throw;
            }
        }

        /// <summary>Вставка записи; возвращает ID. Аудит: INSERT по всем заполненным полям.</summary>
        public long Insert(IoPoint p)
        {
            Prepare(p, isInsert: true);
            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            long id;
            try
            {
                string cols = string.Join(", ", FieldRegistry.Columns.Select(c => $"[{c}]"));
                string sql = $"INSERT INTO [{TableName}] ({cols}) VALUES ({ParamList})";
                using (var cmd = new OleDbCommand(sql, cn, tr))
                {
                    AddFieldParameters(cmd, p);
                    cmd.ExecuteNonQuery();
                }
                using (var cmd = new OleDbCommand("SELECT @@identity", cn, tr))
                    id = Convert.ToInt64(cmd.ExecuteScalar());
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка вставки Tag={p.Tag}: {ex.Message}");
                throw;
            }

            p.Id = id;
            if (WriteAudit)
            {
                foreach (var f in FieldRegistry.Fields)
                {
                    var v = f.Get(p);
                    if (v != null)
                        _audit.Record(TableName, p.Tag, AuditAction.Insert, f.Column, null, ToAuditString(v),
                            p.Revision?.FileName, p.Identification.System, p.Revision?.Sheet); // F7.6/F7.7: документ (файл+вкладка) + система
                }
            }
            LogRowInfo($"Добавлена запись Tag={p.Tag} (ID={id})");
            return id;
        }

        /// <summary>Обновление по ID: только изменённые поля (F2.8); без изменений — без записи и аудита.
        /// Возвращает число изменённых полей (0 — без изменений).</summary>
        public int Update(IoPoint p)
        {
            IoPoint? old;
            using (var sc = Scope()) old = GetById(sc.Cn, p.Id);
            if (old == null) throw new InvalidOperationException($"Запись ID={p.Id} не найдена");

            var changes = ComputeDataChanges(old, p);
            if (changes.Count == 0)
            {
                LogRowInfo($"Без изменений (редактирование): ID={p.Id}");
                return 0;
            }

            UpdatePartial(old, p, changes);

            if (WriteAudit)
                foreach (var (f, o, n) in changes)
                    _audit.Record(TableName, p.Tag ?? old.Tag, AuditAction.Update, f.Column, o, n,
                        p.Revision?.FileName ?? old.Revision?.FileName,
                        p.Identification.System ?? old.Identification.System,
                        p.Revision?.Sheet ?? old.Revision?.Sheet); // F7.6/F7.7: документ (файл+вкладка) + система
            LogRowInfo($"Изменена запись Tag={p.Tag} (ID={p.Id}), полей: {changes.Count}");
            return changes.Count;
        }

        /// <summary>Удаление по ID. Аудит: DELETE (старые значения, новые — NULL).</summary>
        public void Delete(long id)
        {
            using var scope = Scope(); var cn = scope.Cn;
            var old = GetById(cn, id);
            if (old == null) return;

            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                using var cmd = new OleDbCommand($"DELETE FROM [{TableName}] WHERE [ID] = ?", cn, tr);
                OleDbArgs.Add(cmd, id);
                cmd.ExecuteNonQuery();
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка удаления ID={id}: {ex.Message}");
                throw;
            }

            if (WriteAudit)
            {
                foreach (var f in FieldRegistry.Fields)
                {
                    var v = f.Get(old);
                    if (v != null)
                        _audit.Record(TableName, old.Tag, AuditAction.Delete, f.Column, ToAuditString(v), null,
                            old.Revision?.FileName, old.Identification.System, old.Revision?.Sheet); // F7.6/F7.7: документ + система
                }
            }
            LogRowInfo($"Удалена запись Tag={old.Tag} (ID={id})");
        }

        /// <summary>
        /// Upsert по Tag (F2.7/F2.8): вставка / идентичность System+Plant /
        /// без изменений (ни UPDATE, ни аудита) / частичное обновление + аудит только по ним.
        /// </summary>
        public UpsertResult Upsert(IoPoint p, IReadOnlySet<string>? mappedColumns = null)
        {
            var existing = GetByTag(p.Tag ?? "");
            if (existing == null)
            {
                Insert(p);
                return new UpsertResult { Outcome = UpsertOutcome.Inserted };
            }

            // ===== Правило идентичности: System + Plant (F2.8) =====
            string sysNew = (p.Identification.System ?? "").Trim();
            string sysOld = (existing.Identification.System ?? "").Trim();
            string plNew = (p.Identification.Plant ?? "").Trim();
            string plOld = (existing.Identification.Plant ?? "").Trim();

            // пустое входное значение = проверка пропускается (W003), конфликт только при явном различии
            bool notChecked = (sysNew.Length == 0 && sysOld.Length > 0) ||
                              (plNew.Length == 0 && plOld.Length > 0);

            string? conflict = null;
            if (sysNew.Length > 0 && sysOld.Length > 0 &&
                !string.Equals(sysNew, sysOld, StringComparison.OrdinalIgnoreCase))
                conflict = "System";
            else if (plNew.Length > 0 && plOld.Length > 0 &&
                     !string.Equals(plNew, plOld, StringComparison.OrdinalIgnoreCase))
                conflict = "Plant";

            if (conflict != null)
            {
                string oldId = $"System={sysOld}; Plant={plOld}";
                string newId = $"System={sysNew}; Plant={plNew}";
                if (WriteAudit)
                    _audit.Record(TableName, p.Tag, AuditAction.CriticalError,
                        "System/Plant", oldId, newId,
                        p.Revision?.FileName, p.Identification.System, p.Revision?.Sheet); // F7.6/F7.7: документ + система
                _log.Error($"КРИТИЧЕСКАЯ ОШИБКА: Tag={p.Tag} — в БД [{oldId}] ≠ импорт [{newId}]; строка игнорирована");
                return new UpsertResult
                {
                    Outcome = UpsertOutcome.Conflict,
                    ConflictField = conflict,
                    OldIdentity = oldId,
                    NewIdentity = newId,
                    IdentityNotChecked = notChecked,
                    ExistingFileName = existing.Revision?.FileName, // F9.1: документ записи в БД
                    ExistingSheet = existing.Revision?.Sheet
                };
            }

            // ===== Сравнение данных =====
            p.Id = existing.Id;
            var changes = ComputeDataChanges(existing, p, mappedColumns);
            if (changes.Count == 0)
            {
                // F2.8: данных не изменилось — ни UPDATE, ни записи в аудит
                LogRowInfo($"Без изменений: Tag={p.Tag}");
                return new UpsertResult
                {
                    Outcome = UpsertOutcome.Unchanged,
                    IdentityNotChecked = notChecked,
                    ExistingFileName = existing.Revision?.FileName, // F9.1
                    ExistingSheet = existing.Revision?.Sheet
                };
            }

            UpdatePartial(existing, p, changes);
            if (WriteAudit)
                foreach (var (f, o, n) in changes)
                    _audit.Record(TableName, p.Tag, AuditAction.Update, f.Column, o, n,
                        p.Revision?.FileName ?? existing.Revision?.FileName,
                        p.Identification.System ?? existing.Identification.System,
                        p.Revision?.Sheet ?? existing.Revision?.Sheet); // F7.6/F7.7: документ + система
            LogRowInfo($"Обновлено полей: {changes.Count} — Tag={p.Tag}");
            return new UpsertResult
            {
                Outcome = UpsertOutcome.Updated,
                IdentityNotChecked = notChecked,
                ExistingFileName = existing.Revision?.FileName, // F9.1
                ExistingSheet = existing.Revision?.Sheet
            };
        }

        /// <summary>Очистка таблицы (режим «Заменить», F2.7). Аудит: одна запись о массовом удалении.</summary>
        public void Clear()
        {
            int count = Count();
            using var scope = Scope(); var cn = scope.Cn;
            using var cmd = Cmd($"DELETE FROM [{TableName}]", cn);
            cmd.ExecuteNonQuery();
            if (WriteAudit)
                _audit.Record(TableName, null, AuditAction.Delete, "(все записи)", count.ToString(), null);
            _log.Warn($"Таблица [{TableName}] очищена: удалено записей — {count}");
        }

        // ===== F138: перенос удаляемых сигналов в IO_LIST_DEL =====

        /// <summary>F138/F140: SQL копирования строк в IO_LIST_DEL — все колонки данных (без ID) +
        /// исходный ID (SRC_ID) + таблица-источник (SRC_Table). where — условие отбора (null — все
        /// строки). ID архива — собственный счётчик: строки разных таблиц с одинаковыми ID
        /// не конфликтуют (PRIMARY KEY архива). Параметр — первое «?» в тексте запроса (SRC_Table).</summary>
        private string CopyToDeletedSql(string? where) =>
            $"INSERT INTO [{Schema.DeletedTable}] ({DataColList}, [{Schema.DeletedSourceIdColumn}], " +
            $"[{Schema.DeletedSourceColumn}]) " +
            $"SELECT {DataColList}, [ID], ? FROM [{TableName}]" +
            (string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where);

        /// <summary>F138: копия строки [id] в IO_LIST_DEL + DELETE из целевой таблицы в переданной
        /// транзакции. false — строки уже нет (перенесена/удалена ранее).
        /// F140: в архив пишется таблица-источник (SRC_Table).</summary>
        private bool CopyAndDeleteRow(OleDbConnection cn, OleDbTransaction tr, long id)
        {
            using (var copy = new OleDbCommand(CopyToDeletedSql("[ID] = ?"), cn, tr))
            {
                copy.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(copy, TableName); // F140: первое «?» — SRC_Table
                OleDbArgs.Add(copy, id);
                if (copy.ExecuteNonQuery() == 0) return false;
            }
            using (var del = new OleDbCommand($"DELETE FROM [{TableName}] WHERE [ID] = ?", cn, tr))
            {
                del.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(del, id);
                del.ExecuteNonQuery();
            }
            return true;
        }

        /// <summary>F138: перенос ВСЕХ строк таблицы в IO_LIST_DEL (режим «Заменить», F2.7): полная
        /// копия строк + DELETE в одной транзакции. Старые данные не теряются — остаются в IO_LIST_DEL
        /// (структура = IO_LIST). Аудит: одна запись о массовом переносе.</summary>
        public int MoveAllToDeleted()
        {
            int count = Count();
            if (count == 0)
            {
                _log.Info($"[{TableName}]: переносить нечего — таблица пуста (F138)");
                return 0;
            }

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                using (var copy = new OleDbCommand(CopyToDeletedSql(null), cn, tr))
                {
                    copy.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(copy, TableName); // F140: SRC_Table — таблица-источник
                    copy.ExecuteNonQuery();
                }
                using (var del = new OleDbCommand($"DELETE FROM [{TableName}]", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    del.ExecuteNonQuery();
                }
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка переноса строк [{TableName}] → [{Schema.DeletedTable}] (режим «Заменить»): {ex.Message}");
                throw;
            }

            if (WriteAudit)
                _audit.Record(TableName, null, AuditAction.Delete, "(все записи)", count.ToString(),
                    Schema.DeletedTable); // F138: куда перенесено — в NewValue
            _log.Warn($"[{TableName}]: перенесено строк — {count} → [{Schema.DeletedTable}] " +
                      "(режим «Заменить»: старые данные сохранены)");
            return count;
        }

        /// <summary>F138: перенос строк с указанными ID в IO_LIST_DEL (полная копия + DELETE).
        /// Возвращает теги перенесённых строк (ID, которых уже нет, пропускаются).</summary>
        public List<string> MoveIdsToDeleted(IReadOnlyCollection<long> ids)
        {
            var moved = new List<string>();
            if (ids == null || ids.Count == 0) return moved;

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                foreach (var id in ids.Distinct())
                {
                    string? tag = null;
                    bool found = false;
                    using (var sel = new OleDbCommand($"SELECT [Tag] FROM [{TableName}] WHERE [ID] = ?", cn, tr))
                    {
                        sel.CommandTimeout = DbProbe.TimeoutSeconds;
                        OleDbArgs.Add(sel, id);
                        using var rd = sel.ExecuteReader();
                        if (rd.Read())
                        {
                            found = true;
                            tag = rd.IsDBNull(0) ? null : rd[0]?.ToString();
                        }
                    }
                    if (!found) continue;
                    if (!CopyAndDeleteRow(cn, tr, id)) continue;
                    moved.Add(tag ?? "");
                }
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка переноса строк [{TableName}] → [{Schema.DeletedTable}]: {ex.Message}");
                throw;
            }

            if (moved.Count > 0)
                _log.Warn($"[{TableName}]: перенесено в [{Schema.DeletedTable}] — {moved.Count}: " +
                          string.Join(", ", moved));
            return moved;
        }

        // ===== F140: архив IO_LIST_DEL — просмотр и восстановление строк =====

        /// <summary>F140: WHERE по фильтру архива — подстроки (LIKE, «%» + Esc) и период по
        /// REV_DateModified. Параметры добавляются в args в порядке появления «?».</summary>
        private static string DeletedWhere(DeletedFilter filter, List<object> args)
        {
            var parts = new List<string>();
            void Like(string column, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                parts.Add($"[{column}] LIKE ?");
                args.Add("%" + Esc(value.Trim()) + "%");
            }
            Like("Tag", filter.Tag);
            Like("REV_FileName", filter.FileName);
            Like("REV_Sheet", filter.Sheet);
            Like("System", filter.System);
            if (filter.From.HasValue)
            {
                parts.Add("[REV_DateModified] >= ?");
                args.Add(filter.From.Value.Date);
            }
            if (filter.To.HasValue)
            {
                parts.Add("[REV_DateModified] < ?"); // включительно по день «По»
                args.Add(filter.To.Value.Date.AddDays(1));
            }
            return parts.Count == 0 ? "" : " WHERE " + string.Join(" AND ", parts);
        }

        /// <summary>F140: строки архива для окна «Архив удалённых сигналов» (новые первыми).
        /// Возвращаются только поля отображения; полная копия строки остаётся в IO_LIST_DEL.</summary>
        public List<DeletedPointRow> GetDeleted(DeletedFilter? filter = null)
        {
            filter ??= new DeletedFilter();
            var args = new List<object>();
            string where = DeletedWhere(filter, args);
            string top = filter.Limit > 0 ? $"TOP {filter.Limit} " : "";
            string sql = $"SELECT {top}[ID], [Tag], [Title], [System], [IoType], [REV_FileName], [REV_Sheet], " +
                         $"[REV_Description], [REV_DateModified], [{Schema.DeletedSourceColumn}], " +
                         $"[{Schema.DeletedSourceIdColumn}] " +
                         $"FROM [{Schema.DeletedTable}]{where} ORDER BY [ID] DESC";
            var list = new List<DeletedPointRow>();
            using var scope = Scope(); var cn = scope.Cn;
            using var cmd = Cmd(sql, cn);
            foreach (var a in args) OleDbArgs.Add(cmd, a);
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                list.Add(new DeletedPointRow
                {
                    Id = Convert.ToInt64(rd[0]),
                    Tag = rd[1]?.ToString() ?? "",
                    Title = rd.IsDBNull(2) ? null : rd[2]?.ToString(),
                    System = rd.IsDBNull(3) ? null : rd[3]?.ToString(),
                    IoType = rd.IsDBNull(4) ? null : rd[4]?.ToString(),
                    FileName = rd.IsDBNull(5) ? null : rd[5]?.ToString(),
                    Sheet = rd.IsDBNull(6) ? null : rd[6]?.ToString(),
                    Description = rd.IsDBNull(7) ? null : rd[7]?.ToString(),
                    DateModified = rd.IsDBNull(8) ? null : Convert.ToDateTime(rd[8]),
                    SourceTable = rd.IsDBNull(9) ? null : rd[9]?.ToString(),
                    SourceId = rd.IsDBNull(10) ? null : Convert.ToInt64(rd[10])
                });
            }
            return list;
        }

        /// <summary>F140: количество строк архива по фильтру (для статуса «всего/показано»).</summary>
        public int CountDeleted(DeletedFilter? filter = null)
        {
            filter ??= new DeletedFilter();
            var args = new List<object>();
            string where = DeletedWhere(filter, args);
            using var scope = Scope(); var cn = scope.Cn;
            using var cmd = Cmd($"SELECT COUNT(*) FROM [{Schema.DeletedTable}]{where}", cn);
            foreach (var a in args) OleDbArgs.Add(cmd, a);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        /// <summary>F140: есть ли в таблице строка с таким значением колонки (в транзакции).</summary>
        private static bool ValueExists(OleDbConnection cn, OleDbTransaction tr, string table,
            string column, object value)
        {
            using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM [{table}] WHERE [{column}] = ?", cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, value);
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        /// <summary>F140: копирование строки архива в целевую таблицу (обратный перенос F138).
        /// withId = true — восстанавливается исходный ID (SRC_ID), false — ID выдаёт счётчик Access
        /// (исходный ID занят другой записью или не сохранён в старых записях архива).</summary>
        private bool InsertFromDeleted(OleDbConnection cn, OleDbTransaction tr, long id, bool withId)
        {
            string cols = withId ? $"ID, {DataColList}" : DataColList;
            string select = withId
                ? $"[{Schema.DeletedSourceIdColumn}], {DataColList}"
                : DataColList;
            using var cmd = new OleDbCommand(
                $"INSERT INTO [{TableName}] ({cols}) SELECT {select} FROM [{Schema.DeletedTable}] WHERE [ID] = ?",
                cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, id);
            return cmd.ExecuteNonQuery() > 0;
        }


        /// <summary>F140: восстановление строк архива обратно в таблицу — обратный перенос F138:
        /// INSERT в целевую таблицу + DELETE из IO_LIST_DEL в одной транзакции. Правила:
        /// (1) строка из другой таблицы (SRC_Table) не восстанавливается; (2) тег, уже существующий
        /// в таблице, не дублируется (уникальный индекс UX_..._Tag) — строка остаётся в архиве;
        /// (3) исходный ID сохраняется, если он свободен, иначе строка получает новый ID.
        /// Аудит: действие Restore («восстановлен из IO_LIST_DEL»). Работает в сессии импорта (F2.9).</summary>
        public RestoreResult RestoreIdsFromDeleted(IReadOnlyCollection<long> ids)
        {
            var result = new RestoreResult();
            if (ids == null || ids.Count == 0) return result;

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                foreach (var id in ids.Distinct())
                {
                    string tag = "";
                    string? srcTable = null, fileName = null, sheet = null, system = null;
                    long? srcId = null;
                    bool found = false;
                    using (var sel = new OleDbCommand(
                        $"SELECT [Tag], [{Schema.DeletedSourceColumn}], [REV_FileName], [REV_Sheet], [System], " +
                        $"[{Schema.DeletedSourceIdColumn}] " +
                        $"FROM [{Schema.DeletedTable}] WHERE [ID] = ?", cn, tr))
                    {
                        sel.CommandTimeout = DbProbe.TimeoutSeconds;
                        OleDbArgs.Add(sel, id);
                        using var rd = sel.ExecuteReader();
                        if (rd.Read())
                        {
                            found = true;
                            tag = rd[0]?.ToString() ?? "";
                            srcTable = rd.IsDBNull(1) ? null : rd[1]?.ToString();
                            fileName = rd.IsDBNull(2) ? null : rd[2]?.ToString();
                            sheet = rd.IsDBNull(3) ? null : rd[3]?.ToString();
                            system = rd.IsDBNull(4) ? null : rd[4]?.ToString();
                            srcId = rd.IsDBNull(5) ? null : Convert.ToInt64(rd[5]); // F140: исходный ID
                        }
                    }
                    if (!found)
                    {
                        result.SkippedMissing++;
                        result.Details.Add(($"(ID {id})", "строки уже нет в архиве"));
                        continue;
                    }
                    // F140: чужая таблица — восстанавливать в текущую нельзя (данные другой таблицы)
                    if (!string.IsNullOrWhiteSpace(srcTable) &&
                        !string.Equals(srcTable.Trim(), TableName, StringComparison.OrdinalIgnoreCase))
                    {
                        result.SkippedForeignTable++;
                        result.Details.Add((tag, $"строка перенесена из таблицы [{srcTable}]"));
                        continue;
                    }
                    // F140: уникальный индекс Tag — существующий тег не дублируем
                    if (tag.Length > 0 && ValueExists(cn, tr, TableName, "Tag", tag))
                    {
                        result.SkippedExistingTag++;
                        result.Details.Add((tag, "тег уже есть в таблице — строка оставлена в архиве"));
                        continue;
                    }
                    bool keepId = srcId.HasValue && !ValueExists(cn, tr, TableName, "ID", srcId.Value);
                    if (!InsertFromDeleted(cn, tr, id, keepId))
                    {
                        result.SkippedMissing++;
                        result.Details.Add((tag, "не удалось скопировать строку из архива"));
                        continue;
                    }
                    if (!keepId) result.IdRegenerated++;
                    using (var del = new OleDbCommand(
                        $"DELETE FROM [{Schema.DeletedTable}] WHERE [ID] = ?", cn, tr))
                    {
                        del.CommandTimeout = DbProbe.TimeoutSeconds;
                        OleDbArgs.Add(del, id);
                        del.ExecuteNonQuery();
                    }
                    if (WriteAudit)
                        _audit.Record(TableName, tag, AuditAction.Restore, Schema.DeletedTable,
                            srcId.HasValue ? $"ID архива {id}, исходный ID {srcId}" : $"ID архива {id}",
                            TableName, fileName, system, sheet);
                    result.Restored++;
                }
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка восстановления строк из [{Schema.DeletedTable}] в [{TableName}]: {ex.Message}");
                throw;
            }

            if (result.Restored > 0)
                _log.Warn($"[{TableName}]: восстановлено из [{Schema.DeletedTable}] строк: {result.Restored}" +
                          (result.IdRegenerated > 0 ? $" (с новым ID: {result.IdRegenerated})" : "") +
                          $"; пропущено: {result.Skipped}");
            else
                _log.Info($"[{TableName}]: восстановление из [{Schema.DeletedTable}]: " +
                          $"восстановлено 0, пропущено {result.Skipped}");
            return result;
        }

        // ===== F147: переименование тегов (склейка удалённого и добавленного сигнала) =====

        /// <summary>F147: прочитать запись по ID в переданной транзакции (без обращения к Scope —
        /// внутри уже открытой транзакции импорта).</summary>
        private IoPoint? GetByIdIn(OleDbConnection cn, OleDbTransaction tr, long id)
        {
            using var cmd = new OleDbCommand($"SELECT {ColList} FROM [{TableName}] WHERE [ID] = ?", cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, id);
            using var rd = cmd.ExecuteReader();
            return rd.Read() ? ReadPoint(rd) : null;
        }

        /// <summary>F147: запись по точному тегу в переданной транзакции.</summary>
        private IoPoint? GetByTagIn(OleDbConnection cn, OleDbTransaction tr, string tag)
        {
            using var cmd = new OleDbCommand($"SELECT {ColList} FROM [{TableName}] WHERE [Tag] = ?", cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, tag);
            using var rd = cmd.ExecuteReader();
            return rd.Read() ? ReadPoint(rd) : null;
        }

        /// <summary>F147: полная строка архива по ID записи IO_LIST_DEL + исходный ID (SRC_ID).
        /// ReadPoint возвращает архивный ID; исходный ID старой строки — отдельно.</summary>
        private (IoPoint? Point, long? SourceId) GetDeletedPointIn(OleDbConnection cn, OleDbTransaction tr, long archiveId)
        {
            string sql = $"SELECT {ColList}, [{Schema.DeletedSourceIdColumn}] AS [SrcId] " +
                         $"FROM [{Schema.DeletedTable}] WHERE [ID] = ?";
            using var cmd = new OleDbCommand(sql, cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, archiveId);
            using var rd = cmd.ExecuteReader();
            if (!rd.Read()) return (null, null);
            var point = ReadPoint(rd);
            long? srcId = rd["SrcId"] == DBNull.Value ? null : Convert.ToInt64(rd["SrcId"]);
            return (point, srcId);
        }

        /// <summary>F147: последняя запись архива по тегу (только строки этой таблицы: SRC_Table =
        /// TableName или пусто — архивы до F140). null — строки нет.</summary>
        private long? FindDeletedArchiveId(OleDbConnection cn, OleDbTransaction tr, string tag)
        {
            string sql = $"SELECT TOP 1 [ID] FROM [{Schema.DeletedTable}] WHERE [Tag] = ? " +
                         $"AND ([{Schema.DeletedSourceColumn}] = ? OR [{Schema.DeletedSourceColumn}] IS NULL) " +
                         "ORDER BY [ID] DESC";
            using var cmd = new OleDbCommand(sql, cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(cmd, tag);
            OleDbArgs.Add(cmd, TableName);
            object? v = cmd.ExecuteScalar();
            return v == null || v is DBNull ? null : Convert.ToInt64(v);
        }

        /// <summary>F147: полные строки архива для указанных тегов (по тегу — последняя запись).
        /// Читаются только строки этой таблицы; теги, которых нет в архиве, пропускаются.
        /// ID строки — ID записи архива IO_LIST_DEL (по нему выполняется склейка); исходный ID
        /// удалённой строки хранится в SRC_ID и восстанавливается применяющей парой.</summary>
        public List<IoPoint> GetDeletedPointsForTags(IReadOnlyCollection<string> tags)
        {
            var result = new List<IoPoint>();
            if (tags == null || tags.Count == 0) return result;
            var wanted = new HashSet<string>(tags.Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim()), StringComparer.OrdinalIgnoreCase);
            if (wanted.Count == 0) return result;

            using var scope = Scope(); var cn = scope.Cn;
            // Один проход по архиву этой таблицы: новые записи первыми — по тегу берём последнюю
            string sql = $"SELECT {ColList}, [{Schema.DeletedSourceColumn}] AS [SrcTable] " +
                         $"FROM [{Schema.DeletedTable}] " +
                         "WHERE [Tag] IS NOT NULL ORDER BY [ID] DESC";
            using var cmd = Cmd(sql, cn);
            using var rd = cmd.ExecuteReader();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (rd.Read())
            {
                string tag = rd["Tag"]?.ToString()?.Trim() ?? "";
                if (tag.Length == 0 || !wanted.Contains(tag) || !seen.Add(tag)) continue;
                string? srcTable = rd["SrcTable"] == DBNull.Value ? null : rd["SrcTable"]?.ToString();
                if (!string.IsNullOrWhiteSpace(srcTable) &&
                    !string.Equals(srcTable.Trim(), TableName, StringComparison.OrdinalIgnoreCase))
                    continue; // чужая таблица
                result.Add(ReadPoint(rd)); // ID — запись архива (для склейки/удаления)
                if (seen.Count == wanted.Count) break;
            }
            return result;
        }

        /// <summary>F147: вставка строки с параметрами всех полей (ID — по флагу withId).</summary>
        private void InsertPointIn(OleDbConnection cn, OleDbTransaction tr, IoPoint p, bool withId, long id)
        {
            string cols = withId ? $"ID, {DataColList}" : DataColList;
            string pars = withId ? $"?, {ParamList}" : ParamList;
            using var cmd = new OleDbCommand($"INSERT INTO [{TableName}] ({cols}) VALUES ({pars})", cn, tr);
            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
            if (withId) OleDbArgs.Add(cmd, id);
            AddFieldParameters(cmd, p);
            cmd.ExecuteNonQuery();
        }


        /// <summary>F147: склейка пар «переименованный тег» (главный метод фичи). Для каждой пары:
        /// (1) находится добавленная строка (NewId/новый тег) и запись архива (OldTag);
        /// (2) проверяется, что новый тег не принадлежит другой строке; (3) старая строка копируется,
        /// получает новый Tag и поля новой строки по mappedColumns (поля вне файла — M_*, CBL_*,
        /// EQP_*, ручные — остаются у старой), PTag_* пересчитываются, REV_* — из новой строки,
        /// REV_DateEntered сохраняется; (4) новая строка удаляется, старая вставляется с исходным
        /// ID (если свободен) и покидает архив; (5) пишется аудит (TagRenamed + Update + Restore +
        /// Delete поглощённой). Всё — в одной транзакции: работает внутри сессии импорта (F2.9)
        /// и самостоятельно (окно анализа F147).</summary>
        public TagRenameApplyResult MergeRenamedTags(IReadOnlyList<TagRenamePair> pairs,
            IReadOnlySet<string>? mappedColumns)
        {
            var result = new TagRenameApplyResult();
            if (pairs == null || pairs.Count == 0) return result;

            // Набор переносимых колонок: только замаппленные (F2.10), Tag переносится отдельно
            var applyCols = mappedColumns == null
                ? null
                : new HashSet<string>(mappedColumns.Where(c =>
                    !string.Equals(c, "Tag", StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                foreach (var pair in pairs)
                {
                    string oldTag = (pair.OldTag ?? "").Trim();
                    string newTag = (pair.NewTag ?? "").Trim();
                    if (oldTag.Length == 0 || newTag.Length == 0)
                    {
                        result.Skipped++;
                        result.Details.Add((pair.OldTag ?? "", "пустой тег в паре"));
                        continue;
                    }

                    // 1. Добавленная (новая) строка — источник значений полей
                    var newPoint = pair.NewId > 0 ? GetByIdIn(cn, tr, pair.NewId) : null;
                    newPoint ??= GetByTagIn(cn, tr, newTag);
                    if (newPoint == null)
                    {
                        result.Skipped++;
                        result.Details.Add((newTag, "добавленная строка не найдена в таблице"));
                        continue;
                    }

                    // 2. Запись архива со старой строкой
                    long archiveId = pair.DeletedRowId > 0 ? pair.DeletedRowId : 0;
                    if (archiveId == 0) archiveId = FindDeletedArchiveId(cn, tr, oldTag) ?? 0;
                    var (oldPoint, srcId) = archiveId > 0
                        ? GetDeletedPointIn(cn, tr, archiveId)
                        : (null, null);
                    if (oldPoint == null)
                    {
                        result.Skipped++;
                        result.Details.Add((oldTag, "удалённая строка не найдена в " + Schema.DeletedTable));
                        continue;
                    }

                    // 3. Новый тег не должен принадлежать другой строке (уникальный индекс Tag)
                    var occupied = GetByTagIn(cn, tr, newTag);
                    if (occupied != null && occupied.Id != newPoint.Id)
                    {
                        result.Skipped++;
                        result.Details.Add((newTag, "тег уже существует в таблице — склейка отменена"));
                        continue;
                    }

                    ApplyRenamePairIn(cn, tr, pair, archiveId, srcId, oldPoint, newPoint, applyCols, result);
                }
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                result.Failed++;
                _log.Error($"F147: ошибка склейки переименованных тегов [{TableName}]: {ex.Message}");
                throw;
            }

            if (result.Applied > 0)
                _log.Warn($"F147: переименовано тегов [{TableName}] — {result.Applied}: " +
                          string.Join(", ", result.Tags));
            foreach (var (tag, reason) in result.Details)
                _log.Warn($"F147: пропущена пара «{tag}»: {reason}");
            return result;
        }


        /// <summary>F147: применение одной пары внутри транзакции (вызывается из MergeRenamedTags):
        /// склейка полей, удаление новой строки, возврат старой с новым тегом, удаление записи
        /// архива и записи аудита.</summary>
        private void ApplyRenamePairIn(OleDbConnection cn, OleDbTransaction tr, TagRenamePair pair,
            long archiveId, long? srcId, IoPoint oldPoint, IoPoint newPoint,
            IReadOnlySet<string>? applyCols, TagRenameApplyResult result)
        {
            string oldTag = (oldPoint.Tag ?? pair.OldTag).Trim();
            string newTag = (pair.NewTag ?? "").Trim();

            // Склейка: поля новой строки поверх старой (поля вне файла остаются старыми)
            var merged = CopyPoint(oldPoint);
            if (applyCols == null)
            {
                foreach (var col in Schema.DataColumns)
                    if (!Schema.AutoColumns.Contains(col) &&
                        !string.Equals(col, "Tag", StringComparison.OrdinalIgnoreCase))
                        FieldRegistry.SetValue(merged, col, FieldRegistry.GetValue(newPoint, col));
            }
            else
            {
                foreach (var col in applyCols)
                    FieldRegistry.SetValue(merged, col, FieldRegistry.GetValue(newPoint, col));
            }
            merged.Identification.Tag = newTag;
            TagParser.Fill(merged); // PTag_* — из нового тега
            merged.Revision ??= new Revision();
            merged.Revision.FileName = newPoint.Revision?.FileName;
            merged.Revision.Sheet = newPoint.Revision?.Sheet;
            merged.Revision.RowNumber = newPoint.Revision?.RowNumber;
            merged.Revision.Author = newPoint.Revision?.Author;
            merged.Revision.DateEntered ??= newPoint.Revision?.DateEntered; // дата внесения старой строки
            merged.Revision.DateModified = DateTime.Now;

            // Изменения полей — для аудита (Tag пишется записью TagRenamed, а не Update)
            var changes = ComputeDataChanges(oldPoint, merged, applyCols)
                .Where(c => !string.Equals(c.Field.Column, "Tag", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Удалить добавленную строку, вернуть старую строку с новым тегом и полями новой
            using (var del = new OleDbCommand($"DELETE FROM [{TableName}] WHERE [ID] = ?", cn, tr))
            {
                del.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(del, newPoint.Id);
                del.ExecuteNonQuery();
            }
            long originalId = srcId ?? oldPoint.Id;
            bool keepId = originalId > 0 && !ValueExists(cn, tr, TableName, "ID", originalId);
            merged.Id = keepId ? originalId : 0;
            InsertPointIn(cn, tr, merged, keepId, originalId);
            using (var delOld = new OleDbCommand(
                $"DELETE FROM [{Schema.DeletedTable}] WHERE [ID] = ?", cn, tr))
            {
                delOld.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(delOld, archiveId);
                delOld.ExecuteNonQuery();
            }

            // Аудит: переименование (с процентом), изменения полей, возврат из архива, поглощение
            string? file = newPoint.Revision?.FileName;
            string? sheet = newPoint.Revision?.Sheet;
            string? system = merged.Identification.System ?? newPoint.Identification.System;
            if (WriteAudit)
            {
                _audit.Record(TableName, newTag, AuditAction.TagRenamed, "Tag", oldTag, newTag,
                    file, system, sheet, pair.Percent);
                foreach (var (f, o, n) in changes)
                    _audit.Record(TableName, newTag, AuditAction.Update, f.Column, o, n,
                        file, system, sheet);
                _audit.Record(TableName, oldTag, AuditAction.Restore, Schema.DeletedTable,
                    $"ID архива {archiveId}" + (srcId.HasValue ? $", исходный ID {srcId}" : ""),
                    TableName, file, system, sheet);
                _audit.Record(TableName, newTag, AuditAction.Delete, "(объединение переименования)",
                    newTag, oldTag, file, system, sheet);
            }

            result.Applied++;
            result.Tags.Add(newTag);
        }

        /// <summary>F147: копия строки по всем колонкам (реестр полей) — склейка меняет копию,
        /// исходная (архивная) остаётся для сравнения «было → стало» в аудите.</summary>
        private static IoPoint CopyPoint(IoPoint source)
        {
            var copy = new IoPoint();
            foreach (var f in FieldRegistry.Fields)
                f.Set(copy, f.Get(source));
            copy.Id = source.Id;
            return copy;
        }


        // ===== F2.11/F2.16: замена документа (документ = файл + вкладка) =====
        /// <summary>Список документов таблицы (пары непустой REV_FileName + REV_Sheet)
        /// — для диалога «взамен какого». Старые записи без вкладки — Sheet = null.
        /// F139: имена нормализуются (DocumentRef — пробелы по краям снимаются) и пары
        /// дедуплицируются без учёта регистра: « SIS-EN» и «SIS-EN» — один документ,
        /// а не два пункта в диалоге. Исходные значения в БД не меняются.</summary>
        public List<(string FileName, string? Sheet)> GetDocuments()
        {
            var list = new List<(string, string?)>();
            var seen = new HashSet<string>(StringComparer.Ordinal); // F139: ключ DocumentRef
            using var scope = Scope(); var cn = scope.Cn;
            string sql = $@"SELECT [REV_FileName], [REV_Sheet] FROM [{TableName}]
                WHERE [REV_FileName] IS NOT NULL AND [REV_FileName] <> ''
                ORDER BY [REV_FileName], [REV_Sheet]";
            using var cmd = Cmd(sql, cn);
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                string file = DocumentRef.File(rd[0]?.ToString());
                if (file.Length == 0) continue;
                string? sheet = DocumentRef.Sheet(rd.IsDBNull(1) ? null : rd[1]?.ToString());
                if (!seen.Add(DocumentRef.Key(file, sheet))) continue; // F139: дубль после нормализации
                list.Add((file, sheet));
            }
            list.Sort((a, b) => string.CompareOrdinal(
                DocumentRef.Key(a.Item1, a.Item2), DocumentRef.Key(b.Item1, b.Item2)));
            return list;
        }

        /// <summary>F2.11/F2.16/F2.17 + F138/F139: замена документов (мультивыбор — ревизии/вкладки): теги
        /// каждого документа из replacedDocs, отсутствующие в tagsInFile (новая вкладка), получают
        /// причину в REV_Description (MarkedDelete, красным в аудите) и ПЕРЕНОСЯТСЯ в IO_LIST_DEL —
        /// полная копия строки (все колонки + ID) + DELETE из целевой таблицы в одной транзакции;
        /// выжившие переносятся на новый документ (file + sheet) с OldValue = реальный прежний документ
        /// записи. Записи, уже принадлежащие новому документу, не переносятся (идемпотентность).
        /// F139: документ сравнивается через DocumentRef (пробелы по краям и регистр не важны), а
        /// отбор строк документов-заменителей идёт В ПАМЯТИ: прежний SQL `[REV_Sheet] = ?` не находил
        /// записи с именем вкладки « SIS-EN» по значению «SIS-EN» (0 строк → замена молча не работала).
        /// Возвращает ReplaceDocumentResult: перенесённые теги + счётчики «сверено/перелиновано» для
        /// диагностики (W009 — документы выбраны, а сверено 0 строк). См. IIOListRepository.</summary>
        public ReplaceDocumentResult MarkMissingTagsForDeletion(IReadOnlySet<string> tagsInFile,
            IReadOnlyList<(string FileName, string? Sheet)> replacedDocs, string newFileName, string? newSheet)
        {
            var result = new ReplaceDocumentResult();
            if (replacedDocs.Count == 0) return result;

            string marker = $"Удаляются, отсутствуют в последней версии файла {newFileName}";
            string? destSheet = DocumentRef.Sheet(newSheet);

            // Нормализация списка документов-заменителей (F2.17/F139): дедупликация по ключу
            // DocumentRef — « SIS-EN» и «SIS-EN» это один документ, а не два прохода
            var docs = new List<(string FileName, string? Sheet)>();
            var docKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in replacedDocs)
            {
                string file = DocumentRef.File(d.FileName);
                var sheet = DocumentRef.Sheet(d.Sheet);
                if (file.Length == 0) continue;
                if (docKeys.Add(DocumentRef.Key(file, sheet))) docs.Add((file, sheet));
            }
            if (docs.Count == 0) return result;
            result.Documents.AddRange(docs);

            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;

            try
            {
                // F139: читаем строки с непустым документом и отбираем документы-заменители В ПАМЯТИ
                // (DocumentRef: без пробелов по краям, без учёта регистра). Прежний SQL-WHERE по
                // равенству не находил « SIS-EN» по «SIS-EN» — замена молча не срабатывала.
                var missing = new List<(long Id, string Tag, string? OldDesc, string? System, string? OwnFile, string? OwnSheet)>();
                var survivors = new List<(long Id, string Tag, string? System, string? OwnFile, string? OwnSheet)>();
                using (var cmd = new OleDbCommand(
                    $@"SELECT [ID], [Tag], [REV_Description], [System], [REV_FileName], [REV_Sheet] FROM [{TableName}]
                        WHERE [REV_FileName] IS NOT NULL AND [REV_FileName] <> ''", cn, tr))
                {
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                    {
                        string? ownFile = rd.IsDBNull(4) ? null : rd[4]?.ToString(); // прежний документ записи (F2.17)
                        string? ownSheet = rd.IsDBNull(5) ? null : rd[5]?.ToString();
                        // F139: документ строки должен совпасть с одним из заменяемых
                        if (!docKeys.Contains(DocumentRef.Key(ownFile, ownSheet))) continue;
                        long id = Convert.ToInt64(rd[0]);
                        string tag = rd[1]?.ToString() ?? "";
                        string? oldDesc = rd.IsDBNull(2) ? null : rd[2]?.ToString();
                        string? sys = rd.IsDBNull(3) ? null : rd[3]?.ToString(); // F7.6: система записи
                        result.Scanned++;
                        if (tagsInFile.Contains(tag)) survivors.Add((id, tag, sys, ownFile, ownSheet));
                        else missing.Add((id, tag, oldDesc, sys, ownFile, ownSheet));
                    }
                }

                var now = DateTime.Now;

                // F138: отсутствующие в новой версии файла — фиксируем причину в REV_Description и
                // ПЕРЕНОСИМ строку в IO_LIST_DEL (полная копия всех колонок + DELETE из целевой
                // таблицы): безвозвратного удаления нет, старые данные остаются в архиве. Строки,
                // помеченные ранее (старые БД до F138), тоже переносятся — маркер уже стоит.
                foreach (var (id, tag, oldDesc, sys, _, _) in missing)
                {
                    if (!string.Equals(oldDesc?.Trim(), marker, StringComparison.Ordinal))
                    {
                        using (var cmd = new OleDbCommand(
                            $"UPDATE [{TableName}] SET [REV_Description] = ?, [REV_DateModified] = ? WHERE [ID] = ?", cn, tr))
                        {
                            cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                            OleDbArgs.Add(cmd, marker);
                            OleDbArgs.Add(cmd, now);
                            OleDbArgs.Add(cmd, id);
                            cmd.ExecuteNonQuery();
                        }
                        if (WriteAudit)
                            _audit.Record(TableName, tag, AuditAction.MarkedDelete, "REV_Description", oldDesc, marker,
                                newFileName, sys, destSheet); // F7.6/F7.7: инициирующий документ — новый файл+вкладка
                    }
                    // F138: перенос в IO_LIST_DEL (копия + DELETE) в той же транзакции импорта
                    if (CopyAndDeleteRow(cn, tr, id)) result.Tags.Add(tag);
                }

                // Выжившие теги документов переносятся на новый документ (корректная линовка версий);
                // записи уже нового документа не трогаются — повторный импорт идемпотентен (F2.16)
                foreach (var (id, tag, sys, ownFile, ownSheet) in survivors)
                {
                    // F139: сравнение документа через DocumentRef (пробелы по краям/регистр не важны)
                    bool alreadyNewDoc = DocumentRef.Same(ownFile, ownSheet, newFileName, destSheet);
                    if (alreadyNewDoc) continue;

                    using (var cmd = new OleDbCommand(
                        $"UPDATE [{TableName}] SET [REV_FileName] = ?, [REV_Sheet] = ?, [REV_DateModified] = ? WHERE [ID] = ?", cn, tr))
                    {
                        cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                        OleDbArgs.Add(cmd, newFileName);
                        OleDbArgs.Add(cmd, destSheet);
                        OleDbArgs.Add(cmd, now);
                        OleDbArgs.Add(cmd, id);
                        cmd.ExecuteNonQuery();
                    }
                    result.Relined++; // F139: счётчик перелиновки (диагностика «тихого нуля»)
                    if (WriteAudit)
                    {
                        // F2.17: OldValue — реальный прежний документ записи (в мульти-замене записи
                        // приходят из разных документов, а не из одного «replacedFileName»)
                        _audit.Record(TableName, tag, AuditAction.Update, "REV_FileName", ownFile, newFileName,
                            newFileName, sys, destSheet); // F7.6/F7.7: инициирующий документ — новый файл+вкладка
                        // F2.16: смена вкладки документа у выжившей записи — отдельная строка аудита
                        // (F139: « SIS-EN» и «SIS-EN» — одна вкладка, лишней записи аудита не будет)
                        if (!string.Equals(DocumentRef.Sheet(ownSheet) ?? "", destSheet ?? "",
                                StringComparison.OrdinalIgnoreCase))
                            _audit.Record(TableName, tag, AuditAction.Update, "REV_Sheet", ownSheet, destSheet,
                                newFileName, sys, destSheet);
                    }
                }

                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка пометки на удаление (замена документов {DescribeDocs(docs)}): {ex.Message}");
                throw;
            }

            if (result.Moved > 0)
                _log.Warn($"Замена документов ({docs.Count}): {DescribeDocs(docs)} — перенесено в " +
                          $"[{Schema.DeletedTable}]: {result.Moved} (аудит MarkedDelete, красным); " +
                          $"перелиновано: {result.Relined}; сверено строк: {result.Scanned}");
            else
                _log.Info($"Замена документов ({docs.Count}): {DescribeDocs(docs)} — " +
                          $"сверено строк: {result.Scanned}; перелиновано: {result.Relined}; переносить нечего");
            return result;

            static string DescribeDocs(List<(string FileName, string? Sheet)> docs) =>
                string.Join(", ", docs.Select(d => d.Sheet == null ? $"«{d.FileName}» (без вкладки)" : $"«{d.FileName}» :: «{d.Sheet}»"));
        }

        /// <summary>F2.17: копия строки в IO_LIST_DublicateTag (все копии повторяющихся тегов — включая первую;
        /// без аудита, без уникального индекса). Внутри сессии импорта пишется в её транзакции.</summary>
        public void InsertDuplicate(IoPoint p)
        {
            using var scope = Scope(); var cn = scope.Cn;
            bool ownTr = _sessionTr == null;
            using var trOwn = ownTr ? cn.BeginTransaction() : null;
            var tr = trOwn ?? _sessionTr!;
            try
            {
                // даты для копии: если upsert был Unchanged — проставляем явно (копия = фиксация события)
                p.Revision ??= new Revision();
                p.Revision.DateEntered ??= DateTime.Now;
                p.Revision.DateModified ??= DateTime.Now;

                string cols = string.Join(", ", FieldRegistry.Columns.Select(c => $"[{c}]"));
                string sql = $"INSERT INTO [{Schema.DuplicateTable}] ({cols}) VALUES ({ParamList})";
                using var cmd = new OleDbCommand(sql, cn, tr);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                AddFieldParameters(cmd, p);
                cmd.ExecuteNonQuery();
                if (ownTr) tr.Commit();
            }
            catch (Exception ex)
            {
                if (ownTr) tr.Rollback();
                _log.Error($"Ошибка копии в [{Schema.DuplicateTable}] (Tag={p.Tag}): {ex.Message}");
                throw;
            }
        }

        /// <summary>F2.15: запись аудита TagCleaned — нормализация Tag (удаление пробелов) при импорте.</summary>
        public void RecordTagCleanedAudit(string? oldTag, string? newTag, string? fileName, string? sheet, string? system)
        {
            if (!WriteAudit) return;
            _audit.Record(TableName, newTag, AuditAction.TagCleaned, "Tag", oldTag, newTag, fileName, system, sheet);
        }

        /// <summary>F9.1: запись аудита Duplicate — задвоение тега между документами: тег уже существует
        /// в БД из другого документа (файл + вкладка), а импортируется из текущего. Равноправная
        /// запись истории (как Insert/Update), отображается жёлтым. Старый/новый документ — в
        /// OldValue/NewValue; FileName/Sheet аудита — инициирующий документ.</summary>
        public void RecordDuplicateTagAudit(string? tag, string? oldFileName, string? oldSheet,
            string? newFileName, string? newSheet, string? system)
        {
            if (!WriteAudit) return;
            string oldDoc = FormatDocument(oldFileName, oldSheet);
            string newDoc = FormatDocument(newFileName, newSheet);
            _audit.Record(TableName, tag, AuditAction.Duplicate, "Tag", oldDoc, newDoc,
                newFileName, system, newSheet);
        }

        /// <summary>Формат документа «файл :: вкладка» (как в диалоге замены F2.16).</summary>
        private static string FormatDocument(string? fileName, string? sheet)
        {
            string file = string.IsNullOrWhiteSpace(fileName) ? "(без файла)" : fileName!;
            return string.IsNullOrWhiteSpace(sheet) ? $"{file} (без вкладки)" : $"{file} :: {sheet}";
        }
    }
}
