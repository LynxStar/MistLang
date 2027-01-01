#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        Session session = new Session(1, 2);
        try
        {
            Console.WriteLine("Session active");
        }
        finally
        {
            session.ReleaseChain();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Handle
{
    private int Id;
    public Handle(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("Handle(" + MistText.Format(this.Id)) + ") released"));
    }
}

#nullable enable annotations
namespace Snippets;
public class Session
{
    private Handle Conn;
    private Handle Log;
    public Session(int connId, int logId)
    {
        bool owns1 = false;
        try
        {
            bool owns3 = false;
            try
            {
                Handle t6 = new Handle(connId);
                this.Conn = t6;
                owns3 = true;
                Handle t8 = new Handle(logId);
                this.Log = t8;
                owns1 = true;
                owns1 = false;
                owns3 = false;
            }
            finally
            {
                if (owns3)
                {
                    Handle t4 = this.Conn;
                    t4.Drop();
                }
            }
        }
        finally
        {
            if (owns1)
            {
                Handle t2 = this.Log;
                t2.Drop();
            }
        }
    }
    internal void ReleaseChain()
    {
        try
        {
            try
            {
            }
            finally
            {
                Handle t2 = this.Conn;
                t2.Drop();
            }
        }
        finally
        {
            Handle t1 = this.Log;
            t1.Drop();
        }
    }
}
