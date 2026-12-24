using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Text;

namespace IO_PJT.Services
{
    /// <summary>F164: поле типа ISA (как в описании библиотеки TACSfbl).</summary>
    public sealed class ScadaIsaFieldDef
    {
        public string Name { get; set; } = "";
        public string Direction { get; set; } = "";
        public string Type { get; set; } = "";
        public string ShortName { get; set; } = "";

        /// <summary>Сколько скалярных позиций занимает поле в INITIALVALUE (структура T_out — 2).</summary>
        public int SlotCount { get; set; } = 1;

        /// <summary>Поле — структура (запись значения не поддерживается).</summary>
        public bool IsStruct => SlotCount > 1;
    }

    /// <summary>F164: описание типа ISA-блока (AD3_v2, ADR_v3, …): поля в порядке
    /// упакованного INITIALVALUE и развёрнутые скалярные позиции.</summary>
    public sealed class ScadaIsaTypeDef
    {
        public string Name { get; set; } = "";
        public List<ScadaIsaFieldDef> Fields { get; } = new();

        /// <summary>Скалярные позиции в порядке INITIALVALUE (структура разворачивается).</summary>
        public List<(string Name, string Type)> Slots { get; } = new();

        public int SlotCount => Slots.Count;

        /// <summary>Индекс скалярной позиции поля; null — поля нет или поле-структура.</summary>
        public int? IndexOf(string fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName)) return null;
            int idx = 0;
            foreach (var f in Fields)
            {
                if (string.Equals(f.Name, fieldName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return f.SlotCount == 1 ? idx : null;
                idx += f.SlotCount;
            }
            return null;
        }

        /// <summary>Тип скалярной позиции (для проверки/формата значения).</summary>
        public string? SlotType(int index) =>
            index >= 0 && index < Slots.Count ? Slots[index].Type : null;

        /// <summary>Имя скалярной позиции (для превью и отчёта).</summary>
        public string? SlotName(int index) =>
            index >= 0 && index < Slots.Count ? Slots[index].Name : null;
    }

    /// <summary>F164: каталог типов ISA «имя типа → поля в порядке INITIALVALUE». Источники:
    /// (1) файл библиотеки <c>TACSfbl_all_*.txt</c> (разбор <c>[structure]</c>/<c>[field]</c> и
    /// <c>[functionBlock]</c>/<c>[pOUParam]</c>), (2) встроенный сид AD3_v2 (35 полей) и ADR_v3
    /// (24 поля, структура T_out = 2 позиции) — работа без поставки SCADA, (3) кэш в таблице
    /// SCADA_ISA_TYPES (переживает перезапуск, чистится при повторном импорте файла).</summary>
    public sealed class ScadaIsaTypeCatalog
    {
        private static readonly HashSet<string> ScalarTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "BOOL", "SINT", "DINT", "INT", "USINT", "UINT", "UDINT", "WORD", "DWORD", "BYTE",
            "REAL", "LREAL", "TIME", "DATE", "STRING"
        };

        private readonly Dictionary<string, ScadaIsaTypeDef> _types = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<(string Name, string Type)>> _structs =
            new(StringComparer.OrdinalIgnoreCase);

