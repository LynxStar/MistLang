using global::Standard;

namespace Snippets;

public class Resource
{
    private int Id;

    public Resource(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Resource({this.Id}).Drop()"));
    }
}

public class Token
{
    private int Id;

    public Token(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Token({this.Id}).Drop()"));
    }
}

public class Subscription
{
    private int Id;
    private bool Dropped;

    public Subscription(int id)
    {
        this.Id = default(int);
        this.Dropped = default(bool);
        this.Id = id;
        this.Dropped = false;
    }

    public void Drop()
    {
        if (this.Dropped)
        {
            return;
        }
        this.Dropped = true;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Subscription({this.Id}).Drop()"));
    }
}

public class Label
{
    private readonly string Text;

    public Label(string text)
    {
        this.Text = "";
        this.Text = text;
    }
}

public class Tally
{
    public int Count;

    public Tally(int count)
    {
        this.Count = default(int);
        this.Count = count;
    }
}

public class LinearHolder
{
    private global::Snippets.Resource Lin;
    private global::Snippets.Token Aff;
    private global::Snippets.Label Name;

    public LinearHolder()
    {
        this.Lin = new global::Snippets.Resource(1);
        this.Aff = new global::Snippets.Token(2);
        this.Name = new global::Snippets.Label("holder");
    }

    public void Drop()
    {
        try
        {
            try
            {
                global::System.Console.WriteLine("LinearHolder.Drop()");
            }
            finally
            {
                this.Lin.Drop();
            }
        }
        finally
        {
            this.Aff.Drop();
        }
    }
}

public class RelevantHolder
{
    private global::Snippets.Subscription Rel;
    private global::Snippets.Tally Seen;
    private bool Dropped;

    public RelevantHolder()
    {
        this.Dropped = default(bool);
        this.Rel = new global::Snippets.Subscription(3);
        this.Seen = new global::Snippets.Tally(0);
        this.Dropped = false;
    }

    public void Drop()
    {
        try
        {
            if (this.Dropped)
            {
                return;
            }
            this.Dropped = true;
            global::System.Console.WriteLine("RelevantHolder.Drop()");
        }
        finally
        {
            this.Rel.Drop();
        }
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippets.LinearHolder holder = new global::Snippets.LinearHolder();
        try
        {
            global::Snippets.RelevantHolder feed = new global::Snippets.RelevantHolder();
            try
            {
                global::System.Console.WriteLine("Each container holds what its discipline can promise:");
            }
            finally
            {
                feed.Drop();
            }
        }
        finally
        {
            holder.Drop();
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
