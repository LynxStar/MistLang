using global::Standard;

namespace Snippet;

public class Service
{
    public static string Describe()
    {
        var name = (string)global::MistContext.Peek<string>();
        var count = (int)global::MistContext.Peek<int>();
        return global::System.FormattableString.Invariant($"name={name}, count={count}");
    }

    public Service()
    {
    }

    public static Service __CreateDefault()
    {
        return new Service();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        {
            var name = "alpha";
            global::MistContext.Push<string>(name);
            try
            {
                {
                    var count = 5;
                    global::MistContext.Push<int>(count);
                    try
                    {
                        string result = global::Snippet.Service.Describe();
                        global::System.Console.WriteLine(result);
                    }
                    finally
                    {
                        global::MistContext.Pop<int>();
                    }
                }
            }
            finally
            {
                global::MistContext.Pop<string>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
