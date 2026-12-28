#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Settle(bool early)
    {
        Lease lease = new Lease(1);
        bool owns1 = true;
        try
        {
            if (early)
            {
                owns1 = false;
                lease.Drop();
            }
        }
        finally
        {
            if (owns1)
            {
                lease.Drop();
            }
        }
    }
    public static Lease KeepOrReplace(bool keep)
    {
        Lease lease = new Lease(2);
        bool owns1 = true;
        try
        {
            if (keep)
            {
                owns1 = false;
                return lease;
            }
            return new Lease(3);
        }
        finally
        {
            if (owns1)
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
            Program.Settle(false);
            Program.Settle(true);
            Lease kept = Program.KeepOrReplace(false);
            try
            {
                Console.WriteLine((("Kept Lease(" + MistText.Format(kept.GetId())) + ")"));
                Lease renewed = new Lease(5);
                bool owns6 = true;
                try
                {
                    owns6 = false;
                    renewed.Drop();
                    Lease t8 = new Lease(6);
                    renewed = t8;
                    Lease t9 = t8;
                    owns6 = true;
                }
                finally
                {
                    if (owns6)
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
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Lease
{
    private int Id;
    public Lease(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("Lease(" + MistText.Format(this.Id)) + ") released"));
    }
    public int GetId()
    {
        return this.Id;
    }
}
