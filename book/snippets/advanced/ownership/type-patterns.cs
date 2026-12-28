#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static Union_Snippet_Ticket_String Issue(int seat)
    {
        if ((seat < 1))
        {
            return new Union_Snippet_Ticket_String("Standard.String", ((object)"no such seat"));
        }
        return new Union_Snippet_Ticket_String("Snippet.Ticket", ((object)new Ticket(seat)));
    }
    public static void Keep(Ticket ticket)
    {
        Console.WriteLine(("kept seat " + MistText.Format(ticket.Seat)));
    }
    public static void Main()
    {
        Union_Snippet_Ticket_String issued = Program.Issue(12);
        Ticket seen = default(Ticket);
        {
            Union_Snippet_Ticket_String t1 = issued;
            bool t2 = (t1.Payload is Ticket);
            if (t2)
            {
                seen = ((Ticket)t1.Payload);
                seen.Seat = (seen.Seat + 1);
                Console.WriteLine(("lent: seat " + MistText.Format(seen.Seat)));
            }
        }
        Ticket mine = default(Ticket);
        {
            Union_Snippet_Ticket_String t10 = issued;
            bool t11 = (t10.Payload is Ticket);
            if (t11)
            {
                mine = ((Ticket)t10.Payload);
                Program.Keep(mine);
            }
        }
        Union_Snippet_Ticket_String refused = Program.Issue(0);
        string reason = default(string);
        {
            Union_Snippet_Ticket_String t14 = refused;
            bool t15 = (t14.Payload is string);
            if (t15)
            {
                reason = ((string)t14.Payload);
                Console.WriteLine(("refused: " + reason));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Ticket
{
    public int Seat;
    public Ticket(int seat)
    {
        this.Seat = seat;
    }
}
