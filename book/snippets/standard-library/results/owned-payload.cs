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
    public static Result__Snippet_Ticket__Standard_String Reserve(int seat)
    {
        if (seat < 1)
        {
            return Result__Snippet_Ticket__Standard_String.Failure("no such seat");
        }
        return Result__Snippet_Ticket__Standard_String.Success(new Ticket(seat));
    }

    public static void Main()
    {
        Result__Snippet_Ticket__Standard_String reservation = Reserve(12);
        var __e1 = true;
        try
        {
            {
                {
                    Ticket ticket = default!;
                    var __e2 = false;
                    try
                    {
                        if ((__e1 && reservation.Value.AsTicketOrNull is Ticket __e3 && MistOwnership.Bound(__e3, out ticket) && !(__e1 = false) && (__e2 = true)))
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
            Result__Snippet_Ticket__Standard_String refused = Reserve(0);
            try
            {
                {
                    if (refused.Value.AsStringOrNull is string reason)
                    {
                        System.Console.WriteLine($"refused: {reason}");
                    }
                }
            }
            finally
            {
                refused.Drop();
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
