using System.Collections.Generic;
using Lib;

namespace Bridge;

public static class Gateway
{
    public static string Describe(Widget widget)
    {
        return "bridge:" + widget.Name;
    }

    public static List<int> Mark(List<int> marks)
    {
        marks.Add(99);
        return marks;
    }

    public static string Score(Widget widget)
    {
        List<int> owned = widget.Marks;
        List<int> counted = Widget.Counted(owned);
        return $"{ReferenceEquals(owned, counted)} {string.Join(",", owned)}";
    }
}