        static ScadaIsaTypeCatalog()
        {
            try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }
            catch { /* провайдер уже зарегистрирован */ }
        }

        /// <summary>Все типы каталога.</summary>
        public IEnumerable<ScadaIsaTypeDef> Types => _types.Values;

        public int Count => _types.Count;

        /// <summary>Описание типа по имени (как в TYPENAME: AD3_V2); null/пусто — false.</summary>
        public bool TryGet(string? typeName, out ScadaIsaTypeDef def)
        {
            string n = (typeName ?? "").Trim();
            def = null!;
            return n.Length > 0 && _types.TryGetValue(n, out def!);
        }

        /// <summary>Добавить описание структуры (разворачивается в несколько позиций).</summary>
        public void AddStruct(string name, IEnumerable<(string Name, string Type)> fields)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            _structs[name.Trim()] = fields.Select(f => (f.Name.Trim(), f.Type.Trim())).ToList();
        }

        /// <summary>Добавить тип блока (порядок полей = порядок INITIALVALUE).</summary>
        public void AddType(string name,
            IEnumerable<(string Name, string Direction, string Type, string ShortName)> fields)
        {
            string typeName = (name ?? "").Trim();
            if (typeName.Length == 0) return;
            var def = new ScadaIsaTypeDef { Name = typeName };
            foreach (var f in fields)
            {
                var fd = new ScadaIsaFieldDef
                {
                    Name = (f.Name ?? "").Trim(),
                    Direction = (f.Direction ?? "").Trim(),
                    Type = (f.Type ?? "").Trim(),
                    ShortName = (f.ShortName ?? "").Trim()
                };
                fd.SlotCount = ResolveSlotCount(fd.Type);
                def.Fields.Add(fd);
            }
            ResolveSlots(def);
            _types[typeName] = def;
        }

        /// <summary>Число скалярных позиций типа (структура — сумма полей).</summary>
        public int ResolveSlotCount(string? type)
        {
            string t = (type ?? "").Trim();
            if (t.Length == 0) return 0;
            if (ScalarTypes.Contains(t)) return 1;
            if (_structs.TryGetValue(t, out var fields))
            {
                int n = 0;
                foreach (var f in fields) n += ResolveSlotCount(f.Type);
                return n;
            }
            return 1; // неизвестный простой тип — одна позиция
        }

        private void ResolveSlots(ScadaIsaTypeDef def)
        {
            def.Slots.Clear();
            foreach (var f in def.Fields)
            {
                if (f.SlotCount <= 1)
                {
                    def.Slots.Add((f.Name, f.Type));
                    continue;
                }
                if (_structs.TryGetValue(f.Type, out var inner))
                    foreach (var s in inner) def.Slots.Add((f.Name + "." + s.Name, s.Type));
                else
                    for (int i = 0; i < f.SlotCount; i++) def.Slots.Add((f.Name + "." + (i + 1), f.Type));
            }
        }

        /// <summary>Дополнить каталог типами/структурами другого каталога (импорт файла поверх сида).</summary>
        public void MergeFrom(ScadaIsaTypeCatalog other)
        {
            if (other == null) return;
            foreach (var kv in other._structs) _structs[kv.Key] = kv.Value;
            foreach (var kv in other._types) _types[kv.Key] = kv.Value;
            // типы, добавленные до структур, пересчитываем (структура могла появиться позже)
            foreach (var def in _types.Values) ResolveSlots(def);
        }

        // ==================== встроенный сид ====================

        /// <summary>Поля типа AD3_v2 (35 позиций) — порядок INITIALVALUE подтверждён на выгрузке
        /// SCADA: <c>2(0),-1000,17383,-1000.0,0.0,667.0,…</c> (PAn = 667.0).</summary>
        public static readonly (string, string, string, string)[] Ad3V2Fields =
        {
            ("Xin", "Input", "DINT", "Вх"), ("Xs", "Input", "DINT", "Ст"),
            ("Valid_down", "Input", "DINT", "Нниз"), ("Valid_up", "Input", "DINT", "Нврх"),
            ("IN0", "Input", "REAL", "ШкН"), ("An", "Input", "REAL", "Ан"),
            ("PAn", "Input", "REAL", "ПАн"), ("Pn", "Input", "REAL", "Пн"),
            ("Pv", "Input", "REAL", "Пв"), ("PAv", "Input", "REAL", "ПАв"),
            ("Av", "Input", "REAL", "Ав"), ("IN100", "Input", "REAL", "ШкВ"),
            ("Gis", "Input", "REAL", "Гис"), ("Tf", "Input", "TIME", "Тф"),
            ("Rt", "Input", "BOOL", "Кор"), ("no_sig", "Input", "BOOL", "Откл"),
            ("Komp", "Input", "REAL", "Комп"), ("Ckvit", "Input", "BOOL", "Квит"),
            ("Wsig", "Input", "USINT", "Wсиг"), ("Out", "Output", "REAL", "Вых"),
            ("Stat", "Output", "DINT", "Стат"), ("Qual", "Output", "USINT", "Qual"),
            ("In_local", "Local", "REAL", "Вых в подмене"), ("Kvit", "Local", "BOOL", "Квит"),
            ("Manual", "Local", "BOOL", "Ручн"), ("Kno_sig", "Local", "BOOL", "Кно"),
            ("Manual_out", "Local", "REAL", "Ручн.вых"), ("Zero", "Local", "DINT", "Ноль"),
            ("NStperiod", "Local", "TIME", "Vпериод"), ("NSporog", "Local", "REAL", "Vпорог"),
            ("NSvalue", "Local", "REAL", "NSvalue"), ("Value_fail", "Local", "REAL", "Value_fail"),
            ("Repair_date", "Local", "DATE", "Дата ремонта"), ("Repair", "Local", "BOOL", "Ремонт"),
            ("Settings", "Local", "USINT", "Настройки")
        };

        /// <summary>Поля типа ADR_v3 (24 позиции; Tnes1..Tnes3 — структура T_out по 2 позиции).</summary>
        public static readonly (string, string, string, string)[] AdrV3Fields =
        {
            ("X1", "Input", "REAL", "X1"), ("Z1", "Input", "BOOL", "Z1"),
            ("X2", "Input", "REAL", "X2"), ("Z2", "Input", "BOOL", "Z2"),
            ("X3", "Input", "REAL", "X3"), ("Z3", "Input", "BOOL", "Z3"),
            ("Nes", "Input", "REAL", "Неср"), ("Tnes", "Input", "TIME", "Тнес"),
            ("Ckvit", "Input", "BOOL", "Квит"), ("Out", "Output", "REAL", "Вых"),
            ("Stat", "Output", "DINT", "Стат"), ("SKvit", "Output", "BOOL", "Квит"),
            ("Kvit", "Local", "BOOL", "Квит"), ("Manual", "Local", "BOOL", "Ручн"),
            ("Manual_out", "Local", "REAL", "Ручн.вых"), ("Koff1", "Local", "BOOL", "Откл1"),
            ("Koff2", "Local", "BOOL", "Откл2"), ("Koff3", "Local", "BOOL", "Откл3"),
            ("Tnes1", "Local", "T_out", "Тнес1"), ("Tnes2", "Local", "T_out", "Тнес2"),
            ("Tnes3", "Local", "T_out", "Тнес3"), ("LAST_TIME", "Local", "TIME", "LAST_TIME"),
            ("Settings", "Local", "USINT", "Настройки"), ("out_last_valid", "Local", "REAL", "Вых")
        };

        /// <summary>Каталог без внешних файлов: AD3_v2, ADR_v3 + простые карты (REAL/BOOL/…) —
        /// их INITIALVALUE состоит из одного значения (индекс 0).</summary>
        public static ScadaIsaTypeCatalog BuiltIn()
        {
            var c = new ScadaIsaTypeCatalog();
            c.AddStruct("T_out", new[] { ("q", "BOOL"), ("et", "TIME") });
            c.AddType("REAL", new[] { ("Value", "Local", "REAL", "Значение") });
            c.AddType("BOOL", new[] { ("Value", "Local", "BOOL", "Значение") });
            c.AddType("DINT", new[] { ("Value", "Local", "DINT", "Значение") });
            c.AddType("INT", new[] { ("Value", "Local", "INT", "Значение") });
            c.AddType("TIME", new[] { ("Value", "Local", "TIME", "Значение") });
            c.AddType("USINT", new[] { ("Value", "Local", "USINT", "Значение") });
            c.AddType("UDINT", new[] { ("Value", "Local", "UDINT", "Значение") });
            c.AddType("WORD", new[] { ("Value", "Local", "WORD", "Значение") });
            c.AddType("AD3_v2", Ad3V2Fields);
            c.AddType("ADR_v3", AdrV3Fields);
            return c;
        }

        // ==================== файл TACSfbl и таблица-кэш ====================

        /// <summary>Прочитать каталог из файла описания библиотеки TACSfbl
        /// (<c>TACSfbl_all_TENIX-*.txt</c>, кодировка CP1251): структуры
        /// (<c>[structure]</c>+<c>[field]</c>) и блоки (<c>[functionBlock]</c>+<c>[pOUParam]</c>).</summary>
        public static ScadaIsaTypeCatalog LoadFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("Файл каталога типов не найден", path);
            string[] lines = File.ReadAllLines(path, Encoding.GetEncoding(1251));
            var cat = new ScadaIsaTypeCatalog();

            string mode = "";
            string blockName = "";
            var structFields = new List<(string Name, string Type)>();
            var fbFields = new List<(string Name, string Dir, string Type, string Short)>();
            string curName = "", curDir = "", curType = "", curShort = "";

            void FlushField()
            {
                if (curName.Length == 0) return;
                if (mode == "structure") structFields.Add((curName, curType));
                else if (mode == "fb") fbFields.Add((curName, curDir, curType, curShort));
                curName = ""; curDir = ""; curType = ""; curShort = "";
            }

            void FlushBlock()
            {
                FlushField();
                if (mode == "structure" && blockName.Length > 0 && structFields.Count > 0)
                    cat.AddStruct(blockName, structFields.ToArray());
                else if (mode == "fb" && blockName.Length > 0 && fbFields.Count > 0)
                    cat.AddType(blockName, fbFields.ToArray());
                blockName = ""; mode = "";
                structFields.Clear(); fbFields.Clear();
            }

            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close > 1)
                    {
                        string tag = line[1..close].Trim();
                        string arg = line[(close + 1)..].Trim();
                        if (tag.Equals("structure", StringComparison.OrdinalIgnoreCase))
                        {
                            FlushBlock(); mode = "structure"; blockName = arg;
                        }
                        else if (tag.Equals("functionBlock", StringComparison.OrdinalIgnoreCase))
                        {
                            FlushBlock(); mode = "fb"; blockName = arg;
                        }
                        else if (tag.Equals("function", StringComparison.OrdinalIgnoreCase))
                        {
                            FlushBlock(); mode = "other";
                        }
                        else if (tag.Equals("field", StringComparison.OrdinalIgnoreCase) ||
                                 tag.Equals("pOUParam", StringComparison.OrdinalIgnoreCase))
                        {
                            FlushField(); curName = arg;
                        }
                        else if (tag.Equals("end", StringComparison.OrdinalIgnoreCase))
                        {
                            FlushField();
                        }
                    }
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq].Trim();
                string val = line[(eq + 1)..].Trim();
                if (key.Equals("Type", StringComparison.OrdinalIgnoreCase)) curType = val;
                else if (key.Equals("Direction", StringComparison.OrdinalIgnoreCase)) curDir = val;
                else if (key.Equals("ShortName", StringComparison.OrdinalIgnoreCase)) curShort = val;
            }
            FlushBlock();
            return cat;
        }

        /// <summary>Строка описания типа: «Имя|поле:направление:тип:краткое;…».</summary>
        public static string SerializeType(ScadaIsaTypeDef def)
        {
            var sb = new StringBuilder(def.Name).Append('|');
            for (int i = 0; i < def.Fields.Count; i++)
            {
                var f = def.Fields[i];
                if (i > 0) sb.Append(';');
                sb.Append(f.Name).Append(':').Append(f.Direction).Append(':')
                  .Append(f.Type).Append(':').Append(f.ShortName);
            }
            return sb.ToString();
        }

        /// <summary>Разобрать строку описания типа (см. <see cref="SerializeType"/>).</summary>
        public void AddSerializedType(string? text)
        {
            string s = (text ?? "").Trim();
            int bar = s.IndexOf('|');
            if (bar <= 0) return;
            string name = s[..bar].Trim();
            var fields = new List<(string, string, string, string)>();
            foreach (var part in s[(bar + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Split(':');
                if (p.Length < 3) continue;
                fields.Add((p[0].Trim(), p[1].Trim(), p[2].Trim(), p.Length > 3 ? p[3].Trim() : ""));
            }
            if (fields.Count > 0) AddType(name, fields.ToArray());
        }

        /// <summary>Строка описания структуры: «Имя|поле:тип;…».</summary>
        public static string SerializeStruct(string name, IEnumerable<(string Name, string Type)> fields) =>
            name + "|" + string.Join(";", fields.Select(f => f.Name + ":" + f.Type));

        /// <summary>Записать каталог в SCADA_ISA_TYPES (полная замена строк: Kind S — структуры,
        /// T — типы; таблицу создаёт TableCreator.EnsureServiceTables).</summary>
        public void SaveToDb(string dbPath)
        {
            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath)) return;
            using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(dbPath));
            cn.Open();
            using (var del = new OleDbCommand("DELETE FROM [SCADA_ISA_TYPES]", cn))
            {
                del.CommandTimeout = DbProbe.TimeoutSeconds;
                del.ExecuteNonQuery();
            }
            void Insert(string kind, string name, string body)
            {
                using var cmd = new OleDbCommand(
                    "INSERT INTO [SCADA_ISA_TYPES] ([Kind], [Name], [Body]) VALUES (?, ?, ?)", cn);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                OleDbArgs.Add(cmd, kind);
                OleDbArgs.Add(cmd, name);
                OleDbArgs.Add(cmd, body);
                cmd.ExecuteNonQuery();
            }
            foreach (var kv in _structs) Insert("S", kv.Key, SerializeStruct(kv.Key, kv.Value));
            foreach (var def in _types.Values) Insert("T", def.Name, SerializeType(def));
        }

        /// <summary>Прочитать каталог из SCADA_ISA_TYPES (нет таблицы/сбой — пустой каталог).</summary>
        public static ScadaIsaTypeCatalog LoadFromDb(string dbPath)
        {
            var cat = new ScadaIsaTypeCatalog();
            try
            {
                using var cn = new OleDbConnection(DbProbe.ConnStrWithTimeout(dbPath));
                cn.Open();
                using var cmd = new OleDbCommand(
                    "SELECT [Kind], [Name], [Body] FROM [SCADA_ISA_TYPES]", cn);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                using var rd = cmd.ExecuteReader();
                var structs = new List<(string Name, string Body)>();
                var types = new List<string>();
                while (rd.Read())
                {
                    string kind = rd.IsDBNull(0) ? "" : rd.GetString(0);
                    string body = rd.IsDBNull(2) ? "" : rd.GetString(2);
                    if (kind.Equals("S", StringComparison.OrdinalIgnoreCase))
                        structs.Add((rd.IsDBNull(1) ? "" : rd.GetString(1), body));
                    else types.Add(body);
                }
                foreach (var (name, body) in structs)
                {
                    int bar = body.IndexOf('|');
                    if (bar <= 0) continue;
                    var fields = new List<(string, string)>();
                    foreach (var part in body[(bar + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var p = part.Split(':');
                        if (p.Length >= 2) fields.Add((p[0].Trim(), p[1].Trim()));
                    }
                    if (fields.Count > 0) cat.AddStruct(name, fields.ToArray());
                }
                foreach (var text in types) cat.AddSerializedType(text);
            }
            catch
            {
                // нет таблицы/база занята — работает встроенный сид
            }
            return cat;
        }

    }
}
