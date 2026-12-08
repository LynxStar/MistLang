using Standard;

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
        System.Console.WriteLine(System.FormattableString.Invariant($"Connection({this.Id}).Drop()"));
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

public class AffineHolder<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public AffineHolder(T value)
    {
        this.Value = value;
    }

    public void Drop()
    {
        try
        {
            System.Console.WriteLine("AffineHolder<T>.Drop()");
        }
        finally
        {
            MistOwnership.Released(this.Value);
        }
    }
}

public class RelevantHolder<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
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
            System.Console.WriteLine("RelevantHolder<T>.Drop()");
        }
        finally
        {
            MistOwnership.Released(this.Value);
        }
    }
}

public class Program
{
    public static void Main()
    {
        {
            var __e1309 = new Snippets.AffineHolder<Snippets.Connection>(new Snippets.Connection(1));
            MistContext.Push<Snippets.AffineHolder<Snippets.Connection>>(__e1309);
            try
            {
                System.Console.WriteLine("Linear type in affine box");
            }
            finally
            {
                MistContext.Pop<Snippets.AffineHolder<Snippets.Connection>>();
                __e1309.Drop();
            }
        }
        Snippets.RelevantHolder<Snippets.Subscription> r = new Snippets.RelevantHolder<Snippets.Subscription>(new Snippets.Subscription(2));
        try
        {
            System.Console.WriteLine("Relevant type in relevant box");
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
