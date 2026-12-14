using global::Standard;

namespace Snippet;

public class GenericBox<T> : global::Snippet.IGenericContainer<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public GenericBox(T item)
    {
        this.item = item;
    }

    public T GetItem()
    {
        return this.item;
    }
}
