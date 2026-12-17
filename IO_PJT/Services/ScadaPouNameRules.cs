using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IO_PJT.Services
{
    /// <summary>F155: данные для шаблона имени POU (<c>OnePOU/@NAME</c>) — марки строк,
    /// объединённых в один POU, шаблон/тип библиотеки, контроллер и номера.</summary>
    public sealed class ScadaPouNameContext
    {
        /// <summary>Имя шаблона библиотеки (TEMPLATE/@Name), токен <c>{Шаблон}</c>.</summary>
        public string Template { get; set; } = "";

        /// <summary>Имя типа-владельца шаблона, токен <c>{Тип}</c>.</summary>
        public string OwnerTypeName { get; set; } = "";

        /// <summary>Контроллер строки (поле «КОНТРОЛЛЕР»), токен <c>{Контроллер}</c>.</summary>
        public string Controller { get; set; } = "";

        /// <summary>Марки экземпляров POU в порядке строк перечня.</summary>
        public IReadOnlyList<string> Markas { get; set; } = Array.Empty<string>();

        /// <summary>Номер POU в группе «контроллер × шаблон» (с 1), токен <c>{№}</c>.</summary>
        public int PouNumber { get; set; } = 1;

        /// <summary>Номер файла в группе (с 1), токен <c>{Файл}</c>.</summary>
        public int FileNumber { get; set; } = 1;
    }

    /// <summary>F155: шаблон имени POU — токены в фигурных скобках, регистр и пробелы внутри
    /// скобок не важны: <c>{Марка}_{Шаблон}</c> → <c>МАРКА_DVG0033</c>, <c>{Марки}</c> —
    /// все марки POU через «+», <c>{Марка2}</c> — марка второго экземпляра. Неизвестный токен
    /// остаётся в имени как есть и попадает в предупреждения (видно, что подстановка не выполнена).</summary>
    public static class ScadaPouNameRules
    {
        /// <summary>Марка первого экземпляра (поведение F154, если шаблон имени не задан).</summary>
        public const string MarkaToken = "{Марка}";

        /// <summary>Токены шаблона имени POU (подсказка в окне).</summary>
        public const string TokensHint =
            "{Марка} {Марки} {Марка1}…{МаркаN} {Шаблон} {Тип} {Контроллер} {Кол} {№} {Файл}";

        /// <summary>Токен целиком: <c>{…}</c> без вложенных скобок.</summary>
        private static readonly Regex TokenRe = new(
            @"\{(?<key>[^{}]*)\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Нумерованный токен марки: <c>{Марка2}</c>.</summary>
        private static readonly Regex NumberedMarkaRe = new(
            @"^МАРКА\s*(?<n>\d+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Подставить значения в шаблон имени; пустой/неизвестный шаблон — марка первого
        /// экземпляра. <paramref name="warnings"/> получает сообщения о неизвестных токенах.</summary>
        public static string Render(string? template, ScadaPouNameContext? context, ICollection<string>? warnings = null)
        {
            var ctx = context ?? new ScadaPouNameContext();
            string text = (template ?? "").Trim();
            if (text.Length == 0) return FirstMarka(ctx);
            var unknown = new List<string>();
            string result = TokenRe.Replace(text, m =>
            {
                string key = m.Groups["key"].Value;
                string? value = Resolve(key, ctx);
                if (value != null) return value;
                string token = "{" + key.Trim() + "}";
                if (!unknown.Contains(token, StringComparer.OrdinalIgnoreCase)) unknown.Add(token);
                return m.Value;
            });
            if (warnings != null)
                foreach (string token in unknown)
                    warnings.Add($"неизвестный токен {token} в шаблоне имени POU — оставлен как есть");
            return result.Trim();
        }

        /// <summary>Значение токена; <c>null</c> — токен неизвестен (остаётся в имени).</summary>
        private static string? Resolve(string rawKey, ScadaPouNameContext ctx)
        {
            string key = (rawKey ?? "").Trim().ToUpperInvariant();
            switch (key)
            {
                case "МАРКА":
                case "MARKA":
                    return FirstMarka(ctx);
                case "МАРКИ":
                case "MARKAS":
                    return string.Join("+", ctx.Markas.Where(m => !string.IsNullOrWhiteSpace(m)));
                case "ШАБЛОН":
                case "TEMPLATE":
                    return ctx.Template ?? "";
                case "ТИП":
                case "TYPE":
                    return ctx.OwnerTypeName ?? "";
                case "КОНТРОЛЛЕР":
                case "CONTROLLER":
                    return ctx.Controller ?? "";
                case "КОЛ":
                case "КОЛВО":
                case "COUNT":
                    return ctx.Markas.Count.ToString(CultureInfo.InvariantCulture);
                case "№":
                case "НОМЕР":
                case "N":
                case "NUM":
                    return ctx.PouNumber.ToString(CultureInfo.InvariantCulture);
                case "ФАЙЛ":
                case "FILE":
                    return ctx.FileNumber.ToString(CultureInfo.InvariantCulture);
            }
            var m = NumberedMarkaRe.Match(key);
            if (m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int n) && n > 0)
                return ctx.Markas.Count >= n ? (ctx.Markas[n - 1] ?? "") : "";
            return null;
        }

        /// <summary>Марка первого экземпляра (пустая — пустая строка: имя подставит вызывающий).</summary>
        private static string FirstMarka(ScadaPouNameContext ctx) =>
            ctx.Markas.Count > 0 ? (ctx.Markas[0] ?? "").Trim() : "";
    }
}
