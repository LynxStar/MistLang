#nullable enable annotations
using Console = System.Console;
namespace Snippets;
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
                Console.WriteLine("Each container holds what its discipline can promise:");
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
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Resource
{
    private int Id;
    public Resource(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("Resource(" + MistText.Format(this.Id)) + ").Drop()"));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Token
{
    private int Id;
    public Token(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("Token(" + MistText.Format(this.Id)) + ").Drop()"));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Subscription
{
    private int Id;
    private bool Dropped;
    public Subscription(int id)
    {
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
        Console.WriteLine((("Subscription(" + MistText.Format(this.Id)) + ").Drop()"));
    }
}

#nullable enable annotations
namespace Snippets;
public class Label
{
    private readonly string Text;
    public Label(string text)
    {
        this.Text = text;
    }
}

#nullable enable annotations
namespace Snippets;
public class Tally
{
    public int Count;
    public Tally(int count)
    {
        this.Count = count;
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class LinearHolder
{
    private Resource Lin;
    private Token Aff;
    private Label Name;
    public LinearHolder()
    {
        bool owns1 = false;
        try
        {
            bool owns3 = false;
            try
            {
                Resource t5 = new Resource(1);
                this.Lin = t5;
                owns3 = true;
                Token t6 = new Token(2);
                this.Aff = t6;
                owns1 = true;
                Label t7 = new Label("holder");
                this.Name = t7;
                owns1 = false;
                owns3 = false;
            }
            finally
            {
                if (owns3)
                {
                    Resource t4 = this.Lin;
                    t4.Drop();
                }
            }
        }
        finally
        {
            if (owns1)
            {
                Token t2 = this.Aff;
                t2.Drop();
            }
        }
    }
    public void Drop()
    {
        try
        {
            try
            {
                Console.WriteLine("LinearHolder.Drop()");
            }
            finally
            {
                Resource t2 = this.Lin;
                t2.Drop();
            }
        }
        finally
        {
            Token t1 = this.Aff;
            t1.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class RelevantHolder
{
    private Subscription Rel;
    private Tally Seen;
    private bool Dropped;
    public RelevantHolder()
    {
        bool owns1 = false;
        try
        {
            Subscription t3 = new Subscription(3);
            this.Rel = t3;
            owns1 = true;
            Tally t4 = new Tally(0);
            this.Seen = t4;
            this.Dropped = false;
            owns1 = false;
        }
        finally
        {
            if (owns1)
            {
                Subscription t2 = this.Rel;
                t2.Drop();
            }
        }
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
            Console.WriteLine("RelevantHolder.Drop()");
        }
        finally
        {
            Subscription t1 = this.Rel;
            t1.Drop();
        }
    }
}
