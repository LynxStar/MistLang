#nullable enable annotations
namespace Snippet;
internal class StoreExample
{
    public static string Describe()
    {
        return new KeyValueStore_Of_String_And_Int32("age", 30).Describe();
    }
}

#nullable enable annotations
namespace Snippet;
public class KeyValueStore_Of_String_And_Int32
{
    private string key;
    private int value;
    public KeyValueStore_Of_String_And_Int32(string key, int value)
    {
        this.key = key;
        this.value = value;
    }
    public string Describe()
    {
        string t1 = this.key;
        string t3 = MistText.Format(this.value);
        return ((t1 + " => ") + t3);
    }
}
