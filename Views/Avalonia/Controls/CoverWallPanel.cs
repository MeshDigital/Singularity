using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Singularity.Views.Avalonia.Controls;

/// <summary>
/// A wall of equal cards for a ListBox: as many columns as fit, every card a square cover plus a caption. Only the
/// rows on screen (and one either side) exist as controls, so a collection of thousands opens and scrolls like one of
/// twenty; Avalonia's own WrapPanel would build every card. Arrow keys move in all four directions.
/// </summary>
public sealed class CoverWallPanel : VirtualizingPanel
{
    public static readonly StyledProperty<double> MinCardWidthProperty = AvaloniaProperty.Register<CoverWallPanel, double>(nameof(MinCardWidth), 160);
    public static readonly StyledProperty<double> CaptionHeightProperty = AvaloniaProperty.Register<CoverWallPanel, double>(nameof(CaptionHeight), 56);
    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<CoverWallPanel, double>(nameof(Gap), 16);

    static CoverWallPanel() => AffectsMeasure<CoverWallPanel>(MinCardWidthProperty, CaptionHeightProperty, GapProperty);

    /// <summary>Cards are at least this wide; they share what is left of the row.</summary>
    public double MinCardWidth { get => GetValue(MinCardWidthProperty); set => SetValue(MinCardWidthProperty, value); }

    /// <summary>Room under the square cover for the title and artist.</summary>
    public double CaptionHeight { get => GetValue(CaptionHeightProperty); set => SetValue(CaptionHeightProperty, value); }

    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private readonly SortedDictionary<int, Control> _realized = new();
    private readonly Dictionary<Control, object?> _recycleKeys = new();
    private readonly Dictionary<object, Stack<Control>> _pool = new();
    private Rect _viewport;
    private (int First, int Last) _shown = (0, -1);
    private int _columns = 1;
    private double _cardWidth = 160;

    public CoverWallPanel() => EffectiveViewportChanged += OnViewportChanged;

    public int Columns => _columns;

    private double RowHeight => _cardWidth + CaptionHeight + Gap;

    private Rect CardAt(int index) =>
        new(index % _columns * (_cardWidth + Gap), index / _columns * RowHeight, _cardWidth, _cardWidth + CaptionHeight);

    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        _viewport = e.EffectiveViewport;
        if (Range() != _shown) InvalidateMeasure();
    }

    /// <summary>The cards that should exist: the rows in view and one either side.</summary>
    private (int First, int Last) Range()
    {
        if (Items.Count == 0) return (0, -1);
        double top = Math.Max(0, _viewport.Top);
        double bottom = _viewport.Height > 0 ? _viewport.Bottom : top + 900; // not shown yet: about a screenful
        int first = Math.Max(0, (int)(top / RowHeight) - 1) * _columns;
        int last = ((int)(Math.Max(0, bottom) / RowHeight) + 2) * _columns - 1;
        return (Math.Min(first, Items.Count - 1), Math.Min(last, Items.Count - 1));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinCardWidth;
        _columns = Math.Max(1, (int)((width + Gap) / (MinCardWidth + Gap)));
        _cardWidth = Math.Max(1, (width - Gap * (_columns - 1)) / _columns);

        _shown = Range();
        foreach (var (index, card) in _realized.ToList())
            // The card with the keyboard stays, wherever the wall is scrolled: without it the arrow keys would have
            // nothing to move from.
            if ((index < _shown.First || index > _shown.Last) && !card.IsKeyboardFocusWithin) Recycle(index);

        var size = new Size(_cardWidth, _cardWidth + CaptionHeight);
        for (int i = _shown.First; i <= _shown.Last; i++) Realize(i);
        foreach (var card in _realized.Values) card.Measure(size);

        int rows = (Items.Count + _columns - 1) / _columns;
        return new Size(width, Math.Max(0, rows * RowHeight - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, card) in _realized) card.Arrange(CardAt(index));
        return finalSize;
    }

    private Control Realize(int index)
    {
        if (_realized.TryGetValue(index, out var existing)) return existing;
        var generator = ItemContainerGenerator!;
        var item = Items[index];
        Control card;
        if (!generator.NeedsContainer(item, index, out var key))
        {
            card = (Control)item!;
            key = null;
            AddInternalChild(card);
        }
        else if (key is not null && _pool.TryGetValue(key, out var spare) && spare.Count > 0)
        {
            card = spare.Pop();
            card.IsVisible = true;
        }
        else
        {
            card = generator.CreateContainer(item, index, key);
            AddInternalChild(card);
        }
        generator.PrepareItemContainer(card, item, index);
        generator.ItemContainerPrepared(card, item, index);
        _recycleKeys[card] = key;
        return _realized[index] = card;
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var card)) return;
        _recycleKeys.Remove(card, out var key);
        if (key is null)
        {
            RemoveInternalChild(card);
            return;
        }
        ItemContainerGenerator!.ClearItemContainer(card);
        card.IsVisible = false;
        if (!_pool.TryGetValue(key, out var spare)) _pool[key] = spare = new();
        spare.Push(card);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        // Songs added after everything on screen leave those cards as they are; any other change starts afresh.
        bool after = e.Action == NotifyCollectionChangedAction.Add && (_realized.Count == 0 || e.NewStartingIndex > _realized.Keys.Last());
        if (!after)
            foreach (var index in _realized.Keys.ToList()) Recycle(index);
        InvalidateMeasure();
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        if (Items.Count == 0) return null;
        int at = from is Control c ? IndexFromContainer(c) : -1;
        int to = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => Items.Count - 1,
            _ when at < 0 => 0,
            NavigationDirection.Left or NavigationDirection.Previous => at - 1,
            NavigationDirection.Right or NavigationDirection.Next => at + 1,
            NavigationDirection.Up => at - _columns,
            // Down from the last full row lands on the last card, not nowhere.
            NavigationDirection.Down => at + _columns >= Items.Count && at / _columns < (Items.Count - 1) / _columns ? Items.Count - 1 : at + _columns,
            _ => at,
        };
        return to < 0 || to >= Items.Count ? null : ScrollIntoView(to);
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count) return null;
        if (this.FindAncestorOfType<ScrollViewer>() is { } scroll && scroll.Viewport.Height > 0)
        {
            var card = CardAt(index);
            // Where the wall starts in what is scrolled (the list's padding).
            double origin = (this.TranslatePoint(default, scroll)?.Y ?? 0) + scroll.Offset.Y;
            double top = card.Top + origin - Gap, bottom = card.Bottom + origin + Gap;
            double y = scroll.Offset.Y;
            if (top < y) y = top;
            else if (bottom > y + scroll.Viewport.Height) y = bottom - scroll.Viewport.Height;
            if (Math.Abs(y - scroll.Offset.Y) > 0.5) scroll.Offset = scroll.Offset.WithY(Math.Max(0, y));
        }
        bool isNew = !_realized.ContainsKey(index);
        var control = Realize(index);
        if (isNew)
        {
            control.Measure(new Size(_cardWidth, _cardWidth + CaptionHeight));
            control.Arrange(CardAt(index));
            InvalidateMeasure();
        }
        return control;
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, card) in _realized)
            if (ReferenceEquals(card, container)) return index;
        return -1;
    }

    protected override IEnumerable<Control>? GetRealizedContainers() => _realized.Values.ToList();
}
