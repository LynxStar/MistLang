using global::Standard;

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
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Handle({this.Id}) released"));
    }
}

public class Session
{
    private global::Snippets.Handle Conn;
    private global::Snippets.Handle Log;

    public Session(int connId, int logId)
    {
        this.Conn = new global::Snippets.Handle(connId);
        this.Log = new global::Snippets.Handle(logId);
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
        global::Snippets.Session session = new global::Snippets.Session(1, 2);
        try
        {
            global::System.Console.WriteLine("Session active");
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
