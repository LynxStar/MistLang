#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Send(Connection conn)
    {
        try
        {
            Console.WriteLine(("Sending on " + conn.GetHost()));
        }
        finally
        {
            conn.Drop();
        }
    }
    public static Connection Upgrade(Connection conn)
    {
        bool owns1 = true;
        try
        {
            Console.WriteLine(("Upgrading " + conn.GetHost()));
            owns1 = false;
            return conn;
        }
        finally
        {
            if (owns1)
            {
                conn.Drop();
            }
        }
    }
    public static void Main()
    {
        Connection c = new Connection("example.com");
        Program.Send(c);
        Connection c2 = new Connection("other.com");
        Connection c3 = Program.Upgrade(c2);
        try
        {
        }
        finally
        {
            c3.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Connection
{
    private string Host;
    public Connection(string host)
    {
        this.Host = host;
    }
    public void Drop()
    {
        Console.WriteLine((("Connection(" + this.Host) + ") closed"));
    }
    public string GetHost()
    {
        return this.Host;
    }
}
