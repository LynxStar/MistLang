using Standard;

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
        System.Console.WriteLine($"Connection({this.Host}) closed");
    }

    public string GetHost()
    {
        return this.Host;
    }
}

public class Program
{
    public static void Send(Connection conn)
    {
        try
        {
            System.Console.WriteLine($"Sending on {conn.GetHost()}");
        }
        finally
        {
            conn.Drop();
        }
    }

    public static Connection Upgrade(Connection conn)
    {
        var __e1 = true;
        try
        {
            System.Console.WriteLine($"Upgrading {conn.GetHost()}");
            return MistOwnership.Handed(conn, ref __e1);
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
        Connection c = new Connection("example.com");
        Send(c);
        Connection c2 = new Connection("other.com");
        Connection c3 = Upgrade(c2);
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
