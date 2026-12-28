#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        {
            string installed = "Mist Meetup";
            string t1 = MistContext.slot0.Value;
            MistContext.slot0.Value = installed;
            try
            {
                Snippet.TicketDesk_Of_Runtime_Int32_And_Runtime_Int32 desk = new Snippet.TicketDesk_Of_Runtime_Int32_And_Runtime_Int32(1, 2);
                try
                {
                    Snippet.UserId ada = ((Snippet.UserId)42);
                    Snippet.UserId grace = ((Snippet.UserId)7);
                    Snippet.UserId linus = ((Snippet.UserId)11);
                    System.Collections.Generic.Dictionary<Snippet.UserId, string> requests = new System.Collections.Generic.Dictionary<Snippet.UserId, string>();
                    requests.Add(ada, "A1");
                    requests.Add(grace, "A2");
                    requests.Add(linus, "A1");
                    {
                        System.Collections.Generic.Dictionary<Snippet.UserId, string>.Enumerator t8 = requests.GetEnumerator();
                        try
                        {
                            while (t8.MoveNext())
                            {
                                System.Collections.Generic.KeyValuePair<Snippet.UserId, string> request = t8.Current;
                                {
                                    string seat = default(string);
                                    {
                                        string t10 = request.Value;
                                        bool t12;
                                        if (MistRegexPatterns.Match_pattern0(t10))
                                        {
                                            seat = t10;
                                            t12 = true;
                                        }
                                        else
                                        {
                                            t12 = false;
                                        }
                                        if (t12)
                                        {
                                            Console.WriteLine(desk.Reserve(request.Key, seat));
                                        }
                                    }
                                }
                            }
                        }
                        finally
                        {
                            t8.Dispose();
                        }
                    }
                }
                finally
                {
                    desk.Drop();
                }
            }
            finally
            {
                MistContext.slot0.Value = t1;
            }
        }
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
internal readonly struct UserId
{
    public readonly int Value;
    public static implicit operator int(UserId value)
    {
        return value.Value;
    }
    public static explicit operator UserId(int value)
    {
        return new UserId(value);
    }
    internal UserId(int value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class TicketDesk_Of_Runtime_Int32_And_Runtime_Int32
{
    private string taken;
    private int count;
    internal int __value_Snippet_TicketDesk____Rows;
    internal int __value_Snippet_TicketDesk____Depth;
    public string Reserve(UserId guest, string seat)
    {
        string eventName = MistContext.slot0.Value;
        string label = seat;
        if ((((label[0] - 'A') >= this.__value_Snippet_TicketDesk____Rows) || ((label[1] - '1') >= this.__value_Snippet_TicketDesk____Depth)))
        {
            return "Seat outside the venue";
        }
        if ((this.count >= (this.__value_Snippet_TicketDesk____Rows * this.__value_Snippet_TicketDesk____Depth)))
        {
            return "Sold out";
        }
        if (this.taken.Contains(((";" + label) + ";")))
        {
            return "Seat already reserved";
        }
        string t29 = ((this.taken + label) + ";");
        this.taken = t29;
        int t31 = (this.count + 1);
        this.count = t31;
        string t32 = eventName;
        string t34 = MistText.Format(((int)guest));
        string t35 = seat;
        return ((((t32 + ": guest ") + t34) + ", seat ") + t35);
    }
    public void Drop()
    {
        Console.WriteLine((("Desk closed with " + MistText.Format(this.count)) + " reservations"));
    }
    internal static string Initialize_taken(int Rows, int Depth)
    {
        return ";";
    }
    internal static int Initialize_count(int Rows, int Depth)
    {
        return 0;
    }
    public TicketDesk_Of_Runtime_Int32_And_Runtime_Int32(int Rows, int Depth)
    {
        this.__value_Snippet_TicketDesk____Rows = Rows;
        this.__value_Snippet_TicketDesk____Depth = Depth;
        string t1 = TicketDesk_Of_Runtime_Int32_And_Runtime_Int32.Initialize_taken(Rows, Depth);
        this.taken = t1;
        int t2 = TicketDesk_Of_Runtime_Int32_And_Runtime_Int32.Initialize_count(Rows, Depth);
        this.count = t2;
    }
}
