#nullable enable annotations
namespace Snippet;
public class ReadonlyBlockDemo
{
    public int Value;
    public ReadonlyBlockDemo(int value)
    {
        this.Value = value;
    }
    public string SafeRead()
    {
        string result = "";
        {
            int v = this.Value;
            result = ("SafeRead=" + MistText.Format(v));
        }
        return result;
    }
    public string MixedMethod()
    {
        int before = this.Value;
        int t2 = (this.Value + 1);
        this.Value = t2;
        int after = 0;
        after = this.Value;
        string t4 = MistText.Format(before);
        string t5 = MistText.Format(after);
        return ((("before=" + t4) + ", after=") + t5);
    }
}
