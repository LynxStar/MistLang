#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static Result_Of_Snippet_Ticket_And_String Reserve(int seat)
    {
        if ((seat < 1))
        {
            return new Result_Of_Snippet_Ticket_And_String(false, "Standard.String", ((object)"no such seat"));
        }
        return new Result_Of_Snippet_Ticket_And_String(true, "Snippet.Ticket", ((object)new Ticket(seat)));
    }
    public static void Main()
    {
        Result_Of_Snippet_Ticket_And_String reservation = Program.Reserve(12);
        bool owns1 = true;
        try
        {
            Ticket ticket = default(Ticket);
            {
                bool owns4 = false;
                try
                {
                    Union_Snippet_Ticket_String t5 = new Union_Snippet_Ticket_String(reservation.Tag, reservation.Payload);
                    bool t6 = (t5.Payload is Ticket);
                    if (t6)
                    {
                        ticket = ((Ticket)t5.Payload);
                        owns1 = false;
                        owns4 = true;
                        Console.WriteLine(("reserved seat " + MistText.Format(ticket.Seat)));
                    }
                }
                finally
                {
                    if (owns4)
                    {
                        ticket.Drop();
                    }
                }
            }
            Result_Of_Snippet_Ticket_And_String refused = Program.Reserve(0);
            try
            {
                string reason = default(string);
                {
                    Union_Snippet_Ticket_String t13 = new Union_Snippet_Ticket_String(refused.Tag, refused.Payload);
                    bool t14 = (t13.Payload is string);
                    if (t14)
                    {
                        reason = ((string)t13.Payload);
                        Console.WriteLine(("refused: " + reason));
                    }
                }
            }
            finally
            {
                if (refused.Success)
                {
                    Ticket t12 = ((Ticket)refused.Payload);
                    t12.Drop();
                }
            }
        }
        finally
        {
            if (owns1)
            {
                if (reservation.Success)
                {
                    Ticket t3 = ((Ticket)reservation.Payload);
                    t3.Drop();
                }
            }
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Ticket
{
    public int Seat;
    public Ticket(int seat)
    {
        this.Seat = seat;
    }
    public void Drop()
    {
        Console.WriteLine(("released seat " + MistText.Format(this.Seat)));
    }
}
