#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Touch(Session s)
    {
        s.Id = (s.Id + 100);
    }
    public static void Rotate(ref Session s)
    {
        Session t3 = new Session((s.Id + 1));
        Session t4 = s;
        s = t3;
        Session old = t4;
        Console.WriteLine(("retired session " + MistText.Format(old.Id)));
    }
    public static void Main()
    {
        Session session = new Session(7);
        Program.Touch(session);
        Console.WriteLine(("same object, changed: " + MistText.Format(session.Id)));
        Program.Rotate(ref session);
        Console.WriteLine(("a different object now: " + MistText.Format(session.Id)));
        Desk desk = new Desk();
        desk.Renew();
        Console.WriteLine(("desk holds session " + MistText.Format(desk.CurrentId())));
    }
}

#nullable enable annotations
namespace Snippet;
public class Session
{
    public int Id;
    public Session(int id)
    {
        this.Id = id;
    }
}

#nullable enable annotations
namespace Snippet;
public class Desk
{
    private Session current;
    public Desk()
    {
        Session t1 = new Session(1);
        this.current = t1;
    }
    public void Renew()
    {
        Program.Rotate(ref this.current);
    }
    public int CurrentId()
    {
        return this.current.Id;
    }
}
