using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main()
    {
        global::System.Func<int, int> increment = (int x) => x + 1;
        global::System.Func<int> answer = () => 42;
        global::System.Action<int> print = (int x) => global::System.Console.WriteLine(x.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Action done = () => global::System.Console.WriteLine("done");
        print(increment(1));
        print(answer());
        done();
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
