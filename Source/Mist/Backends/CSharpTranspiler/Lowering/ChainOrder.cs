namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Hands out what one item leads to before anything found earlier, and of those the largest first. An endless chain then
/// reaches its limit without the siblings of its steps being followed, even where only one of them grows and the others
/// lead through every order of the same arguments.
/// </summary>
internal sealed class ChainOrder<T>
{
    private readonly Stack<T> pending = new();

    private readonly List<(T Item, int Size)> found = [];

    public bool Any => pending.Count + found.Count > 0;

    public void Add(T item, int size)
    {
        found.Add((item, size));
    }

    public T Next()
    {
        foreach(var (item, _) in Enumerable.Reverse(found).OrderBy(entry => entry.Size))
        {
            pending.Push(item);
        }

        found.Clear();
        return pending.Pop();
    }
}