using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace IO_PJT.Services
{
    /// <summary>F136: разобранный стиль текстового комментария POU — ключи PARAMS примитива
    /// <c>OnePrim</c>: <c>[TEXT]</c>, <c>[FONTID]</c>, <c>[USERFONT]</c>, <c>[HINT]</c>,
    /// <c>[DELTAST]</c>, <c>[LINEHEIGHT]</c> (раньше весь этот блок попадал в текст подписи).</summary>
    public sealed class PouTextStyle
    {
        /// <summary>Гарнитура по умолчанию (нет <c>[USERFONT]</c>).</summary>
        public const string DefaultFontFamily = "Arial";

        /// <summary>Размер по умолчанию, пункты (ISaGRAF по умолчанию рисует 8pt).</summary>
        public const double DefaultSizePt = 8;

        /// <summary>Пункты → пиксели WPF (96 dpi).</summary>
        public static double PtToPx(double pt) => Math.Round(pt * 96.0 / 72.0, 2);

        /// <summary>Значение <c>[TEXT]</c> — собственно подпись (без служебных ключей).</summary>
        public string Text { get; set; } = "";

        /// <summary>Значение <c>[HINT]</c> — всплывающая подсказка ISaGRAF.</summary>
        public string Hint { get; set; } = "";

        /// <summary>Гарнитура из <c>[USERFONT]</c> (2-е поле).</summary>
        public string FontFamily { get; set; } = DefaultFontFamily;

        /// <summary>Размер в пунктах (1-е поле <c>[USERFONT]</c>).</summary>
        public double FontSizePt { get; set; } = DefaultSizePt;

        /// <summary>Размер в пикселях WPF (FontSizePt × 96 / 72).</summary>
        public double FontSize { get; set; } = PtToPx(DefaultSizePt);

        /// <summary>Флаг 1 в 3-м поле <c>[USERFONT]</c> — жирный.</summary>
        public bool Bold { get; set; }

        /// <summary>Флаг 2 в 3-м поле <c>[USERFONT]</c> — курсив.</summary>
        public bool Italic { get; set; }

        /// <summary>Цвет текста <c>#AARRGGBB</c> (4-е поле — COLORREF <c>0x00BBGGRR</c>).</summary>
        public string ColorHex { get; set; } = "#FF000000";

        /// <summary><c>[LINEHEIGHT]</c> — высота строки в пикселях, 0 = авто.</summary>
        public double LineHeight { get; set; }

        /// <summary><c>[DELTAST]</c> — межсимвольный интервал ISaGRAF (в WPF не применяется, см. окно).</summary>
        public int CharSpacing { get; set; }

        /// <summary><c>[FONTID]</c> — ссылка на таблицу шрифтов проекта (0 = по умолчанию).</summary>
        public string FontId { get; set; } = "0";

        /// <summary>Был ли <c>[USERFONT]</c> (иначе действуют значения по умолчанию).</summary>
        public bool HasUserFont { get; set; }
    }

    /// <summary>F136: разбор PARAMS текстового примитива POU. Без WPF — покрывается смоуком.
    /// Формат (реальные шаблоны): <c>[TEXT]=…\n[FONTID]=0\n[USERFONT]=8;Arial;0;0;\n[HINT]=\n
    /// [DELTAST]=2\n[LINEHEIGHT]=14</c>; ключи могут отсутствовать, значение может занимать
    /// несколько строк (до следующего ключа).</summary>
    public static class PouPreviewTextStyle
    {
        /// <summary>Предел длины подписи (защита от «мусорных» PARAMS).</summary>
        public const int MaxTextLength = 2000;

        /// <summary>COLORREF ISaGRAF (<c>0x00BBGGRR</c>) → <c>#AARRGGBB</c> WPF.
        /// 0 — чёрный, 15790320 (0xF0F0F0) — светло-серый.</summary>
        public static string ColorRefToHex(int colorRef)
        {
            int c = colorRef & 0xFFFFFF;
            int r = c & 0xFF, g = (c >> 8) & 0xFF, b = (c >> 16) & 0xFF;
            return $"#FF{r:X2}{g:X2}{b:X2}";
        }

        /// <summary>Оценка ширины текста в пикселях (для области предпросмотра):
        /// средняя ширина символа ≈ 0.55 × размера шрифта.</summary>
        public static double EstimateWidth(string? text, double fontSizePx)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int max = 0;
            foreach (var line in text!.Split('\n'))
            {
                int len = line.TrimEnd('\r').Length;
                if (len > max) max = len;
            }
            return Math.Ceiling(max * Math.Max(1.0, fontSizePx) * 0.55);
        }

        /// <summary>Разобрать PARAMS примитива: подпись + настройки текста.</summary>
        public static PouTextStyle Parse(string? rawParams)
        {
            var style = new PouTextStyle();
            if (string.IsNullOrEmpty(rawParams)) return style;

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? current = null;
            var buffer = new StringBuilder();
            foreach (var rawLine in rawParams!.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (TryKey(rawLine, out string key, out string value))
                {
                    if (current != null) values[current] = buffer.ToString();
                    current = key;
                    buffer.Clear();
                    buffer.Append(value);
                }
                else if (current != null)
                {
                    // продолжение значения предыдущего ключа (многострочный [TEXT])
                    buffer.Append('\n').Append(rawLine);
                }
            }
            if (current != null) values[current] = buffer.ToString();

            if (values.TryGetValue("TEXT", out string? text))
            {
                text = text.TrimEnd();
                if (text.Length > MaxTextLength) text = text.Substring(0, MaxTextLength);
                style.Text = text;
            }
            if (values.TryGetValue("HINT", out string? hint)) style.Hint = hint.Trim();
            if (values.TryGetValue("FONTID", out string? fontId) && fontId.Trim().Length > 0)
                style.FontId = fontId.Trim();
            if (values.TryGetValue("USERFONT", out string? userFont)) ApplyUserFont(userFont, style);
            if (values.TryGetValue("DELTAST", out string? delta) &&
                int.TryParse(delta.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cs) && cs > 0)
                style.CharSpacing = cs;
            if (values.TryGetValue("LINEHEIGHT", out string? lineHeight) &&
                double.TryParse(lineHeight.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lh) &&
                lh > 0 && lh <= 500)
                style.LineHeight = Math.Round(lh, 2);
            return style;
        }

        /// <summary><c>[USERFONT]=размер;гарнитура;флаги;цвет;</c> (порядок полей ISaGRAF).</summary>
        private static void ApplyUserFont(string raw, PouTextStyle style)
        {
            if (raw.Trim().Length == 0) return;
            style.HasUserFont = true;
            string[] parts = raw.Split(';');
            if (parts.Length > 0 && TryDouble(parts[0], out double pt) && pt >= 4 && pt <= 200)
            {
                style.FontSizePt = pt;
                style.FontSize = PouTextStyle.PtToPx(pt);
            }
            if (parts.Length > 1)
            {
                string face = parts[1].Trim();
                if (face.Length > 0) style.FontFamily = face;
            }
            if (parts.Length > 2 && int.TryParse(parts[2].Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int flags))
            {
                style.Bold = (flags & 1) != 0;
                style.Italic = (flags & 2) != 0;
            }
            if (parts.Length > 3 && int.TryParse(parts[3].Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int colorRef))
                style.ColorHex = ColorRefToHex(colorRef);
        }

        /// <summary>Строка вида <c>[KEY]=значение</c> любой длины ключа; регистр ключа не важен.</summary>
        private static bool TryKey(string line, out string key, out string value)
        {
            key = ""; value = "";
            string s = line.Trim();
            if (s.Length < 4 || s[0] != '[') return false;
            int close = s.IndexOf(']');
            if (close <= 1 || close + 1 >= s.Length || s[close + 1] != '=') return false;
            for (int i = 1; i < close; i++)
                if (!char.IsLetterOrDigit(s[i]) && s[i] != '_') return false;
            key = s.Substring(1, close - 1).ToUpperInvariant();
            value = s.Substring(close + 2);
            return true;
        }

        private static bool TryDouble(string? s, out double value)
        {
            string t = (s ?? "").Trim();
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
            // некоторые проекты пишут десятичную запятую
            return double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
