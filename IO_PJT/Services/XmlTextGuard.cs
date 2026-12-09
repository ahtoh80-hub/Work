using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace IO_PJT.Services
{
    /// <summary>F129: недопустимый для XML 1.0 символ (или ссылка «&amp;#8;») в теле шаблона.</summary>
    public sealed class XmlCharIssue
    {
        /// <summary>Код символа (0x08 — backspace).</summary>
        public int Code { get; init; }

        /// <summary>Строка (1-based) и позиция в строке (1-based).</summary>
        public int Line { get; init; }
        public int Column { get; init; }

        /// <summary>Индекс символа в тексте (0-based) и длина находки (1 символ либо «&amp;#8;»).</summary>
        public int Index { get; init; }
        public int Length { get; init; } = 1;

        /// <summary>Атрибут, внутри значения которого найден символ (пусто — текст узла).</summary>
        public string Attribute { get; init; } = "";

        /// <summary>Фрагмент вокруг находки с маркером «⟨0x08⟩».</summary>
        public string Context { get; init; } = "";

        /// <summary>true — находка это числовая ссылка (&amp;#8;), а не сам символ.</summary>
        public bool IsCharRef { get; init; }

        /// <summary>Предлагаемая текстовая замена (0x08 → «\b»).</summary>
        public string Suggested { get; init; } = "";

        /// <summary>Как символ выглядит в отчёте: «0x08» или «&amp;#8;».</summary>
        public string CodeText => IsCharRef ? $"&#{Code};" : $"0x{Code:X2}";

        /// <summary>Мнемоника символа: «backspace», «form feed», …</summary>
        public string SymbolName => XmlTextGuard.SymbolName(Code);

        /// <summary>Строка отчёта: «0x08 (backspace) — строка 17, позиция 876, атрибут «KLPath»: …».</summary>
        public string Describe()
        {
            string pos = $"строка {Line}, позиция {Column}";
            string attr = Attribute.Length > 0 ? $", атрибут «{Attribute}»" : "";
            return $"{CodeText} ({SymbolName}) — {pos}{attr}: {Context}";
        }
    }

    /// <summary>F129: результат проверки текста шаблона — находки, примечания (кодировка),
    /// структурная ошибка XML. Ошибки не «глотаются»: отчёт показывается в окне, пишется
    /// в журнал и попадает в статус.</summary>
    public sealed class XmlTextReport
    {
        /// <summary>Недопустимые для XML символы (по порядку появления в тексте).</summary>
        public List<XmlCharIssue> Issues { get; } = new();

        /// <summary>Информационные примечания (например, смешанная кодировка файла).</summary>
        public List<string> Notes { get; } = new();

        /// <summary>Ошибка разбора XML (пусто — структура разобрана).</summary>
        public string Error { get; set; } = "";

        public bool HasIssues => Issues.Count > 0;

        /// <summary>true — ни находок, ни структурной ошибки.</summary>
        public bool Ok => !HasIssues && Error.Length == 0;

        /// <summary>Короткая сводка находок (для статуса/журнала).</summary>
        public string IssueSummary
        {
            get
            {
                if (!HasIssues) return "";
                var variants = Issues.Select(i => i.CodeText).Distinct(StringComparer.Ordinal).ToList();
                var first = Issues[0];
                string where = first.Attribute.Length > 0
                    ? $"строка {first.Line}, атрибут «{first.Attribute}»"
                    : $"строка {first.Line}, позиция {first.Column}";
                return $"недопустимых для XML символов: {Issues.Count} " +
                       $"({string.Join(", ", variants)}; {where})";
            }
        }

        /// <summary>Ошибка/сводка одной строкой.</summary>
        public string Message =>
            Error.Length > 0
                ? (HasIssues ? Error + "; " + IssueSummary : Error)
                : IssueSummary;

        /// <summary>Полный многострочный отчёт (для окна и буфера обмена).</summary>
        public string Describe(string subject = "")
        {
            var sb = new StringBuilder();
            if (subject.Length > 0) sb.AppendLine(subject + ":");
            foreach (var n in Notes) sb.AppendLine("• " + n);
            if (HasIssues)
            {
                sb.AppendLine($"• {IssueSummary}:");
                int no = 0;
                foreach (var i in Issues)
                    sb.AppendLine($"   {++no}) {i.Describe()}");
            }
            if (Error.Length > 0) sb.AppendLine("• XML не разбирается: " + Error);
            sb.AppendLine("• Русские буквы в XML допустимы (U+0400–U+04FF), запрещены только");
            sb.AppendLine("  управляющие символы 0x00–0x1F (кроме Tab/LF/CR), 0xFFFE/0xFFFF и одиночные");
            sb.AppendLine("  суррогаты; ссылка «&#8;» тоже недопустима. Такие символы можно заменить");
            sb.Append("  текстовыми escape (0x08 → \\b) — смысл текста сохраняется.");
            return sb.ToString();
        }
    }

    /// <summary>F129: шаблон содержит недопустимые символы XML или не разбирается —
    /// запись в БД запрещена (показывается окно с описанием и примером).</summary>
    public sealed class TemplateXmlException : InvalidOperationException
    {
        public XmlTextReport Report { get; }
        public string Subject { get; }

        public TemplateXmlException(string subject, XmlTextReport report)
            : base($"{subject}: {report.Message}")
        {
            Subject = subject;
            Report = report;
        }
    }
    /// <summary>F129: чтение/проверка XML-шаблонов без молчаливых отказов.
    /// (1) Декодирование файла: BOM → UTF-8/UTF-16, иначе строгий UTF-8, а при «одиноких»
    /// байтах 0xC0–0xFF — побайтовое чтение как Windows-1251 (экспорт SCADA может смешивать
    /// кодировки: русский текст в UTF-8 + cp1251 в LibName). (2) Проверка символов XML 1.0:
    /// 0x00–0x08, 0x0B, 0x0C, 0x0E–0x1F, 0xFFFE/0xFFFF, одиночные суррогаты и ссылки «&amp;#8;» —
    /// находки с кодом, строкой/позицией, атрибутом и примером. (3) Разбор — с той же
    /// диагностикой; недопустимые символы заменяются текстовыми escape (0x08 → «\b»),
    /// кириллица при проверке и замене не затрагивается.</summary>
    public static class XmlTextGuard
    {
        /// <summary>Символы, недопустимые в XML 1.0 (Tab 0x09, LF 0x0A, CR 0x0D разрешены).</summary>
        public const string InvalidCharRanges = "0x00–0x08, 0x0B, 0x0C, 0x0E–0x1F, 0xFFFE, 0xFFFF";

        private static readonly Regex RefRe =
            new(@"&#(?:[0-9]+|[xX][0-9A-Fa-f]+);", RegexOptions.Compiled);

        // ===== Декодирование =====

        /// <summary>Прочитать XML-файл: кодировка по BOM/UTF-8, при смешанных байтах —
        /// побайтовый fallback Windows-1251; примечание о кодировке кладётся в отчёт.</summary>
        public static string ReadTextFile(string path, out XmlTextReport report) =>
            Decode(File.ReadAllBytes(path), out report);

        /// <summary>Декодировать байты файла (BOM/UTF-8/смешанная cp1251).</summary>
        public static string Decode(byte[] bytes, out XmlTextReport report)
        {
            report = new XmlTextReport();
            if (bytes == null || bytes.Length == 0) return "";
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return DecodeUtf8(bytes, 3, bytes.Length - 3, report, "UTF-8 (BOM)");
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                report.Notes.Add("кодировка файла: UTF-16 LE (BOM)");
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                report.Notes.Add("кодировка файла: UTF-16 BE (BOM)");
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }
            return DecodeUtf8(bytes, 0, bytes.Length, report, "UTF-8");
        }

        /// <summary>Строгий UTF-8; если в файле есть байты другой кодировки (экспорт SCADA
        /// смешивает UTF-8 и cp1251) — побайтовый разбор, русский текст не теряется.</summary>
        private static string DecodeUtf8(byte[] b, int offset, int count, XmlTextReport report, string label)
        {
            var slice = new byte[count];
            Buffer.BlockCopy(b, offset, slice, 0, count);
            try
            {
                string text = new UTF8Encoding(false, true).GetString(slice);
                report.Notes.Add("кодировка файла: " + label);
                return text;
            }
            catch (DecoderFallbackException)
            {
                int cp = CountNonUtf8Bytes(slice);
                report.Notes.Add($"кодировка файла: {label} + Windows-1251 (смешанная; {cp} байт " +
                                 "прочитаны как cp1251 — русский текст сохранён)");
                return DecodeMixed(slice);
            }
        }

        /// <summary>Побайтовое декодирование: корректные UTF-8-последовательности — как UTF-8,
        /// «одинокие» байты 0xC0–0xFF — как Windows-1251 (русские буквы не теряются).</summary>
        private static string DecodeMixed(byte[] b)
        {
            var sb = new StringBuilder(b.Length);
            int i = 0;
            while (i < b.Length)
            {
                int len = Utf8SequenceLength(b, i);
                if (len > 0)
                {
                    sb.Append(Encoding.UTF8.GetString(b, i, len));
                    i += len;
                }
                else
                {
                    sb.Append(Cp1251Char(b[i]));
                    i++;
                }
            }
            return sb.ToString();
        }

        private static int CountNonUtf8Bytes(byte[] b)
        {
            int n = 0;
            for (int i = 0; i < b.Length;)
            {
                int len = Utf8SequenceLength(b, i);
                if (len > 0) i += len;
                else { if (b[i] >= 0x80) n++; i++; }
            }
            return n;
        }

        /// <summary>Длина корректной UTF-8-последовательности с позиции i (0 — байт не UTF-8).</summary>
        private static int Utf8SequenceLength(byte[] b, int i)
        {
            byte c = b[i];
            if (c < 0x80) return 1;
            if (c < 0xC2) return 0;                                   // продолжение/overlong lead
            if (c <= 0xDF) return Cont(b, i, 1) ? 2 : 0;
            if (c <= 0xEF)
            {
                if (!Cont(b, i, 2)) return 0;
                if (c == 0xE0 && b[i + 1] < 0xA0) return 0;            // overlong
                if (c == 0xED && b[i + 1] >= 0xA0) return 0;           // суррогат
                return 3;
            }
            if (c <= 0xF4)
            {
                if (!Cont(b, i, 3)) return 0;
                if (c == 0xF0 && b[i + 1] < 0x90) return 0;            // overlong
                if (c == 0xF4 && b[i + 1] >= 0x90) return 0;           // > U+10FFFF
                return 4;
            }
            return 0;
        }

        private static bool Cont(byte[] b, int i, int n)
        {
            if (i + n >= b.Length) return false;
            for (int k = 1; k <= n; k++)
                if ((b[i + k] & 0xC0) != 0x80) return false;
            return true;
        }

        /// <summary>Windows-1251: 0xC0–0xFF — кириллица U+0410–U+044F, 0x80–0xBF — таблица.</summary>
        private static char Cp1251Char(byte b)
        {
            if (b >= 0xC0) return (char)(0x0410 + (b - 0xC0));
            if (b < 0x80) return (char)b;
            return Cp1251High[b - 0x80];
        }

        private static readonly string Cp1251High =
            "\u0402\u0403\u201A\u0453\u201E\u2026\u2020\u2021\u20AC\u2030\u0409\u2039\u040A\u040C\u040B\u040F" +
            "\u0452\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u0098\u2122\u0459\u203A\u045A\u045C\u045B\u045F" +
            "\u00A0\u040E\u045E\u0408\u00A4\u0490\u00A6\u00A7\u0401\u00A9\u0404\u00AB\u00AC\u00AD\u00AE\u0407" +
            "\u00B0\u00B1\u0406\u0456\u0491\u00B5\u00B6\u00B7\u0451\u2116\u0454\u00BB\u0458\u0405\u0455\u0457";

        // ===== Проверка символов =====

        /// <summary>Найти символы, недопустимые в XML 1.0 (и ссылки «&amp;#8;»), с позицией,
        /// атрибутом и примером. Структура документа здесь не проверяется (см. TryParse).</summary>
        public static XmlTextReport Validate(string? text)
        {
            var report = new XmlTextReport();
            if (string.IsNullOrEmpty(text)) return report;
            string s = text!;
            int line = 1, col = 1;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                // числовая ссылка на недопустимый символ: &#8; / &#x08;
                if (c == '&' && i + 2 < s.Length && s[i + 1] == '#')
                {
                    var m = RefRe.Match(s, i);
                    if (m.Success && m.Index == i)
                    {
                        int refCode = RefValue(m.Value);
                        if (refCode >= 0 && !IsXmlChar(refCode))
                        {
                            report.Issues.Add(MakeIssue(refCode, s, i, m.Length, line, col, true));
                            for (int k = 0; k < m.Length; k++) Advance(s[i + k], ref line, ref col);
                            i += m.Length - 1;
                            continue;
                        }
                    }
                }
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    Advance(c, ref line, ref col);
                    Advance(s[i + 1], ref line, ref col);
                    i++;
                    continue;
                }
                if (char.IsSurrogate(c) || !IsXmlChar(c))
                    report.Issues.Add(MakeIssue(c, s, i, 1, line, col, false));
                Advance(c, ref line, ref col);
            }
            return report;
        }

        /// <summary>true — символ входит в Char XML 1.0.</summary>
        public static bool IsXmlChar(int c) =>
            c == 0x9 || c == 0xA || c == 0xD ||
            (c >= 0x20 && c <= 0xD7FF) ||
            (c >= 0xE000 && c <= 0xFFFD) ||
            (c >= 0x10000 && c <= 0x10FFFF);

        /// <summary>Значение числовой ссылки (&#N; / &#xN;); -1 — не разобрана.</summary>
        private static int RefValue(string reference)
        {
            string body = reference.Substring(2, reference.Length - 3);
            bool hex = body.Length > 0 && (body[0] == 'x' || body[0] == 'X');
            if (hex) body = body.Substring(1);
            if (body.Length == 0) return -1;
            return int.TryParse(body, hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int v) ? v : -1;
        }

        private static XmlCharIssue MakeIssue(int code, string text, int index, int length,
            int line, int col, bool isRef) => new()
        {
            Code = code, Index = index, Length = length, Line = line, Column = col,
            IsCharRef = isRef,
            Attribute = AttributeAt(text, index),
            Context = ContextAt(text, index, length),
            Suggested = EscapeOf(code)
        };

        /// <summary>Фрагмент ±40 символов с маркером «⟨0x08⟩» на месте находки.</summary>
        private static string ContextAt(string text, int index, int length)
        {
            const int radius = 40;
            int len = Math.Max(1, length);
            int from = Math.Max(0, index - radius);
            int to = Math.Min(text.Length, index + len + radius);
            string before = Clean(text.Substring(from, index - from));
            string after = Clean(text.Substring(Math.Min(text.Length, index + len),
                Math.Max(0, to - (index + len))));
            string marker = length > 1
                ? $"⟨{text.Substring(index, Math.Min(length, text.Length - index))}⟩"
                : $"⟨0x{(int)text[index]:X2}⟩";
            return (from > 0 ? "…" : "") + before + marker + after + (to < text.Length ? "…" : "");
        }

        private static string Clean(string s) =>
            s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

        /// <summary>Имя атрибута, в значении которого находится позиция (пусто — текст узла).</summary>
        private static string AttributeAt(string text, int index)
        {
            int at = Math.Max(0, index - 1);
            int tagStart = text.LastIndexOf('<', at);
            int tagEnd = text.LastIndexOf('>', at);
            if (tagStart < 0 || tagStart < tagEnd) return "";
            int quote = text.LastIndexOf('"', at);
            if (quote <= tagStart) return "";
            int eq = quote - 1;
            while (eq > tagStart && char.IsWhiteSpace(text[eq])) eq--;
            if (eq <= tagStart || text[eq] != '=') return "";
            int nameEnd = eq - 1;
            while (nameEnd > tagStart && char.IsWhiteSpace(text[nameEnd])) nameEnd--;
            int nameStart = nameEnd;
            while (nameStart > tagStart && (char.IsLetterOrDigit(text[nameStart]) ||
                   text[nameStart] == '_' || text[nameStart] == ':' ||
                   text[nameStart] == '.' || text[nameStart] == '-'))
                nameStart--;
            int len = nameEnd - nameStart;
            return len > 0 ? text.Substring(nameStart + 1, len) : "";
        }

        private static void Advance(char c, ref int line, ref int col)
        {
            if (c == '\n') { line++; col = 1; }
            else col++;
        }

        // ===== Замена недопустимых символов =====

        /// <summary>Текстовая замена недопустимого символа: 0x08 → «\b», 0x0C → «\f»,
        /// 0x0B → «\v», 0x00 → «\0», 0x1B → «\e», прочие → «\xNN»/«\uNNNN».</summary>
        public static string EscapeOf(int code) => code switch
        {
            0x00 => "\\0",
            0x07 => "\\a",
            0x08 => "\\b",
            0x0B => "\\v",
            0x0C => "\\f",
            0x1B => "\\e",
            <= 0xFF => "\\x" + code.ToString("X2", CultureInfo.InvariantCulture),
            _ => "\\u" + code.ToString("X4", CultureInfo.InvariantCulture)
        };

        /// <summary>Мнемоника символа для отчёта.</summary>
        public static string SymbolName(int code) => code switch
        {
            0x00 => "NUL",
            0x07 => "BEL (bell)",
            0x08 => "backspace (BS)",
            0x0B => "vertical tab",
            0x0C => "form feed",
            0x1B => "escape (ESC)",
            <= 0x1F => "управляющий символ",
            0xFFFE => "noncharacter",
            0xFFFF => "noncharacter",
            _ => "недопустимый символ"
        };

        /// <summary>Заменить найденные недопустимые символы на escape (0x08 → «\b»);
        /// кириллица и остальной текст не меняются.</summary>
        public static string ApplyEscapes(string text, XmlTextReport report)
        {
            if (string.IsNullOrEmpty(text) || report == null || report.Issues.Count == 0) return text;
            var sb = new StringBuilder(text.Length + report.Issues.Count * 2);
            int pos = 0;
            foreach (var issue in report.Issues.OrderBy(i => i.Index))
            {
                if (issue.Index < pos) continue;
                sb.Append(text, pos, issue.Index - pos);
                sb.Append(issue.Suggested);
                pos = issue.Index + Math.Max(1, issue.Length);
            }
            if (pos < text.Length) sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }

        // ===== Разбор =====

        /// <summary>Разобрать XML с диагностикой: недопустимые символы заменяются escape
        /// (с примечанием в отчёте), структурная ошибка возвращается текстом с примером строки.</summary>
        public static bool TryParse(string? text, out XDocument? doc, out XmlTextReport report)
        {
            report = new XmlTextReport();
            doc = null;
            if (string.IsNullOrWhiteSpace(text)) { report.Error = "шаблон пуст"; return false; }
            var check = Validate(text);
            report.Issues.AddRange(check.Issues);
            string body = text!;
            if (check.HasIssues)
            {
                body = ApplyEscapes(body, check);
                report.Notes.Add($"недопустимые символы заменены при разборе: {check.IssueSummary}");
            }
            try
            {
                doc = XDocument.Parse(body);
                return true;
            }
            catch (Exception ex)
            {
                report.Error = DescribeParseError(ex, body);
                return false;
            }
        }

        /// <summary>Текст ошибки XmlException + фрагмент строки, где она возникла.</summary>
        private static string DescribeParseError(Exception ex, string body)
        {
            string msg = ex.Message;
            if (ex is XmlException xe && xe.LineNumber > 0)
            {
                var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                if (xe.LineNumber <= lines.Length)
                {
                    string line = lines[xe.LineNumber - 1].Trim();
                    if (line.Length > 160) line = line.Substring(0, 160) + "…";
                    if (line.Length > 0) msg += $" [строка {xe.LineNumber}: {line}]";
                }
            }
            return msg;
        }

        /// <summary>Разобрать тело шаблона (из БД/редактора): находки и ошибка — в отчёте,
        /// недопустимые символы заменяются escape, чтобы структура всё равно читалась.</summary>
        public static bool TryLoad(string? body, out XDocument? doc, out XmlTextReport report) =>
            TryParse(body, out doc, out report);

        // ===== Шлюз записи в БД =====

        /// <summary>Проверить тело перед записью в БД: недопустимые символы или неразбираемый
        /// XML → <see cref="TemplateXmlException"/> (запись НЕ выполняется). Пустое тело
        /// разрешено — пользователь может очистить шаблон.</summary>
        public static void EnsureSavable(string? body, string subject)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            var chars = Validate(body);
            if (chars.HasIssues) throw new TemplateXmlException(subject, chars);
            if (!TryParse(body, out _, out var parse)) throw new TemplateXmlException(subject, parse);
        }

        /// <summary>Проверка без исключения (для UI-подсказок).</summary>
        public static bool IsSavable(string? body, out XmlTextReport report)
        {
            if (string.IsNullOrWhiteSpace(body)) { report = new XmlTextReport(); return true; }
            report = Validate(body);
            if (report.HasIssues) return false;
            if (TryParse(body, out _, out var parse)) return true;
            report.Error = parse.Error;
            return false;
        }
    }
}

