using System;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 49. F152: «рука» и зум колесом в предпросмотре POU =====

        /// <summary>F152: в окне предпросмотра POU появилась «рука» (панорамирование холста
        /// ЛЕВОЙ кнопкой мыши: CaptureMouse + ScrollToHorizontalOffset/VerticalOffset) и масштаб
        /// колесом мыши без Ctrl (с сохранением точки под курсором). Проверяются разметка,
        /// обработчики, чистая арифметика навигации (PouPreviewNavigation), отсутствие старого
        /// Ctrl-зума и версия/документация.</summary>
        private static void Test49_F152PouPreviewPan()
        {
            Log("=== Тест 49: F152 — «рука» и зум колесом мыши в предпросмотре POU ===");
            NavigationMathChecks49();
            WindowMarkupChecks49();
            WindowCodeChecks49();
            DocChecks49();
        }

        /// <summary>F152: арифметика панорамирования и зума (без WPF).</summary>
        private static void NavigationMathChecks49()
        {
            Check(!PouPreviewNavigation.IsDragStarted(1, 1) &&
                  !PouPreviewNavigation.IsDragStarted(2.9, -2.9),
                "F152: щелчок без движения (сдвиг меньше порога) не начинает перетаскивание");
            Check(PouPreviewNavigation.IsDragStarted(4, 0) &&
                  PouPreviewNavigation.IsDragStarted(0, -5),
                "F152: сдвиг больше порога (3 px) — перетаскивание началось");

            Check(Math.Abs(PouPreviewNavigation.PanOffset(100, 50, 30) - 120) < 0.001,
                "F152: мышь влево на 20 px → прокрутка вправо на 20 (холст «держится» за курсор)");
            Check(Math.Abs(PouPreviewNavigation.PanOffset(40, 50, 50) - 40) < 0.001,
                "F152: без движения мыши смещение не меняется");

            Check(Math.Abs(PouPreviewNavigation.ContentCoordinate(100, 50, 0.5) - 300) < 0.001,
                "F152: координата содержимого под курсором учитывает масштаб ((100+50)/0.5 = 300)");
            Check(Math.Abs(PouPreviewNavigation.ContentCoordinate(0, 10, 0) - 10) < 0.001,
                "F152: нулевой масштаб не даёт деления на ноль");
            Check(Math.Abs(PouPreviewNavigation.ZoomAnchorOffset(300, 50, 0.75) - 175) < 0.001,
                "F152: после смены масштаба точка под курсором остаётся на месте (300·0.75−50 = 175)");

            Check(PouPreviewNavigation.ZoomStepAfterWheel(0, 120) == 1 &&
                  PouPreviewNavigation.ZoomStepAfterWheel(3, 120) == 4 &&
                  PouPreviewNavigation.ZoomStepAfterWheel(5, 120) == 5,
                "F152: колесо вверх — шаг +1 с ограничением 200 %");
            Check(PouPreviewNavigation.ZoomStepAfterWheel(0, -120) == 0,
                "F152: из «Fit» колесо вниз не увеличивает изображение (Fit — минимум)");
            Check(PouPreviewNavigation.ZoomStepAfterWheel(3, -120) == 2 &&
                  PouPreviewNavigation.ZoomStepAfterWheel(1, -120) == 1,
                "F152: колесо вниз — шаг −1 с ограничением 50 % (Fit не выбирается)");
            Check(Math.Abs(PouPreviewNavigation.ScaleForStep(1) - 0.5) < 0.001 &&
                  Math.Abs(PouPreviewNavigation.ScaleForStep(2) - 0.75) < 0.001 &&
                  Math.Abs(PouPreviewNavigation.ScaleForStep(3) - 1.0) < 0.001 &&
                  Math.Abs(PouPreviewNavigation.ScaleForStep(4) - 1.5) < 0.001 &&
                  Math.Abs(PouPreviewNavigation.ScaleForStep(5) - 2.0) < 0.001,
                "F152: шаги списка «Масштаб» — 50/75/100/150/200 %");
        }

        /// <summary>F152: в разметке — кнопка-«рука» и подписка на события мыши у холста.</summary>
        private static void WindowMarkupChecks49()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml");
            Check(xaml.Contains("x:Name=\"HandCheck\"") && xaml.Contains("<ToggleButton"),
                "F152: в окне предпросмотра есть переключатель «Рука»");
            Check(xaml.Contains("✋ Рука") && xaml.Contains("Порты") && xaml.Contains("Масштаб"),
                "F152: «Рука» стоит в панели рядом с «Порты»/«Масштаб»");
            Check(xaml.Contains("тяните холст ЛЕВОЙ кнопкой мыши") &&
                  xaml.Contains("колесо мыши — увеличить/уменьшить масштаб"),
                "F152: подсказка «Руки» объясняет перетаскивание и зум колесом");
            Check(xaml.Contains("PreviewMouseLeftButtonDown=\"Scroller_PreviewMouseLeftButtonDown\"") &&
                  xaml.Contains("PreviewMouseMove=\"Scroller_PreviewMouseMove\"") &&
                  xaml.Contains("PreviewMouseLeftButtonUp=\"Scroller_PreviewMouseLeftButtonUp\""),
                "F152: события левой кнопки мыши подписаны у прокручиваемой области");
            Check(xaml.Contains("LostMouseCapture=\"Scroller_LostMouseCapture\"") &&
                  xaml.Contains("PreviewMouseWheel=\"Scroller_PreviewMouseWheel\""),
                "F152: потеря захвата мыши и колесо обрабатываются окном");
        }

        /// <summary>F152: в коде окна — захват мыши, прокрутка, «рука»-курсор и зум «в курсор».</summary>
        private static void WindowCodeChecks49()
        {
            string code = ReadRepoFile(@"IO_PJT\Views\TemplatePouPreviewWindow.xaml.cs");
            Check(code.Contains("Scroller.CaptureMouse()") && code.Contains("ReleaseMouseCapture()"),
                "F152: перетаскивание захватывает мышь и отпускает её по отпусканию кнопки");
            Check(code.Contains("PouPreviewNavigation.PanOffset") &&
                  code.Contains("ScrollToHorizontalOffset") &&
                  code.Contains("ScrollToVerticalOffset"),
                "F152: смещение прокрутки считается через PouPreviewNavigation.PanOffset");
            Check(code.Contains("Cursors.Hand") && code.Contains("Cursors.SizeAll") &&
                  code.Contains("HandCheck_Changed"),
                "F152: курсор-«рука» в режиме панорамирования (сжатая рука при перетаскивании)");
            Check(code.Contains("PouPreviewNavigation.ZoomStepAfterWheel") &&
                  code.Contains("PouPreviewNavigation.ZoomAnchorOffset") &&
                  code.Contains("PouPreviewNavigation.ContentCoordinate"),
                "F152: зум колесом сохраняет точку под курсором");
            Check(!code.Contains("Scroller.PreviewMouseWheel +="),
                "F152: прежний зум «только с Ctrl» из конструктора убран (обработчик в XAML)");
            Check(!code.Contains("ModifierKeys.Control"),
                "F152: для зума больше не нужно удерживать Ctrl");

            string nav = ReadRepoFile(@"IO_PJT\Services\PouPreviewNavigation.cs");
            Check(nav.Contains("PanOffset") && nav.Contains("ZoomAnchorOffset") &&
                  nav.Contains("IsDragStarted") && nav.Contains("ScaleForStep"),
                "F152: навигация вынесена в тестируемый PouPreviewNavigation");

            int usages = 0;
            foreach (string file in new[]
                     {
                         @"IO_PJT\Views\MainWindow.xaml.cs",
                         @"IO_PJT\Views\ScadaModbusBlocksWindow.xaml.cs"
                     })
            {
                string text = ReadRepoFile(file);
                int i = 0;
                while ((i = text.IndexOf("new TemplatePouPreviewWindow", i, StringComparison.Ordinal)) >= 0)
                {
                    usages++;
                    i += 10;
                }
            }
            Check(usages >= 3,
                $"F152: «рука»/зум доступны во всех предпросмотрах (открытий TemplatePouPreviewWindow: {usages})");
        }

        /// <summary>F152: версия и документация.</summary>
        private static void DocChecks49()
        {
            Check(AppInfo.Version == "1.64", $"F152: версия программы 1.64 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F152"), "F152: ТЗ дополнено пунктом F152");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F152"), "F152: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F152"),
                "F152: AI_SPEC описывает «руку» и зум колесом");
        }
    }
}
