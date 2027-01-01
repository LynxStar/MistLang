#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        DatabaseConnection db = new DatabaseConnection("Server=localhost", 30);
        string t1 = db.ConnectionString;
        string t3 = MistText.Format(db.Timeout);
        Console.WriteLine(((("conn=" + t1) + " timeout=") + t3));
    }
}

#nullable enable annotations
namespace Snippet;
public class DatabaseConnection
{
    public string ConnectionString;
    public int Timeout;
    public DatabaseConnection(string connStr, int timeout)
    {
        this.ConnectionString = connStr;
        this.Timeout = timeout;
    }
}
