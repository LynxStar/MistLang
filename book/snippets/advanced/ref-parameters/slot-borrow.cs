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
    private Snippet.Session current;

    public Desk()
    {
        this.current = new Snippet.Session(1);
    }

    public void Renew()
    {
        Snippet.Program.Rotate(ref this.current);
    }

    public int CurrentId()
    {
        return this.current.Id;
    }
}

public class Program
{
    public static void Touch(Snippet.Session s)
    {
        s.Id = s.Id + 100;
    }

    public static void Rotate(ref Snippet.Session s)
    {
        Snippet.Session old = MistExchange.Replace<Snippet.Session>(new Snippet.Session(s.Id + 1), ref s);
        System.Console.WriteLine(System.FormattableString.Invariant($"retired session {old.Id}"));
    }

    public static void Main()
    {
        Snippet.Session session = new Snippet.Session(7);
        Touch(session);
        System.Console.WriteLine(System.FormattableString.Invariant($"same object, changed: {session.Id}"));
        Rotate(ref session);
        System.Console.WriteLine(System.FormattableString.Invariant($"a different object now: {session.Id}"));
        Snippet.Desk desk = new Snippet.Desk();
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
