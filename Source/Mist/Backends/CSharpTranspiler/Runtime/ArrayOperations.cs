namespace Mist.Backends.CSharpTranspiler.Runtime;

internal static class ArrayOperations
{
    public static int? Index(int position)
    {
        return position < 0 ? null : position;
    }

    public static int? IndexOf<T>(T[] array, T value)
    {
        return Index(Array.IndexOf(array, value));
    }

    public static bool Contains<T>(T[] array, T value)
    {
        return IndexOf(array, value).HasValue;
    }

    public static void Sort<T>(T[] array, IComparer<T> comparer)
    {
        Array.Sort(array, comparer);
    }

    public static TResult Find<T, TResult>(T[] array, Func<T, bool> predicate, Func<T, TResult> present, TResult absent)
    {
        foreach(var value in array)
        {
            if(predicate(value))
            {
                return present(value);
            }
        }

        return absent;
    }

    public static bool Any<T>(T[] array)
    {
        return array.Length > 0;
    }

    public static bool Any<T>(T[] array, Func<T, bool> predicate)
    {
        foreach(var value in array)
        {
            if(predicate(value))
            {
                return true;
            }
        }

        return false;
    }
}