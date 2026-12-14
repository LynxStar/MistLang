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
}

public class Program
{
    public static Union_String_Ticket Issue(int seat)
    {
        if (seat < 1)
        {
            return "no such seat";
        }
        return new global::Snippet.Ticket(seat);
    }

    public static void Keep(global::Snippet.Ticket ticket)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"kept seat {ticket.Seat}"));
    }

    public static void Main()
    {
        Union_String_Ticket issued = Issue(12);
        {
            if (issued.AsTicketOrNull is global::Snippet.Ticket seen)
            {
                seen.Seat = seen.Seat + 1;
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"lent: seat {seen.Seat}"));
            }
        }
        {
            if (issued.AsTicketOrNull is global::Snippet.Ticket mine)
            {
                Keep(mine);
            }
        }
        Union_String_Ticket refused = Issue(0);
        {
            if (refused.AsStringOrNull is string reason)
            {
                global::System.Console.WriteLine($"refused: {reason}");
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
