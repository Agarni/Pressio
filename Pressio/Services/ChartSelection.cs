using System;
using System.Collections.Generic;
using Avalonia;
using Pressio.Models;

namespace Pressio.Services;

public static class ChartSelection
{
    public static int FindNearest(Point tap, IReadOnlyList<ChartReading> readings,
        IReadOnlyList<ChartPointLabel> labels)
    {
        // Nas faixas de texto o rótulo pode estar deslocado em relação ao ponto.
        foreach (var label in labels)
        {
            if (new Rect(label.X, label.Y, label.Width, 24).Contains(tap))
            {
                tap = label.GuideEnd;
                break;
            }
        }

        // Coordenadas do gráfico (500 × 150), antes da escala aplicada pelo Viewbox.
        const double radius = 34;
        double best = radius * radius;
        int index = -1;
        for (int i = 0; i < readings.Count; i++)
        {
            var reading = readings[i];
            double distance = Math.Min(((Vector)(reading.Systolic - tap)).SquaredLength,
                                       ((Vector)(reading.Diastolic - tap)).SquaredLength);
            if (distance > best) continue;
            best = distance;
            index = i;
        }
        return index;
    }
}
