#nullable enable annotations
namespace Snippet;
public class Logger
{
    internal string prefix;
    public Logger(string prefix)
    {
        this.prefix = prefix;
    }
    public string Format(string message)
    {
        string t1 = this.prefix;
        string t2 = message;
        return ((("[" + t1) + "] ") + t2);
    }
}

#nullable enable annotations
namespace Snippet;
public class LoggerFactory
{
    public static string GetPrefix(Logger logger)
    {
        return logger.prefix;
    }
}
