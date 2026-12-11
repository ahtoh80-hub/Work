using System;

namespace IO_PJT.Services
{
    /// <summary>F152: навигация по холсту предпросмотра POU — «рука» (панорамирование левой
    /// кнопкой мыши) и масштаб колесом мыши. Чистая арифметика без WPF, чтобы поведение
    /// проверялось смоук-тестом (само перетаскивание — событийное, в окне).</summary>
    public static class PouPreviewNavigation
    {
        /// <summary>F152: порог начала перетаскивания (px) — щелчок без движения холст не сдвигает.</summary>
        public const double DragThreshold = 3;

        /// <summary>F152: минимальный/максимальный шаг масштаба в списке окна:
        /// 0 — «Fit», 1 — 50 %, 2 — 75 %, 3 — 100 %, 4 — 150 %, 5 — 200 %.</summary>
        public const int MaxZoomStep = 5;

        /// <summary>F152: перетаскивание началось — мышь ушла от точки нажатия больше порога.</summary>
        public static bool IsDragStarted(double dx, double dy) =>
            Math.Abs(dx) >= DragThreshold || Math.Abs(dy) >= DragThreshold;

        /// <summary>F152: новое смещение прокрутки при перетаскивании: холст «держится» за точку
        /// нажатия (сдвиг мыши вправо двигает содержимое вправо).</summary>
        public static double PanOffset(double startOffset, double startPoint, double currentPoint) =>
            startOffset - (currentPoint - startPoint);

        /// <summary>F152: координата содержимого под курсором (не зависит от масштаба) —
        /// offset прокрутки + позиция курсора во вьюпорте, делённые на масштаб.</summary>
        public static double ContentCoordinate(double offset, double pointerInViewport, double scale) =>
            Math.Abs(scale) < 1e-9 ? offset + pointerInViewport : (offset + pointerInViewport) / scale;

        /// <summary>F152: смещение прокрутки после смены масштаба так, чтобы точка содержимого
        /// осталась под курсором (зум «в курсор»).</summary>
        public static double ZoomAnchorOffset(double contentCoordinate, double pointerInViewport,
            double newScale) => contentCoordinate * newScale - pointerInViewport;

        /// <summary>F152: шаг масштаба после колеса мыши: вверх (+1), вниз (−1), границы
        /// 50…200 % (шаг «Fit» не используется — иначе зум не менялся бы). Из «Fit» колесо вверх
        /// даёт 50 %, а колесо вниз ничего не меняет: «Fit» — уже минимальный масштаб, иначе
        /// прокрутка колесом вниз неожиданно увеличивала бы изображение.</summary>
        public static int ZoomStepAfterWheel(int current, int delta, int max = MaxZoomStep)
        {
            if (current <= 0)
            {
                if (delta < 0) return 0;
                return max >= 1 ? 1 : max;
            }
            int step = current + (delta > 0 ? 1 : -1);
            if (step < 1) step = 1;
            if (step > max) step = max;
            return step;
        }

        /// <summary>F152: масштаб по шагу списка (1…5): 50 %, 75 %, 100 %, 150 %, 200 %.</summary>
        public static double ScaleForStep(int step) => step switch
        {
            1 => 0.5,
            2 => 0.75,
            3 => 1.0,
            4 => 1.5,
            5 => 2.0,
            _ => 1.0
        };
    }
}
