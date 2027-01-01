#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnershipInferenceDemo
{
    public static void Main()
    {
        Counter counter = new Counter(0);
        counter.Increment();
        {
            Counter view = counter;
            Console.WriteLine(("view=" + view.Describe()));
        }
        {
            Counter editor = counter;
            editor.Increment();
        }
        Console.WriteLine(("after editor=" + counter.Describe()));
        Counter last = counter;
        last.Increment();
        Console.WriteLine(("last=" + last.Describe()));
        Label first = new Label("draft");
        Label second = first;
        second.Text = "final";
        string t14 = first.Text;
        string t15 = second.Text;
        Console.WriteLine(((("first=" + t14) + ", second=") + t15));
    }
}

#nullable enable annotations
namespace Snippet;
public class Counter
{
    private int Value;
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

#nullable enable annotations
namespace Snippet;
public class Label
{
    public string Text;
    public Label(string text)
    {
        this.Text = text;
    }
}
