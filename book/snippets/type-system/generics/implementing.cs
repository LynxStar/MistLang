using Standard;

namespace Snippet;

public class GenericBox<T> : IGenericContainer<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public GenericBox(T item)
    {
        MistǀReceiver<T>.Rebind(ref this.item, item);
    }

    public T GetItem()
    {
        return this.item;
    }
}

internal class BoxExample
{
    public static IGenericContainer<int> Create()
    {
        return new GenericBox<int>(42);
    }

    public BoxExample()
    {
    }

    public static BoxExample __CreateDefault()
    {
        return new BoxExample();
    }
}
