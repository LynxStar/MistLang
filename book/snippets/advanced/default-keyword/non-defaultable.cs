using global::Standard;

namespace Snippet;

public class DatabaseConnection
{
    public string ConnectionString;
    public int Timeout;

    public DatabaseConnection(string connStr, int timeout)
    {
        this.ConnectionString = "";
        this.Timeout = default(int);
        this.ConnectionString = connStr;
        this.Timeout = timeout;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.DatabaseConnection db = new global::Snippet.DatabaseConnection("Server=localhost", 30);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"conn={db.ConnectionString} timeout={db.Timeout}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
