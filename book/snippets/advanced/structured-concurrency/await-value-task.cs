using global::Standard;

namespace Snippet;

public class Program
{
    public static async global::System.Threading.Tasks.Task Main()
    {
        global::System.Threading.Tasks.ValueTask<int> task = new global::System.Threading.Tasks.ValueTask<int>(global::System.Threading.Tasks.Task.Run(() =>
        {
            return 42;
        }
));
        global::System.Console.WriteLine((await task).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
