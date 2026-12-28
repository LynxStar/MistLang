#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class SharedReferenceDemo
{
    public static void Main()
    {
        Counter c1 = new Counter(10);
        Counter c2 = c1;
        c2.Increment();
        string t3 = c1.Describe();
        string t5 = c2.Describe();
        Console.WriteLine(((("c1=" + t3) + ", c2=") + t5));
    }
}

#nullable enable annotations
namespace Snippet;
public class Counter
{
    public int Value;
    public Counter(int value)
    {
        this.Value = value;
    }
    public void Increment()
    {
        int t2 = (this.Value + 1);
        this.Value = t2;
    }
    public string Describe()
    {
        return (("Counter(" + MistText.Format(this.Value)) + ")");
    }
}
