using global::Standard;

namespace Snippets;

public class Lease
{
    private int Id;

    public Lease(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Lease({this.Id}) released"));
    }
}

public class Pair
{
    private global::Snippets.Lease First;
    private global::Snippets.Lease Second;
    private bool Early;

    public Pair(bool early)
    {
        this.Early = default(bool);
        this.First = new global::Snippets.Lease(1);
        this.Second = new global::Snippets.Lease(2);
        this.Early = early;
    }

    public void Drop()
    {
        var __e1 = true;
        try
        {
            try
            {
                if (this.Early)
                {
                    global::MistOwnership.Handed(this.First, ref __e1).Drop();
                }
            }
            finally
            {
                if (__e1)
                {
                    this.First.Drop();
                }
            }
        }
        finally
        {
            this.Second.Drop();
        }
    }
}

public class Program
{
    public static void Settle(global::Snippets.Lease lease, bool early)
    {
        var __e2 = true;
        try
        {
            if (early)
            {
                global::MistOwnership.Handed(lease, ref __e2).Drop();
            }
        }
        finally
        {
            if (__e2)
            {
                lease.Drop();
            }
        }
    }

    public static void Main()
    {
        Settle(new global::Snippets.Lease(3), false);
        Settle(new global::Snippets.Lease(4), true);
        global::Snippets.Pair pair = new global::Snippets.Pair(true);
        try
        {
            global::Snippets.Lease scoped = new global::Snippets.Lease(5);
            {
                var __e3 = scoped;
                global::MistContext.Push<global::Snippets.Lease>(__e3);
                try
                {
                    global::System.Console.WriteLine("inside the with");
                }
                finally
                {
                    global::MistContext.Pop<global::Snippets.Lease>();
                    __e3.Drop();
                }
            }
            {
                global::Snippets.Lease counter = new global::Snippets.Lease(6);
                try
                {
                    for (; true; )
                    {
                        global::System.Console.WriteLine("loop body");
                        break;
                    }
                }
                finally
                {
                    counter.Drop();
                }
            }
        }
        finally
        {
            pair.Drop();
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
