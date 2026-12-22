using Standard;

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
        System.Console.WriteLine(System.FormattableString.Invariant($"Lease({this.Id}) released"));
    }
}

public class Pair
{
    private Lease First;
    private Lease Second;
    private bool Early;

    public Pair(bool early)
    {
        this.Early = default(bool);
        this.First = new Lease(1);
        this.Second = new Lease(2);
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
                    MistOwnership.Handed(this.First, ref __e1).Drop();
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
    public static void Settle(Lease lease, bool early)
    {
        var __e2 = true;
        try
        {
            if (early)
            {
                MistOwnership.Handed(lease, ref __e2).Drop();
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
        Settle(new Lease(3), false);
        Settle(new Lease(4), true);
        Pair pair = new Pair(true);
        try
        {
            Lease @scoped = new Lease(5);
            {
                var __e3 = @scoped;
                MistContext.Push<Lease>(__e3);
                try
                {
                    System.Console.WriteLine("inside the with");
                }
                finally
                {
                    MistContext.Pop<Lease>();
                    __e3.Drop();
                }
            }
            {
                Lease counter = new Lease(6);
                try
                {
                    for (; true; )
                    {
                        System.Console.WriteLine("loop body");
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
