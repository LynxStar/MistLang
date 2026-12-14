using global::Standard;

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
    private global::Snippet.Session current;

    public Desk()
    {
        this.current = new global::Snippet.Session(1);
    }

    public void Renew()
    {
        global::Snippet.Program.Rotate(ref this.current);
    }

    public int CurrentId()
    {
        return this.current.Id;
    }
}

public class Program
{
    public static void Touch(global::Snippet.Session s)
    {
        s.Id = s.Id + 100;
    }

    public static void Rotate(ref global::Snippet.Session s)
    {
        global::Snippet.Session old = global::MistExchange.Replace<global::Snippet.Session>(new global::Snippet.Session(s.Id + 1), ref s);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"retired session {old.Id}"));
    }

    public static void Main()
    {
        global::Snippet.Session session = new global::Snippet.Session(7);
        Touch(session);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"same object, changed: {session.Id}"));
        Rotate(ref session);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"a different object now: {session.Id}"));
        global::Snippet.Desk desk = new global::Snippet.Desk();
        desk.Renew();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"desk holds session {desk.CurrentId()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
