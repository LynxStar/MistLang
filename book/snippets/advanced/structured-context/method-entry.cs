using global::Standard;

namespace Snippet;

public interface IReader
{
    string Read()
    {
        var s = (string)global::MistContext.Peek<string>();
        return s;
    }
}

public class Reader : global::Snippet.IReader
{
    public Reader()
    {
    }

    public static Reader __CreateDefault()
    {
        return new Reader();
    }

    public string Read()
    {
        var s = (string)global::MistContext.Peek<string>();
        return s;
    }
}

public class Program
{
    public static void Main()
    {
        {
            var __e1 = 7;
            global::MistContext.Push<int>(__e1);
            try
            {
                {
                    var __e2 = "context";
                    global::MistContext.Push<string>(__e2);
                    try
                    {
                        global::System.Console.WriteLine(global::Snippet.StringExtensions_methodentry_0.Describe("x"));
                        global::Snippet.Reader reader = new global::Snippet.Reader();
                        global::Snippet.IReader view = reader;
                        global::System.Console.WriteLine(view.Read());
                        global::System.Console.WriteLine(reader.Read());
                    }
                    finally
                    {
                        global::MistContext.Pop<string>();
                    }
                }
            }
            finally
            {
                global::MistContext.Pop<int>();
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

public static class StringExtensions_methodentry_0
{
    public static string Describe(this string self)
    {
        var n = (int)global::MistContext.Peek<int>();
        return global::System.FormattableString.Invariant($"{self}:{n}");
    }
}
