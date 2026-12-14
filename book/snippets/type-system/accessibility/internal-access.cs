using global::Standard;

namespace Snippet;

public class Logger
{
    internal string prefix;

    public Logger(string prefix)
    {
        this.prefix = "";
        this.prefix = prefix;
    }

    public string Format(string message)
    {
        return $"[{this.prefix}] {message}";
    }
}

public class LoggerFactory
{
    public static string GetPrefix(global::Snippet.Logger logger)
    {
        return logger.prefix;
    }

    public LoggerFactory()
    {
    }

    public static LoggerFactory __CreateDefault()
    {
        return new LoggerFactory();
    }
}
