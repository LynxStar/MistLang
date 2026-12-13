using global::Standard;

namespace Snippet;

public class KeyValueStore<K, V>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private K key;
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private V value;

    public KeyValueStore(K key, V value)
    {
        this.key = key;
        this.value = value;
    }

    public K GetKey()
    {
        return this.key;
    }

    public V GetValue()
    {
        return this.value;
    }

    public string Describe()
    {
        return $"{(global::MistInvariant.Text(this.key))} => {(global::MistInvariant.Text(this.value))}";
    }
}
