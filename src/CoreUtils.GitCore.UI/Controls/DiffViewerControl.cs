using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace CoreUtils.GitCore.UI.Controls;

/// <summary>Lightweight virtual diff renderer that draws only rows intersecting its viewport.</summary>
public sealed class DiffViewerControl : Control
{
    static DiffViewerControl()
    {
        AffectsRender<DiffViewerControl>(DocumentProperty, VerticalOffsetProperty);
    }

    /// <summary>Defines the document displayed by the control.</summary>
    public static readonly StyledProperty<DiffDocument?> DocumentProperty =
        AvaloniaProperty.Register<DiffViewerControl, DiffDocument?>(nameof(Document));

    /// <summary>Defines the vertical viewport offset.</summary>
    public static readonly StyledProperty<double> VerticalOffsetProperty =
        AvaloniaProperty.Register<DiffViewerControl, double>(nameof(VerticalOffset));

    /// <summary>Gets or sets the indexed diff document.</summary>
    public DiffDocument? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>Gets or sets the viewport offset in pixels.</summary>
    public double VerticalOffset
    {
        get => GetValue(VerticalOffsetProperty);
        set => SetValue(VerticalOffsetProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var document = Document;
        if (document is null || Bounds.Height <= 0)
        {
            return;
        }

        var firstRow = Math.Max(0, (int)(VerticalOffset / document.RowHeight));
        var visibleRows = Math.Min(document.Rows.Count - firstRow, (int)Math.Ceiling(Bounds.Height / document.RowHeight) + 2);
        for (var rowIndex = firstRow; rowIndex < firstRow + visibleRows; rowIndex++)
        {
            var row = document.Rows[rowIndex];
            var y = (rowIndex * document.RowHeight) - VerticalOffset;
            var brush = row.Kind switch
            {
                DiffRowKind.Added => Brushes.DarkGreen,
                DiffRowKind.Deleted => Brushes.DarkRed,
                _ => Brushes.Transparent,
            };
            context.FillRectangle(brush, new Rect(0, y, Bounds.Width, document.RowHeight));
            var lineNumbers = $"{row.OldLine?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,6} {row.NewLine?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,6} ";
            var text = new FormattedText(lineNumbers + row.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 12, Brushes.White);
            context.DrawText(text, new Point(12, y + 2));
        }
    }
}

/// <summary>An indexed diff document designed for chunk-backed loading.</summary>
public sealed record DiffDocument(IReadOnlyList<DiffRow> Rows, double RowHeight = 20);

/// <summary>One renderable diff row.</summary>
public sealed record DiffRow(int? OldLine, int? NewLine, string Text, DiffRowKind Kind);

/// <summary>Visual type of a diff row.</summary>
public enum DiffRowKind
{
    /// <summary>Unchanged context.</summary>
    Context,
    /// <summary>Added content.</summary>
    Added,
    /// <summary>Removed content.</summary>
    Deleted,
    /// <summary>Header or hunk metadata.</summary>
    Header,
}
