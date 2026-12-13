using global::Standard;

namespace Snippet;

public sealed class Config
{
    private string key;
    private string value;

    public Config(string key, string value)
    {
        this.key = "";
        this.value = "";
        this.key = key;
        this.value = value;
    }

    public string GetKey()
    {
        return this.key;
    }

    public string GetValue()
    {
        return this.value;
    }
}
