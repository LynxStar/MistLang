using global::Standard;

namespace Snippet;

internal class RefOnly<T>
    where T : class
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T Item;

    public RefOnly(T item)
    {
        this.Item = item;
    }

    public string Show()
    {
        return $"RefOnly: {(global::MistInvariant.Text(this.Item))}";
    }
}
