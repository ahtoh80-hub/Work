using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// F119: маршрутизация XML-шаблонов по хранилищам.
    /// Правило: ЛОГИКА (тело без «.DataOut[»/«.DataIn[») живёт ТОЛЬКО в
    /// SCADA_ALGO_TEMPLATES; шаблон чтения (есть «.DataOut[») — в SCADA_DATAOUT_TEMPLATES;
    /// шаблон записи (есть «.DataIn[») — в SCADA_DATAIN_TEMPLATES. Одно и то же имя
    /// в разных таблицах не дублируется: при смене вида шаблона строка переносится.
    /// Метаданные — как в data-шаблонах (F81/F108): FilePath хранит только ИМЯ
    /// файла-источника (пути не сохраняются), Version +1 при сохранении,
    /// SavedAt «yyyy.MM.dd HH:mm». Тело всегда читается из Body (файлы не нужны).
    /// </summary>
    public sealed class ScadaTemplateStore
    {
        /// <summary>F119.1: значения [Scope] в SCADA_TEMPLATE_VARS — у каждого вида шаблона
        /// свой скоуп маппинга объектов (логика больше не смешивается с dataout).</summary>
        public const string ScopeMaster = "masterobj";
        public const string ScopeDataOut = "dataout";
        public const string ScopeDataIn = "datain";
        public const string ScopeLogic = "logic";

        private readonly string _dbPath;

        public ScadaTemplateStore(string dbPath) => _dbPath = dbPath;

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>Хранилище пригодно к работе (путь задан и файл существует).</summary>
        public bool Enabled => !string.IsNullOrEmpty(_dbPath) && File.Exists(_dbPath);

        /// <summary>F119: итог миграции логических шаблонов (для журнала/статуса).</summary>
        public sealed class MigrationResult
        {
            /// <summary>Строк перенесено из SCADA_DATAOUT_/SCADA_DATAIN_TEMPLATES в SCADA_ALGO_TEMPLATES.</summary>
            public int Moved;

            /// <summary>Строк ALGO, у которых FilePath был путём и стал именем файла.</summary>
            public int Normalized;

            /// <summary>Строк ALGO с заполненными Version/SavedAt.</summary>
            public int Stamped;

            /// <summary>Строк SCADA_TEMPLATE_VARS, перенесённых в scope «logic» (F119.1).</summary>
            public int ScopeMoved;

            /// <summary>Строк шаблонов с нормализованным режимом (F119.9).</summary>
            public int ModeFixed;

            /// <summary>Ошибка миграции (пусто — успешно).</summary>
            public string Error = "";

            public bool Changed => Moved > 0 || Normalized > 0 || Stamped > 0 ||
                                   ScopeMoved > 0 || ModeFixed > 0;

            public override string ToString() =>
                $"F119: логика — перенесено {Moved}, путей нормализовано {Normalized}, " +
                $"версий проставлено {Stamped}, строк маппинга в scope logic: {ScopeMoved}, " +
                $"режимов нормализовано: {ModeFixed}";
        }

        // ================== Классификация ==================

        /// <summary>F119: вид шаблона по телу (см. <see cref="ScadaDataOutXmlService.TemplateKind"/>).</summary>
        public static ScadaDataOutXmlService.TemplateKind Classify(string? body) =>
            ScadaDataOutXmlService.ClassifyTemplate(body);

        // ================== Сохранение ==================

        /// <summary>F149: максимальная версия шаблона по всем трём хранилищам
        /// (SCADA_ALGO_/SCADA_DATAOUT_/SCADA_DATAIN_TEMPLATES). Ревизия сквозная: когда
        /// шаблон меняет вид (логика ↔ чтение ↔ запись), строка уходит в другую таблицу,
        /// но версия продолжает расти, а не начинается с 1.</summary>
        public static int MaxVersion(OleDbConnection cn, OleDbTransaction? tr, string name)
        {
            int max = 0;
            foreach (string table in new[]
                     {
                         Schema.ScadaAlgoTemplatesTable,
                         Schema.ScadaDataOutTemplatesTable,
                         Schema.ScadaDataInTemplatesTable
                     })
            {
                using var sel = new OleDbCommand($"SELECT [Version] FROM [{table}] WHERE [Name] = ?", cn, tr);
                sel.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(sel, name);
                object? o = sel.ExecuteScalar();
                if (o != null && o != DBNull.Value) max = Math.Max(max, Convert.ToInt32(o));
            }
            return max;
        }

        /// <summary>F119: сохранить шаблон в хранилище, соответствующее виду тела.
        /// <paramref name="fallback"/> — куда писать нераспознанное тело (историческое
        /// поведение: чтение → DATAOUT, запись → DATAIN).</summary>
        public ScadaDataOutXmlService.TemplateKind Save(string name, string body,
            string? filePath = null, int? version = null,
            ScadaDataOutXmlService.TemplateKind fallback = ScadaDataOutXmlService.TemplateKind.Read)
        {
            var kind = Classify(body);
            switch (kind)
            {
                case ScadaDataOutXmlService.TemplateKind.Logic:
                    SaveLogic(name, body, filePath, version);
                    return kind;
                case ScadaDataOutXmlService.TemplateKind.Write:
                    SaveDataTemplate(Schema.ScadaDataInTemplatesTable, name, body, filePath, version);
                    return kind;
                case ScadaDataOutXmlService.TemplateKind.Read:
                    SaveDataTemplate(Schema.ScadaDataOutTemplatesTable, name, body, filePath, version);
                    return kind;
                default:
                    // тело не разобрано — не теряем ввод пользователя: пишем по направлению окна
                    if (fallback == ScadaDataOutXmlService.TemplateKind.Write)
                    {
                        SaveDataTemplate(Schema.ScadaDataInTemplatesTable, name, body, filePath, version);
                        return ScadaDataOutXmlService.TemplateKind.Write;
                    }
                    SaveDataTemplate(Schema.ScadaDataOutTemplatesTable, name, body, filePath, version);
                    return ScadaDataOutXmlService.TemplateKind.Read;
            }
        }

        /// <summary>F119: сохранить логический шаблон в SCADA_ALGO_TEMPLATES и убрать
        /// одноимённые строки из data-таблиц (логика в них не хранится).</summary>
        public void SaveLogic(string name, string body, string? filePath = null, int? version = null)
        {
            string n = RequireName(name);
            RequireDb();
            // F129: шаблон с недопустимыми символами XML / неразбираемым телом в БД не пишется
            XmlTextGuard.EnsureSavable(body, $"логический шаблон «{n}»");
            for (int attempt = 1; ; attempt++)
            {
                try { SaveLogicOnce(n, body ?? "", filePath ?? "", version); return; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private void SaveLogicOnce(string name, string body, string filePath, int? version)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                UpsertLogicRow(cn, tr, name, body, filePath, version, null);
                DeleteByName(cn, tr, Schema.ScadaDataOutTemplatesTable, name);
                DeleteByName(cn, tr, Schema.ScadaDataInTemplatesTable, name);
                // F119.1: маппинг объектов логики живёт в своём scope «logic»
                MoveVarsScope(cn, tr, name, ScopeLogic);
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F119: сохранить data-шаблон (чтение/запись) в указанную таблицу и убрать
        /// одноимённую строку из SCADA_ALGO_TEMPLATES (шаблон перестал быть логикой).</summary>
        public void SaveDataTemplate(string table, string name, string body,
            string? filePath = null, int? version = null)
        {
            if (table != Schema.ScadaDataOutTemplatesTable && table != Schema.ScadaDataInTemplatesTable)
                throw new ArgumentException(
                    "F119: таблица data-шаблона — SCADA_DATAOUT_TEMPLATES или SCADA_DATAIN_TEMPLATES",
                    nameof(table));
            string n = RequireName(name);
            RequireDb();
            // F129: шаблон с недопустимыми символами XML / неразбираемым телом в БД не пишется
            XmlTextGuard.EnsureSavable(body, $"шаблон «{n}»");
            for (int attempt = 1; ; attempt++)
            {
                try { SaveDataTemplateOnce(table, n, body ?? "", filePath ?? "", version); return; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private void SaveDataTemplateOnce(string table, string name, string body,
            string filePath, int? version)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                // F81: версия (+1) и имя файла-источника — читаем до удаления строки
                int ver = 0; string oldSrc = ""; string oldMode = "";
                using (var sel = new OleDbCommand(
                    $"SELECT [Version], [FilePath], [Mode] FROM [{table}] WHERE [Name] = ?", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(sel, name);
                    using var rd = sel.ExecuteReader();
                    if (rd.Read())
                    {
                        ver = rd.IsDBNull(0) ? 0 : Convert.ToInt32(rd.GetValue(0));
                        oldSrc = rd.IsDBNull(1) ? "" : rd.GetString(1);
                        oldMode = rd.IsDBNull(2) ? "" : rd.GetString(2);
                    }
                }
                string source = Path.GetFileName(filePath.Trim().Length > 0 ? filePath : oldSrc);
                // F149: ревизия сквозная по трём хранилищам — при смене вида шаблона
                // (логика → чтение/запись) версия не сбрасывается в 1
                ver = Math.Max(ver, MaxVersion(cn, tr, name));
                ver = (version.HasValue && version.Value >= 0) ? version.Value : ver + 1;
                string savedAt = DateTime.Now.ToString("yyyy.MM.dd HH:mm");
                // F119.8: режим data-шаблона (по умолчанию «Адрес»)
                string mode = string.IsNullOrWhiteSpace(oldMode) ? "Адрес" : oldMode.Trim();
                DeleteByName(cn, tr, table, name);
                using (var ins = new OleDbCommand(
                    $@"INSERT INTO [{table}] ([Name], [Body], [FilePath], [Version], [SavedAt], [Mode])
                       VALUES (?, ?, ?, ?, ?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, name);
                    OleDbArgs.Add(ins, body);
                    OleDbArgs.Add(ins, source);
                    OleDbArgs.Add(ins, ver);
                    OleDbArgs.Add(ins, savedAt);
                    OleDbArgs.Add(ins, mode);
                    ins.ExecuteNonQuery();
                }
                DeleteByName(cn, tr, Schema.ScadaAlgoTemplatesTable, name);
                // F119.1: маппинг объектов переезжает в scope своего вида шаблона
                MoveVarsScope(cn, tr, name,
                    table == Schema.ScadaDataInTemplatesTable ? ScopeDataIn : ScopeDataOut);
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F119: upsert строки SCADA_ALGO_TEMPLATES (метаданные F81/F108).</summary>
        private static void UpsertLogicRow(OleDbConnection cn, OleDbTransaction tr,
            string name, string body, string filePath, int? version, string? savedAt)
        {
            int ver = 0; string oldSrc = ""; string oldMode = "";
            using (var sel = new OleDbCommand(
                $"SELECT [Version], [FilePath], [Mode] FROM [{Schema.ScadaAlgoTemplatesTable}] WHERE [Name] = ?", cn, tr))
            {
                sel.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(sel, name);
                using var rd = sel.ExecuteReader();
                if (rd.Read())
                {
                    ver = rd.IsDBNull(0) ? 0 : Convert.ToInt32(rd.GetValue(0));
                    oldSrc = rd.IsDBNull(1) ? "" : rd.GetString(1);
                    oldMode = rd.IsDBNull(2) ? "" : rd.GetString(2);
                }
            }
            string source = Path.GetFileName(filePath.Trim().Length > 0 ? filePath : oldSrc);
            // F149: сквозная ревизия — при смене вида шаблона (чтение/запись → логика)
            // версия продолжается, а не начинается с 1
            ver = Math.Max(ver, MaxVersion(cn, tr, name));
            ver = (version.HasValue && version.Value >= 0) ? version.Value : ver + 1;
            string stamp = string.IsNullOrWhiteSpace(savedAt)
                ? DateTime.Now.ToString("yyyy.MM.dd HH:mm")
                : savedAt!.Trim();
            // F119.8: режим шаблона сохраняется (по умолчанию у логики — Tagname)
            string mode = string.IsNullOrWhiteSpace(oldMode) ? "Tagname" : oldMode.Trim();
            DeleteByName(cn, tr, Schema.ScadaAlgoTemplatesTable, name);
            using var ins = new OleDbCommand(
                $@"INSERT INTO [{Schema.ScadaAlgoTemplatesTable}]
                   ([Name], [Body], [FilePath], [Version], [SavedAt], [Mode])
                   VALUES (?, ?, ?, ?, ?, ?)", cn, tr);
            ins.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(ins, name);
            OleDbArgs.Add(ins, body);
            OleDbArgs.Add(ins, source);
            OleDbArgs.Add(ins, ver);
            OleDbArgs.Add(ins, stamp);
            OleDbArgs.Add(ins, mode);
            ins.ExecuteNonQuery();
        }

        // ================== Удаление ==================

        /// <summary>F119: удалить шаблон по имени из всех хранилищ (логика + data).</summary>
        public int Delete(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || !Enabled) return 0;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        int removed = DeleteByName(cn, tr, Schema.ScadaAlgoTemplatesTable, n)
                                    + DeleteByName(cn, tr, Schema.ScadaDataOutTemplatesTable, n)
                                    + DeleteByName(cn, tr, Schema.ScadaDataInTemplatesTable, n);
                        DeleteVarsByName(cn, tr, n); // F119.1: маппинг объектов тоже не нужен
                        tr.Commit();
                        return removed;
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { /* исходная ошибка важнее */ }
                        throw;
                    }
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F119: удалить только логическое зеркало (SCADA_ALGO_TEMPLATES).</summary>
        public bool DeleteLogic(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || !Enabled) return false;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    return DeleteByName(cn, null, Schema.ScadaAlgoTemplatesTable, n) > 0;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private static int DeleteByName(OleDbConnection cn, OleDbTransaction? tr, string table, string name)
        {
            using var del = tr == null
                ? new OleDbCommand($"DELETE FROM [{table}] WHERE [Name] = ?", cn)
                : new OleDbCommand($"DELETE FROM [{table}] WHERE [Name] = ?", cn, tr);
            del.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(del, name);
            return del.ExecuteNonQuery();
        }

        private static void DeleteById(OleDbConnection cn, OleDbTransaction tr, string table, int id)
        {
            using var del = new OleDbCommand($"DELETE FROM [{table}] WHERE [ID] = ?", cn, tr);
            del.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(del, id);
            del.ExecuteNonQuery();
        }

        /// <summary>F119.8: сохранить режим шаблона («Адрес»/«Адрес/бит»/«Tagname») в его
        /// хранилище (логика → ALGO, чтение → DATAOUT, запись → DATAIN).</summary>
        public int SaveTemplateMode(ScadaDataOutXmlService.TemplateKind kind, string name, string mode)
        {
            string n = (name ?? "").Trim();
            string m = (mode ?? "").Trim();
            if (n.Length == 0 || m.Length == 0 || !Enabled) return 0;
            // F119.9: на уровне шаблона допустимы только «Адрес»/«Tagname» (data — только «Адрес»)
            bool isLogic = kind == ScadaDataOutXmlService.TemplateKind.Logic;
            m = isLogic
                ? (string.Equals(m, "Tagname", StringComparison.OrdinalIgnoreCase) ? "Tagname" : "Адрес")
                : "Адрес";
            string table = kind == ScadaDataOutXmlService.TemplateKind.Logic
                ? Schema.ScadaAlgoTemplatesTable
                : kind == ScadaDataOutXmlService.TemplateKind.Write
                    ? Schema.ScadaDataInTemplatesTable
                    : Schema.ScadaDataOutTemplatesTable;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $"UPDATE [{table}] SET [Mode] = ? WHERE [Name] = ?", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, m);
                    OleDbArgs.Add(cmd, n);
                    return cmd.ExecuteNonQuery();
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F119.2: есть ли шаблон с таким именем в любом хранилище (проверка по БД,
        /// а не по спискам окна — имя могло быть удалено в другом окне).</summary>
        public bool Exists(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || !Enabled) return false;
            foreach (var table in new[]
                     {
                         Schema.ScadaAlgoTemplatesTable,
                         Schema.ScadaDataOutTemplatesTable,
                         Schema.ScadaDataInTemplatesTable
                     })
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $"SELECT COUNT(*) FROM [{table}] WHERE [Name] = ?", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, n);
                    if (Convert.ToInt32(cmd.ExecuteScalar() ?? 0) > 0) return true;
                }
                catch (OleDbException)
                {
                    // таблицы может не быть (старая база) — считаем, что строки нет
                }
            }
            return false;
        }

        /// <summary>F119.1: перенести маппинг объектов шаблона в scope его вида — для путей,
        /// которые сохраняют data-шаблон «своим» SQL-методом (окно F13).</summary>
        public void RelocateVarsScope(string name, string targetScope)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || !Enabled || string.IsNullOrWhiteSpace(targetScope)) return;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        MoveVarsScope(cn, tr, n, targetScope.Trim());
                        tr.Commit();
                        return;
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { /* исходная ошибка важнее */ }
                        throw;
                    }
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F119.1: перенести маппинг объектов шаблона в scope его вида
        /// (dataout/datain/logic; scope masterobj не трогается).</summary>
        private static int MoveVarsScope(OleDbConnection cn, OleDbTransaction tr, string name, string targetScope)
        {
            using var upd = new OleDbCommand(
                $@"UPDATE [{Schema.ScadaTemplateVarsTable}] SET [Scope] = ?
                   WHERE [TemplateName] = ?
                     AND ([Scope] = '{ScopeDataOut}' OR [Scope] = '{ScopeDataIn}' OR [Scope] = '{ScopeLogic}')
                     AND [Scope] <> ?", cn, tr);
            upd.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(upd, targetScope);
            OleDbArgs.Add(upd, name);
            OleDbArgs.Add(upd, targetScope);
            return upd.ExecuteNonQuery();
        }

        /// <summary>F119.1: удалить маппинг объектов шаблона (dataout/datain/logic; masterobj не трогается).</summary>
        private static int DeleteVarsByName(OleDbConnection cn, OleDbTransaction tr, string name)
        {
            using var del = new OleDbCommand(
                $@"DELETE FROM [{Schema.ScadaTemplateVarsTable}]
                   WHERE [TemplateName] = ?
                     AND ([Scope] = '{ScopeDataOut}' OR [Scope] = '{ScopeDataIn}' OR [Scope] = '{ScopeLogic}')",
                cn, tr);
            del.CommandTimeout = DbProbe.TimeoutSeconds;
            OleDbArgs.Add(del, name);
            return del.ExecuteNonQuery();
        }

        // ================== Служебное ==================

        private static string RequireName(string? name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) throw new InvalidOperationException("F119: у шаблона пустое имя");
            return n;
        }

        private void RequireDb()
        {
            if (!Enabled) throw new InvalidOperationException("F119: база данных не задана или недоступна");
        }

        // ================== Миграция (F119) ==================

        /// <summary>F119: идемпотентная миграция — логические строки SCADA_DATAOUT/SCADA_DATAIN
        /// переносятся в SCADA_ALGO_TEMPLATES (с сохранением Version/SavedAt/имени файла),
        /// легаси-пути в ALGO нормализуются до имени файла, пустые Version/SavedAt
        /// заполняются. Вызывать после TableCreator.EnsureServiceTables.</summary>
        public MigrationResult MigrateLogicTemplates()
        {
            if (!Enabled) return new MigrationResult();
            for (int attempt = 1; ; attempt++)
            {
                try { return MigrateOnce(); }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
                catch (OleDbException ex)
                {
                    var failed = new MigrationResult { Error = ex.Message };
                    return failed;
                }
            }
        }

        private MigrationResult MigrateOnce()
        {
            var res = new MigrationResult();
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                foreach (var table in new[] { Schema.ScadaDataOutTemplatesTable, Schema.ScadaDataInTemplatesTable })
                {
                    var rows = new List<(int Id, string Name, string Body, string FilePath, int Version, string SavedAt)>();
                    using (var sel = new OleDbCommand(
                        $"SELECT [ID], [Name], [Body], [FilePath], [Version], [SavedAt] FROM [{table}]", cn, tr))
                    {
                        sel.CommandTimeout = DbProbe.TimeoutSeconds;
                        using var rd = sel.ExecuteReader();
                        while (rd.Read())
                            rows.Add((
                                Convert.ToInt32(rd.GetValue(0)),
                                rd.IsDBNull(1) ? "" : rd.GetString(1),
                                rd.IsDBNull(2) ? "" : rd.GetString(2),
                                rd.IsDBNull(3) ? "" : rd.GetString(3),
                                rd.IsDBNull(4) ? 0 : Convert.ToInt32(rd.GetValue(4)),
                                rd.IsDBNull(5) ? "" : rd.GetString(5)));
                    }
                    foreach (var r in rows)
                    {
                        if (r.Name.Trim().Length == 0) continue;
                        if (Classify(r.Body) != ScadaDataOutXmlService.TemplateKind.Logic) continue;
                        UpsertLogicRow(cn, tr, r.Name.Trim(), r.Body, r.FilePath,
                            r.Version > 0 ? r.Version : (int?)null, r.SavedAt);
                        DeleteById(cn, tr, table, r.Id);
                        res.Moved++;
                    }
                }

                // F119.9: нормализация режимов шаблонов (шаблон — только «Адрес»/«Tagname»;
                // «Адрес/бит» остаётся только у объекта, data-шаблон не бывает Tagname).
                foreach (var sql in new[]
                         {
                             $"UPDATE [{Schema.ScadaAlgoTemplatesTable}] SET [Mode] = 'Tagname' " +
                             "WHERE [Mode] IS NULL OR [Mode] = ''",
                             $"UPDATE [{Schema.ScadaAlgoTemplatesTable}] SET [Mode] = 'Адрес' " +
                             "WHERE [Mode] IS NOT NULL AND [Mode] <> 'Tagname' AND [Mode] <> 'Адрес'",
                             $"UPDATE [{Schema.ScadaDataOutTemplatesTable}] SET [Mode] = 'Адрес' " +
                             "WHERE [Mode] IS NULL OR [Mode] <> 'Адрес'",
                             $"UPDATE [{Schema.ScadaDataInTemplatesTable}] SET [Mode] = 'Адрес' " +
                             "WHERE [Mode] IS NULL OR [Mode] <> 'Адрес'"
                         })
                {
                    using var updMode = new OleDbCommand(sql, cn, tr);
                    updMode.CommandTimeout = DbProbe.TimeoutSeconds;
                    res.ModeFixed += updMode.ExecuteNonQuery();
                }

                var algoRows = new List<(int Id, string FilePath, int Version, string SavedAt)>();
                using (var sel = new OleDbCommand(
                    $"SELECT [ID], [FilePath], [Version], [SavedAt] FROM [{Schema.ScadaAlgoTemplatesTable}]", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = sel.ExecuteReader();
                    while (rd.Read())
                        algoRows.Add((
                            Convert.ToInt32(rd.GetValue(0)),
                            rd.IsDBNull(1) ? "" : rd.GetString(1),
                            rd.IsDBNull(2) ? 0 : Convert.ToInt32(rd.GetValue(2)),
                            rd.IsDBNull(3) ? "" : rd.GetString(3)));
                }
                string now = DateTime.Now.ToString("yyyy.MM.dd HH:mm");
                foreach (var r in algoRows)
                {
                    string norm = Path.GetFileName(r.FilePath ?? "");
                    bool needPath = !string.Equals(norm, r.FilePath ?? "", StringComparison.Ordinal);
                    bool needMeta = r.Version <= 0 || string.IsNullOrWhiteSpace(r.SavedAt);
                    if (!needPath && !needMeta) continue;
                    using var upd = new OleDbCommand(
                        $@"UPDATE [{Schema.ScadaAlgoTemplatesTable}]
                           SET [FilePath] = ?, [Version] = ?, [SavedAt] = ? WHERE [ID] = ?", cn, tr);
                    upd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(upd, norm);
                    OleDbArgs.Add(upd, r.Version > 0 ? r.Version : 1);
                    OleDbArgs.Add(upd, string.IsNullOrWhiteSpace(r.SavedAt) ? now : r.SavedAt);
                    OleDbArgs.Add(upd, r.Id);
                    upd.ExecuteNonQuery();
                    if (needPath) res.Normalized++;
                    if (needMeta) res.Stamped++;
                }

                // F119.1: маппинг объектов логики — отдельный scope «logic»
                // (легаси-строки dataout/datain логических шаблонов переносятся).
                var logicNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var sel = new OleDbCommand(
                    $"SELECT [Name] FROM [{Schema.ScadaAlgoTemplatesTable}]", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = sel.ExecuteReader();
                    while (rd.Read())
                        if (!rd.IsDBNull(0)) logicNames.Add(rd.GetString(0).Trim());
                }
                var varRows = new List<(int Id, string Scope, string Name)>();
                using (var sel = new OleDbCommand(
                    $"SELECT [ID], [Scope], [TemplateName] FROM [{Schema.ScadaTemplateVarsTable}]", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = sel.ExecuteReader();
                    while (rd.Read())
                        varRows.Add((
                            Convert.ToInt32(rd.GetValue(0)),
                            rd.IsDBNull(1) ? "" : rd.GetString(1),
                            rd.IsDBNull(2) ? "" : rd.GetString(2)));
                }
                foreach (var v in varRows)
                {
                    string scope = (v.Scope ?? "").Trim();
                    if (scope != ScopeDataOut && scope != ScopeDataIn) continue;
                    if (!logicNames.Contains((v.Name ?? "").Trim())) continue;
                    using var upd = new OleDbCommand(
                        $"UPDATE [{Schema.ScadaTemplateVarsTable}] SET [Scope] = ? WHERE [ID] = ?", cn, tr);
                    upd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(upd, ScopeLogic);
                    OleDbArgs.Add(upd, v.Id);
                    upd.ExecuteNonQuery();
                    res.ScopeMoved++;
                }

                tr.Commit();
                return res;
            }
            catch
            {
                try { tr.Rollback(); } catch { /* не мешаем исходной ошибке */ }
                throw;
            }
        }
    }
}
