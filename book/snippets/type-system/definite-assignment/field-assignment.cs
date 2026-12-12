using global::Standard;

namespace Snippet;

public class Connection
{
    public string Host;
    public int Port;

    public Connection(string host, int port)
    {
        this.Host = "";
        this.Port = default(int);
        this.Host = host;
        this.Port = port;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.Host}:{this.Port}");
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Connection conn = new global::Snippet.Connection("localhost", 8080);
        global::System.Console.WriteLine(conn.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
