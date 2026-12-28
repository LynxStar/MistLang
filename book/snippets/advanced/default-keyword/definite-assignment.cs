#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Connection conn = new Connection("localhost", 8080);
        string t1 = conn.Host;
        string t3 = MistText.Format(conn.Port);
        string t5 = MistText.Format(conn.Secure);
        Console.WriteLine(((((("host=" + t1) + " port=") + t3) + " secure=") + t5));
    }
}

#nullable enable annotations
namespace Snippet;
public class Connection
{
    public string Host;
    public int Port;
    public bool Secure;
    public Connection(string host, int port)
    {
        this.Host = host;
        this.Port = port;
        this.Secure = false;
    }
}
