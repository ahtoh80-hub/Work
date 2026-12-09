using System;
using System.Data.OleDb;
using System.IO;
using IO_PJT.Data;

namespace IO_PJT.Services
{
    /// <summary>
    /// F141: служебная таблица настроек приложения APP_SETTINGS (ключ → значение) — выбор
    /// пользователя сохраняется между запусками и едет вместе с базой. Сейчас используется для
    /// набора полей, участвующих в аудите импорта (ключи AuditFields:{профиль}).
    /// </summary>
    public sealed class AppSettingsService
    {
        private readonly string _dbPath;

        public AppSettingsService(string dbPath)
        {
            _dbPath = dbPath;
        }

        /// <summary>F141: ключ настройки «поля аудита» профиля импорта (IO_LIST / MODBUS_MAP).</summary>
        public static string AuditFieldsKey(string profile) =>
            Schema.AuditFieldsSettingPrefix + (profile ?? "").Trim();

        /// <summary>Гарантия таблицы настроек (идемпотентно; база может быть ещё не создана).</summary>
        public void EnsureTable()
        {
            if (!File.Exists(_dbPath)) return;
            var creator = new TableCreator(_dbPath);
            if (creator.TableExists(Schema.AppSettingsTable)) return;
            creator.ExecuteSql(Schema.CreateAppSettingsTable);
            try { creator.ExecuteSql(Schema.CreateAppSettingsIndex); }
            catch (Exception) { /* индекс мог быть создан параллельно — не критично */ }
        }

        /// <summary>Значение настройки; null — настройки нет (поведение по умолчанию).</summary>
        public string? Get(string name)
        {
            if (!File.Exists(_dbPath)) return null;
            EnsureTable();
            using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
            cn.Open();
            using var cmd = new OleDbCommand(
                $"SELECT [SettingValue] FROM [{Schema.AppSettingsTable}] WHERE [Name] = ?", cn);
            cmd.Parameters.AddWithValue("?", name);
            object? v = cmd.ExecuteScalar();
            return v == null || v == DBNull.Value ? null : v.ToString();
        }

        /// <summary>Записать настройку (upsert по имени). value = null — сохранить пустое значение
        /// (например «сняты все галочки» отличается от «настройки нет»).</summary>
        public void Set(string name, string? value)
        {
            if (!File.Exists(_dbPath)) return;
            EnsureTable();
            int updated = Execute(
                $"UPDATE [{Schema.AppSettingsTable}] SET [SettingValue] = ?, [UpdatedBy] = ?, [UpdatedAt] = ? WHERE [Name] = ?",
                value, AuditService.CurrentUser, DateTime.Now, name);
            if (updated > 0) return;
            Execute($"INSERT INTO [{Schema.AppSettingsTable}] ([Name], [SettingValue], [UpdatedBy], [UpdatedAt]) VALUES (?, ?, ?, ?)",
                name, value, AuditService.CurrentUser, DateTime.Now);
        }

        /// <summary>Удалить настройку (возврат к поведению по умолчанию).</summary>
        public void Remove(string name)
        {
            if (!File.Exists(_dbPath)) return;
            EnsureTable();
            Execute($"DELETE FROM [{Schema.AppSettingsTable}] WHERE [Name] = ?", name);
        }

        private int Execute(string sql, params object?[] args)
        {
            using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(_dbPath));
            cn.Open();
            using var cmd = new OleDbCommand(sql, cn);
            foreach (var a in args) OleDbArgs.Add(cmd, a);
            return cmd.ExecuteNonQuery();
        }
    }
}
