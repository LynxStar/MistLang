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

    public int GetId()
    {
        return this.Id;
    }
}

public class Program
{
    public static void Settle(bool early)
    {
        global::Snippets.Lease lease = new global::Snippets.Lease(1);
        var __e1 = true;
        try
        {
            if (early)
            {
                global::MistOwnership.Handed(lease, ref __e1).Drop();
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

    public static global::Snippets.Lease KeepOrReplace(bool keep)
    {
        global::Snippets.Lease lease = new global::Snippets.Lease(2);
        var __e2 = true;
        try
        {
            if (keep)
            {
                return global::MistOwnership.Handed(lease, ref __e2);
            }
            return new global::Snippets.Lease(3);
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
        global::Snippets.Lease first = new global::Snippets.Lease(4);
        global::Snippets.Lease second = first;
        try
        {
            Settle(false);
            Settle(true);
            global::Snippets.Lease kept = KeepOrReplace(false);
            try
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Kept Lease({kept.GetId()})"));
                global::Snippets.Lease renewed = new global::Snippets.Lease(5);
                var __e3 = true;
                try
                {
                    global::MistOwnership.Handed(renewed, ref __e3).Drop();
                    global::MistOwnership.Taken(renewed = new global::Snippets.Lease(6), ref __e3);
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
