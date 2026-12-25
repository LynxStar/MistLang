namespace Mist.Tests.InteropFixtures;

public class ClrSliceSource<T>(T value)
{
    public int Count => value is null ? 0 : 1;

    public T Slice(int start, int length)
    {
        return start == 0 && length >= 0 ? value : default!;
    }
}

public sealed class ClrStringSlice(string value) : ClrSliceSource<string>(value)
{
    public int Length => Count;
}

public sealed class ClrSliceWithoutCount<T>(T value)
{
    public T Slice(int start, int length)
    {
        return start == 0 && length >= 0 ? value : default!;
    }
}

public sealed class ClrDeclaredRangeSlice(string value) : ClrSliceSource<string>(value)
{
    public string this[Range range] => Slice(range.Start.Value, 1);
}