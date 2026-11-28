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
    private Snippets.Handle Conn;
    private Snippets.Handle Log;

    public Session(int connId, int logId)
    {
        Snippets.Handle __e1310 = new Snippets.Handle(connId);
        var __e1309 = this.Conn;
        this.Conn = __e1310;
        if (__e1309 is not null) { __e1309.Drop(); }
        Snippets.Handle __e1312 = new Snippets.Handle(logId);
        var __e1311 = this.Log;
        this.Log = __e1312;
        if (__e1311 is not null) { __e1311.Drop(); }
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
        Snippets.Session session = new Snippets.Session(1, 2);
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
