using Standard;

namespace Snippet;

public class Session
{
    public int Id;

    public Session(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }
}

public class Desk
{
    private Session current;

    public Desk()
    {
        this.current = new Session(1);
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

public class Program
{
    public static void Touch(Session s)
    {
        s.Id = s.Id + 100;
    }

    public static void Rotate(ref Session s)
    {
        Session old = MistExchange.Replace<Session>(new Session(s.Id + 1), ref s);
        System.Console.WriteLine(System.FormattableString.Invariant($"retired session {old.Id}"));
    }

    public static void Main()
    {
        Session session = new Session(7);
        Touch(session);
        System.Console.WriteLine(System.FormattableString.Invariant($"same object, changed: {session.Id}"));
        Rotate(ref session);
        System.Console.WriteLine(System.FormattableString.Invariant($"a different object now: {session.Id}"));
        Desk desk = new Desk();
        desk.Renew();
        System.Console.WriteLine(System.FormattableString.Invariant($"desk holds session {desk.CurrentId()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
