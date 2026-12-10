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
    private Snippets.Ticket Value;

    public Holder__Snippets_Ticket(Snippets.Ticket value)
    {
        this.Value = Snippets.Ticket.__CreateDefault();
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
    private Snippets.Connection Value;

    public Holder__Snippets_Connection(Snippets.Connection value)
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
            Snippets.Holder__Snippets_Ticket ticket = new Snippets.Holder__Snippets_Ticket(new Snippets.Ticket());
            try
            {
            }
            finally
            {
                ticket.Drop();
            }
        }
        {
            Snippets.Holder__Snippets_Connection connection = new Snippets.Holder__Snippets_Connection(new Snippets.Connection(1));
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
