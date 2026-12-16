using Standard;

namespace Snippets;

public class Handle
{
    private int Id;

    public Handle(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"Handle({this.Id}) released"));
    }
}

public class Session
{
    private Handle Conn;
    private Handle Log;

    public Session(int connId, int logId)
    {
        this.Conn = new Handle(connId);
        this.Log = new Handle(logId);
    }

    public void Drop()
    {
        this.Conn.Drop();
        this.Log.Drop();
    }
}

public class Program
{
    public static void Main()
    {
        Session session = new Session(1, 2);
        try
        {
            System.Console.WriteLine("Session active");
        }
        finally
        {
            session.Drop();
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
