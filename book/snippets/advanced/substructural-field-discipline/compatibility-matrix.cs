using Standard;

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
        System.Console.WriteLine(System.FormattableString.Invariant($"Resource({this.Id}).Drop()"));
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
        System.Console.WriteLine(System.FormattableString.Invariant($"Token({this.Id}).Drop()"));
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
        System.Console.WriteLine(System.FormattableString.Invariant($"Subscription({this.Id}).Drop()"));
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
    private Snippets.Resource Lin;
    private Snippets.Token Aff;
    private Snippets.Label Name;

    public LinearHolder()
    {
        Snippets.Resource __e1310 = new Snippets.Resource(1);
        var __e1309 = this.Lin;
        this.Lin = __e1310;
        if (__e1309 is not null) { __e1309.Drop(); }
        this.Aff = new Snippets.Token(2);
        this.Name = new Snippets.Label("holder");
    }

    public void Drop()
    {
        try
        {
            try
            {
                System.Console.WriteLine("LinearHolder.Drop()");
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
    private Snippets.Subscription Rel;
    private Snippets.Tally Seen;
    private bool Dropped;

    public RelevantHolder()
    {
        this.Dropped = default(bool);
        Snippets.Subscription __e1312 = new Snippets.Subscription(3);
        var __e1311 = this.Rel;
        this.Rel = __e1312;
        if (__e1311 is not null) { __e1311.Drop(); }
        this.Seen = new Snippets.Tally(0);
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
            System.Console.WriteLine("RelevantHolder.Drop()");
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
        Snippets.LinearHolder holder = new Snippets.LinearHolder();
        try
        {
            Snippets.RelevantHolder feed = new Snippets.RelevantHolder();
            try
            {
                System.Console.WriteLine("Each container holds what its discipline can promise:");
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
