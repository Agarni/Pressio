using Avalonia;

namespace Pressio.Models;

public sealed record TimeSlotInfo(string Label, int Count, string AverageText);

public sealed record ContextCountInfo(string Label, int Count);

public sealed record ChartPointLabel(string Text, int X, int Y, int Width, double FontSize,
    Point GuideStart, Point GuideEnd)
{
    public Thickness Offset => new(X, Y, 0, 0);
}

// Ponto do gráfico colorido pela classificação (faixa) da leitura.
public sealed record ChartPointMarker(Point Center, double Size, PressureCategory Category)
{
    public Thickness Offset => new(Center.X - Size / 2, Center.Y - Size / 2, 0, 0);
}

public sealed record ExportFileRequest(string FileName, string Extension, string Kind, string? StartDirectory);
