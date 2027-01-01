#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Connection conn = new Connection("localhost", 8080);
        Console.WriteLine(conn.Describe());
    }
}

#nullable enable annotations
namespace Snippet;
public class Connection
{
    public string Host;
    public int Port;
    public Connection(string host, int port)
    {
        this.Host = host;
        this.Port = port;
    }
    public string Describe()
    {
        string t1 = this.Host;
        string t3 = MistText.Format(this.Port);
        return ((t1 + ":") + t3);
    }
}
