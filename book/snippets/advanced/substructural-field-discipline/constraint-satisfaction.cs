#nullable enable annotations
namespace Snippets;
public class Program
{
    public static void Main()
    {
        {
            Holder_Of_Snippets_Ticket ticket = new Holder_Of_Snippets_Ticket(new Ticket());
            try
            {
            }
            finally
            {
                ticket.Drop();
            }
        }
        {
            Holder_Of_Snippets_Connection connection = new Holder_Of_Snippets_Connection(new Connection(1));
            try
            {
            }
            finally
            {
                connection.Drop();
            }
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Connection
{
    private int Id;
    public Connection(int id)
    {
        this.Id = id;
    }
    public int GetId()
    {
        return this.Id;
    }
    public void Drop()
    {
        Console.WriteLine((("Connection(" + MistText.Format(this.Id)) + ").Drop()"));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Ticket
{
    public void Drop()
    {
        Console.WriteLine("Ticket.Drop()");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Holder_Of_Snippets_Ticket
{
    private Ticket Value;
    public Holder_Of_Snippets_Ticket(Ticket value)
    {
        bool owns1 = false;
        try
        {
            this.Value = value;
            owns1 = true;
            owns1 = false;
        }
        finally
        {
            if (owns1)
            {
                Ticket t2 = this.Value;
                t2.Drop();
            }
        }
    }
    public void Drop()
    {
        try
        {
            Console.WriteLine("Holder<T>.Drop()");
        }
        finally
        {
            Ticket t1 = this.Value;
            t1.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Holder_Of_Snippets_Connection
{
    private Connection Value;
    public Holder_Of_Snippets_Connection(Connection value)
    {
        bool owns1 = false;
        try
        {
            this.Value = value;
            owns1 = true;
            owns1 = false;
        }
        finally
        {
            if (owns1)
            {
                Connection t2 = this.Value;
                t2.Drop();
            }
        }
    }
    public void Drop()
    {
        try
        {
            Console.WriteLine("Holder<T>.Drop()");
        }
        finally
        {
            Connection t1 = this.Value;
            t1.Drop();
        }
    }
}
