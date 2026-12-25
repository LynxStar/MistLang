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
    private Resource Lin;
    private Token Aff;
    private Label Name;

    public LinearHolder()
    {
        this.Lin = new Resource(1);
        this.Aff = new Token(2);
        this.Name = new Label("holder");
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
    private Subscription Rel;
    internal Subscription ǀconstructed_Snippets_dRelevantHolderǀRelǀinit
    {
        set => MistExchange.Assign<Subscription>(ref this.Rel, value, static __e1 => { if (__e1 is not null) { __e1.Drop(); } });
    }
    private Tally Seen;
    private bool Dropped;

    public RelevantHolder()
    {
        this.Dropped = default(bool);
        this.Rel = new Subscription(3);
        this.Seen = new Tally(0);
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
        LinearHolder holder = new LinearHolder();
        try
        {
            RelevantHolder feed = new RelevantHolder();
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
