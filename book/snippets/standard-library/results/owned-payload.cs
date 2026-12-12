using Standard;

namespace Snippet;

public class Ticket
{
    public int Seat;

    public Ticket(int seat)
    {
        this.Seat = default(int);
        this.Seat = seat;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"released seat {this.Seat}"));
    }
}

public class Program
{
    public static Union_String_Ticket Reserve(int seat)
    {
        if (seat < 1)
        {
            return "no such seat";
        }
        return new Snippet.Ticket(seat);
    }

    public static void Main()
    {
        Union_String_Ticket reservation = Reserve(12);
        var __e1 = true;
        try
        {
            {
                {
                    Snippet.Ticket ticket = default!;
                    var __e2 = false;
                    try
                    {
                        if ((__e1 && reservation.AsTicketOrNull is Snippet.Ticket __e3 && MistOwnership.Bound(__e3, out ticket) && !(__e1 = false) && (__e2 = true)))
                        {
                            System.Console.WriteLine(System.FormattableString.Invariant($"reserved seat {ticket.Seat}"));
                        }
                    }
                    finally
                    {
                        if (__e2)
                        {
                            __e2 = false; ticket.Drop();
                        }
                    }
                }
            }
        }
        finally
        {
            if (__e1)
            {
                reservation.Drop();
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
