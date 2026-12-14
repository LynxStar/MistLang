using global::Standard;

namespace Snippets;

public class Connection
{
    private string Host;

    public Connection(string host)
    {
        this.Host = "";
        this.Host = host;
    }

    public void Drop()
    {
        global::System.Console.WriteLine($"Connection({this.Host}) closed");
    }

    public string GetHost()
    {
        return this.Host;
    }
}

public class Program
{
    public static void Send(global::Snippets.Connection conn)
    {
        try
        {
            global::System.Console.WriteLine($"Sending on {conn.GetHost()}");
        }
        finally
        {
            conn.Drop();
        }
    }

    public static global::Snippets.Connection Upgrade(global::Snippets.Connection conn)
    {
        var __e1 = true;
        try
        {
            global::System.Console.WriteLine($"Upgrading {conn.GetHost()}");
            return global::MistOwnership.Handed(conn, ref __e1);
        }
        finally
        {
            if (__e1)
            {
                conn.Drop();
            }
        }
    }

    public static void Main()
    {
        global::Snippets.Connection c = new global::Snippets.Connection("example.com");
        Send(c);
        global::Snippets.Connection c2 = new global::Snippets.Connection("other.com");
        global::Snippets.Connection c3 = Upgrade(c2);
        try
        {
        }
        finally
        {
            c3.Drop();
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
