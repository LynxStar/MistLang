#nullable enable annotations
namespace Snippet;
public class Printer
{
    private string _prefix;
    public Printer(string prefix)
    {
        this._prefix = prefix;
    }
    public string Format(int value)
    {
        string t1 = this._prefix;
        string t2 = MistText.Format(value);
        return ((t1 + " int=") + t2);
    }
    public string Format(bool value)
    {
        string t1 = this._prefix;
        string t2 = MistText.Format(value);
        return ((t1 + " bool=") + t2);
    }
    public string Format(double value)
    {
        string t1 = this._prefix;
        string t2 = MistText.Format(value);
        return ((t1 + " double=") + t2);
    }
    public string Format(string value)
    {
        string t1 = this._prefix;
        string t2 = value;
        return ((t1 + " string=") + t2);
    }
}
