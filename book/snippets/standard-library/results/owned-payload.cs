using global::Standard;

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
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"released seat {this.Seat}"));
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
        return new global::Snippet.Ticket(seat);
    }

    public static void Main()
    {
        Union_String_Ticket reservation = Reserve(12);
        var __e1 = true;
        try
        {
            {
                {
                    global::Snippet.Ticket ticket = default!;
                    var __e2 = false;
                    try
                    {
                        if ((__e1 && reservation.AsTicketOrNull is global::Snippet.Ticket __e3 && global::MistOwnership.Bound(__e3, out ticket) && !(__e1 = false) && (__e2 = true)))
                        {
                            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"reserved seat {ticket.Seat}"));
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
