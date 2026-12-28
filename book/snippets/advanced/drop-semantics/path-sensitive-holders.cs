#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Settle(Lease lease, bool early)
    {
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
    public static void Main()
    {
        Program.Settle(new Lease(3), false);
        Program.Settle(new Lease(4), true);
        Pair pair = new Pair(true);
        try
        {
            Lease scoped = new Lease(5);
            {
                Lease installed = scoped;
                try
                {
                    Lease t3 = MistContext.slot0.Value;
                    MistContext.slot0.Value = installed;
                    try
                    {
                        Console.WriteLine("inside the with");
                    }
                    finally
                    {
                        MistContext.slot0.Value = t3;
                    }
                }
                finally
                {
                    installed.Drop();
                }
            }
            {
                Lease counter = new Lease(6);
                try
                {
                    while (true)
                    {
                        Console.WriteLine("loop body");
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
}

#nullable enable annotations
namespace Snippets;
public class Pair
{
    private Lease First;
    private Lease Second;
    private bool Early;
    public Pair(bool early)
    {
        bool owns1 = false;
        try
        {
            bool owns3 = false;
            try
            {
                Lease t5 = new Lease(1);
                this.First = t5;
                owns3 = true;
                Lease t6 = new Lease(2);
                this.Second = t6;
                owns1 = true;
                this.Early = early;
                owns1 = false;
                owns3 = false;
            }
            finally
            {
                if (owns3)
                {
                    Lease t4 = this.First;
                    t4.Drop();
                }
            }
        }
        finally
        {
            if (owns1)
            {
                Lease t2 = this.Second;
                t2.Drop();
            }
        }
    }
    public void Drop()
    {
        try
        {
            bool owns2 = true;
            try
            {
                if (this.Early)
                {
                    Lease t5 = this.First;
                    owns2 = false;
                    t5.Drop();
                }
            }
            finally
            {
                if (owns2)
                {
                    Lease t3 = this.First;
                    t3.Drop();
                }
            }
        }
        finally
        {
            Lease t1 = this.Second;
            t1.Drop();
        }
    }
}
