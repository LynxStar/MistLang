using global::Standard;

namespace Snippet;

public class Program
{
    public static string Required()
    {
        var s = (string)global::MistContext.Peek<string>();
        return s;
    }

    public static string? Optional()
    {
        var s = (string?)global::MistContext.Peek<global::MistContext.Optional<string>>();
        return s;
    }

    public static void Main()
    {
        {
            var __e1 = "outer";
            global::MistContext.Push<string>(__e1);
            try
            {
                string? absent = null;
                {
                    var __e2 = absent;
                    global::MistContext.Push<global::MistContext.Optional<string>>(__e2);
                    try
                    {
                        global::System.Console.WriteLine(Required());
                        global::System.Console.WriteLine(Optional() ?? "absent");
                        string? present = "inner";
                        {
                            var __e3 = present;
                            global::MistContext.Push<global::MistContext.Optional<string>>(__e3);
                            try
                            {
                                global::System.Console.WriteLine(Optional());
                            }
                            finally
                            {
                                global::MistContext.Pop<global::MistContext.Optional<string>>();
                            }
                        }
                        global::System.Console.WriteLine(Optional() ?? "absent");
                    }
                    finally
                    {
                        global::MistContext.Pop<global::MistContext.Optional<string>>();
                    }
                }
                global::System.Console.WriteLine(Required());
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
