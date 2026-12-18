using System;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// A recycled list that lives on one level of a tab (the Characters list or the character page): scrolling first
/// shows that level, so the sweep's end/start steps work from any level. Reading never switches.
/// </summary>
internal sealed class LevelScrollView(IListScrollView inner, Action showLevel) : IListScrollView
{
    public int Total => inner.Total;
    public int FirstVisible => inner.FirstVisible;
    public int VisibleRows => inner.VisibleRows;

    public void ScrollTo(int firstRow)
    {
        showLevel();
        inner.ScrollTo(firstRow);
    }
}
