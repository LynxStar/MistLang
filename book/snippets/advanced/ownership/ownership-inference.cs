using Standard;

namespace Snippet;

public class Counter : Standard.IClonable<Snippet.Counter>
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
        return System.FormattableString.Invariant($"Counter({this.Value})");
    }

    public Snippet.Counter Clone()
    {
        var copy = (Snippet.Counter)MemberwiseClone();
        return copy;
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
    public static void Run()
    {
        Snippet.Counter counter = new Snippet.Counter(0);
        counter.Increment();
        {
            Snippet.Counter view = counter;
            System.Console.WriteLine($"view={view.Describe()}");
        }
        {
            Snippet.Counter editor = counter;
            editor.Increment();
        }
        System.Console.WriteLine($"after editor={counter.Describe()}");
        Snippet.Counter last = counter;
        last.Increment();
        System.Console.WriteLine($"last={last.Describe()}");
        Snippet.Label first = new Snippet.Label("draft");
        Snippet.Label second = first;
        second.Text = "final";
        System.Console.WriteLine($"first={first.Text}, second={second.Text}");
    }

    public OwnershipInferenceDemo()
    {
    }

    public static OwnershipInferenceDemo __CreateDefault()
    {
        return new OwnershipInferenceDemo();
    }
}
