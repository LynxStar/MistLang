using global::Standard;

namespace Snippet;

public class Counter
{
    private int Value;

    public Counter(int value)
    {
        this.Value = default(int);
        this.Value = value;
    }

    public void Increment()
    {
        this.Value = this.Value + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Counter({this.Value})");
    }
}

public class Label
{
    public string Text;

    public Label(string text)
    {
        this.Text = "";
        this.Text = text;
    }
}

public class OwnershipInferenceDemo
{
    public static void Main()
    {
        global::Snippet.Counter counter = new global::Snippet.Counter(0);
        counter.Increment();
        {
            global::Snippet.Counter view = counter;
            global::System.Console.WriteLine($"view={view.Describe()}");
        }
        {
            global::Snippet.Counter editor = counter;
            editor.Increment();
        }
        global::System.Console.WriteLine($"after editor={counter.Describe()}");
        global::Snippet.Counter last = counter;
        last.Increment();
        global::System.Console.WriteLine($"last={last.Describe()}");
        global::Snippet.Label first = new global::Snippet.Label("draft");
        global::Snippet.Label second = first;
        second.Text = "final";
        global::System.Console.WriteLine($"first={first.Text}, second={second.Text}");
    }

    public OwnershipInferenceDemo()
    {
    }

    public static OwnershipInferenceDemo __CreateDefault()
    {
        return new OwnershipInferenceDemo();
    }
}
