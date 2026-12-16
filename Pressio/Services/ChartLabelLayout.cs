using System;
using System.Collections.Generic;
using Avalonia;
using Pressio.Models;

namespace Pressio.Services;

public static class ChartLabelLayout
{
    public const int Width = 500;
    public const int Height = 150;
    private const int Gap = 8;

    public static IReadOnlyList<ChartPointLabel> Build(IReadOnlyList<BloodPressureMeasurement> readings,
        IReadOnlyList<Point> systolic, IReadOnlyList<Point> diastolic, bool mobile)
    {
        int width = mobile ? 104 : 80;
        // Tenta a maior amostra uniforme que cabe nas duas faixas, incluindo as extremidades.
        int capacity = 2 * ((Width + Gap) / (width + Gap));
        for (int count = Math.Min(capacity, readings.Count); count > 0; count--)
        {
            var labels = new List<ChartPointLabel>(count);
            for (int slot = 0; slot < count; slot++)
            {
                int i = count == 1 ? 0 : (int)Math.Round(slot * (readings.Count - 1d) / (count - 1));
                bool above = slot % 2 == 0;
                var point = above ? systolic[i] : diastolic[i];
                int left = Math.Clamp((int)Math.Round(point.X) - width / 2, 2, Width - width - 2);
                // O ajuste nas bordas pode aproximar dois rótulos da mesma faixa.
                if (slot >= 2 && left < labels[slot - 2].X + width + Gap) break;

                int top = above ? 0 : Height - 24;
                var start = new Point(left + width / 2, above ? 24 : top);
                labels.Add(new ChartPointLabel(readings[i].DisplayValue, left, top, width,
                    mobile ? 18 : 14, start, point));
            }
            if (labels.Count == count) return labels;
        }
        return Array.Empty<ChartPointLabel>();
    }
}
