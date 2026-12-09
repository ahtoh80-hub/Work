using System;
using System.Windows;
using IO_PJT.Services;

namespace IO_PJT.Views
{
    /// <summary>F129: единая точка подготовки тела шаблона перед импортом/сохранением.
    /// Ошибки XML больше не глотаются: при недопустимых символах показывается окно
    /// (<see cref="TemplateXmlIssueWindow"/>) с кодом, позицией, атрибутом и примером —
    /// пользователь отменяет импорт/сохранение или заменяет символы на escape (0x08 → \b).
    /// Неразбираемое тело в БД не пишется (шлюз — <see cref="XmlTextGuard.EnsureSavable"/>).</summary>
    public static class TemplateXmlUi
    {
        /// <summary>Проверить тело и при необходимости спросить про замену символов.
        /// false — пользователь отменил (импорт/сохранение не выполняется).
        /// <paramref name="note"/> — что было заменено (для статуса/журнала).</summary>
        public static bool ConfirmOrFix(string subject, ref string body, out string note)
        {
            note = "";
            if (string.IsNullOrWhiteSpace(body)) return true;

            var report = XmlTextGuard.Validate(body);
            if (report.HasIssues)
            {
                // без WPF-приложения (смоук-тесты) диалог не показываем — считаем отказом
                if (Application.Current == null) return false;
                if (!TemplateXmlIssueWindow.Ask(subject, body, report, allowReplace: true))
                    return false;
                body = XmlTextGuard.ApplyEscapes(body, report);
                note = $"недопустимые символы заменены на escape: {report.IssueSummary}";
                var again = XmlTextGuard.Validate(body);
                if (again.HasIssues)
                {
                    TemplateXmlIssueWindow.ShowReport(subject, again);
                    return false;
                }
            }

            if (!XmlTextGuard.TryParse(body, out _, out var parse))
            {
                if (Application.Current != null) TemplateXmlIssueWindow.ShowReport(subject, parse);
                return false;
            }
            return true;
        }

        /// <summary>Показать отчёт о недопустимых символах/ошибке разбора (например, если запись
        /// в БД отклонил сервисный шлюз — <see cref="TemplateXmlException"/>).</summary>
        public static void ShowError(string subject, TemplateXmlException ex)
        {
            if (Application.Current != null) TemplateXmlIssueWindow.ShowReport(subject, ex.Report);
        }
    }
}
