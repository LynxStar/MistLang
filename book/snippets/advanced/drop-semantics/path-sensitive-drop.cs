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

    public int GetId()
    {
        return this.Id;
    }
}

public class Program
{
    public static void Settle(bool early)
    {
        Lease lease = new Lease(1);
        var __e1 = true;
        try
        {
            if (early)
            {
                MistOwnership.Handed(lease, ref __e1).Drop();
            }
        }
        finally
        {
            if (__e1)
            {
                lease.Drop();
            }
        }
    }

    public static Lease KeepOrReplace(bool keep)
    {
        Lease lease = new Lease(2);
        var __e2 = true;
        try
        {
            if (keep)
            {
                return MistOwnership.Handed(lease, ref __e2);
            }
            return new Lease(3);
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
        Lease first = new Lease(4);
        Lease second = first;
        try
        {
            Settle(false);
            Settle(true);
            Lease kept = KeepOrReplace(false);
            try
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"Kept Lease({kept.GetId()})"));
                Lease renewed = new Lease(5);
                var __e3 = true;
                try
                {
                    MistOwnership.Handed(renewed, ref __e3).Drop();
                    MistOwnership.Taken(renewed = new Lease(6), ref __e3);
                }
                finally
                {
                    if (__e3)
                    {
                        renewed.Drop();
                    }
                }
            }
            finally
            {
                kept.Drop();
            }
        }
        finally
        {
            second.Drop();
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
