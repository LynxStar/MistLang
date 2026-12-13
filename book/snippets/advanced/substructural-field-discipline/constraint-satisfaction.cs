using global::Standard;

namespace Snippets;

public class Connection
{
    private int Id;

    public Connection(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public int GetId()
    {
        return this.Id;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Connection({this.Id}).Drop()"));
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

public class AffineHolder<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public AffineHolder(T value)
    {
        this.Value = value;
    }

    public void Drop()
    {
        try
        {
            global::System.Console.WriteLine("AffineHolder<T>.Drop()");
        }
        finally
        {
            global::MistOwnership.Released(this.Value);
        }
    }
}

public class RelevantHolder<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;
    private bool Dropped;

    public RelevantHolder(T value)
    {
        this.Dropped = default(bool);
        this.Value = value;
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
            global::System.Console.WriteLine("RelevantHolder<T>.Drop()");
        }
        finally
        {
            global::MistOwnership.Released(this.Value);
        }
    }
}

public class Program
{
    public static void Main()
    {
        {
            var __e1 = new global::Snippets.AffineHolder<global::Snippets.Connection>(new global::Snippets.Connection(1));
            global::MistContext.Push<global::Snippets.AffineHolder<global::Snippets.Connection>>(__e1);
            try
            {
                global::System.Console.WriteLine("Linear type in affine box");
            }
            finally
            {
                global::MistContext.Pop<global::Snippets.AffineHolder<global::Snippets.Connection>>();
                __e1.Drop();
            }
        }
        global::Snippets.RelevantHolder<global::Snippets.Subscription> r = new global::Snippets.RelevantHolder<global::Snippets.Subscription>(new global::Snippets.Subscription(2));
        try
        {
            global::System.Console.WriteLine("Relevant type in relevant box");
        }
        finally
        {
            r.Drop();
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
