namespace Mist.Common.Source;

internal readonly struct SourceCoordinate
{
    public int Line { get; }
    public int Column { get; }

    public SourceCoordinate(int line, int column)
    {
        Line = line;
        Column = column;
    }
}

internal readonly struct SourceCoordinateSpan
{
    public SourceCoordinate Start { get; }
    public SourceCoordinate End { get; }

    public SourceCoordinateSpan(SourceCoordinate start, SourceCoordinate end)
    {
        Start = start;
        End = end;
    }
}

internal static class SourceCoordinates
{
    public static int[] Index(string text)
    {
        var starts = new List<int>();
        starts.Add(0);
        for(var i = 0; i < text.Length; i++)
        {
            if(text[i] == '\r')
            {
                if(i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                starts.Add(i + 1);
            }
            else if(text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts.ToArray();
    }

    public static SourceCoordinateSpan? Project(int[] starts, int start, int end)
    {
        if(start < 0 || end < 0)
        {
            return null;
        }

        return new SourceCoordinateSpan(At(starts, start), At(starts, end));
    }

    private static SourceCoordinate At(int[] starts, int offset)
    {
        var lineStart = 0;
        var lo = 1;
        var hi = starts.Length - 1;
        while(lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            if(starts[mid] <= offset)
            {
                lineStart = starts[mid];
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return new SourceCoordinate(lo, offset - lineStart + 1);
    }
}