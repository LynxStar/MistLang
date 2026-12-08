using Standard;

namespace Snippet;

public class Program
{
    public static async System.Threading.Tasks.Task Main()
    {
        System.Threading.Tasks.ValueTask<int> task = new System.Threading.Tasks.ValueTask<int>(System.Threading.Tasks.Task.Run(() =>
        {
            return 42;
        }
));
        System.Console.WriteLine((await task).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
