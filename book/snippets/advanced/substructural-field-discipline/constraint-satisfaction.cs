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

public class Ticket
{
    public void Drop()
    {
        System.Console.WriteLine("Ticket.Drop()");
    }

    public Ticket()
    {
    }

    public static Ticket __CreateDefault()
    {
        return new Ticket();
    }
}

public class Holder__Snippets_Ticket
{
    private Ticket Value;

    public Holder__Snippets_Ticket(Ticket value)
    {
        this.Value = Ticket.__CreateDefault();
        this.Value = value;
    }

    public void Drop()
    {
        try
        {
            System.Console.WriteLine("Holder<T>.Drop()");
        }
        finally
        {
            this.Value.Drop();
        }
    }
}

public class Holder__Snippets_Connection
{
    private Connection Value;

    public Holder__Snippets_Connection(Connection value)
    {
        this.Value = value;
    }

    public void Drop()
    {
        try
        {
            System.Console.WriteLine("Holder<T>.Drop()");
        }
        finally
        {
            this.Value.Drop();
        }
    }
}

public class Program
{
    public static void Main()
    {
        {
            Holder__Snippets_Ticket ticket = new Holder__Snippets_Ticket(new Ticket());
            try
            {
            }
            finally
            {
                ticket.Drop();
            }
        }
        {
            Holder__Snippets_Connection connection = new Holder__Snippets_Connection(new Connection(1));
            try
            {
            }
            finally
            {
                connection.Drop();
            }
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
