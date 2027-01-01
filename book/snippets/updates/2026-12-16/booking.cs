#nullable enable annotations
using Console = System.Console;
namespace BookingExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_String SeatsLeft(int available, int requested)
    {
        if ((requested <= 0))
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(false, "Standard.String", ((object)"Request at least one seat"));
        }
        if ((requested > available))
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(false, "Standard.String", ((object)"Not enough seats"));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(true, "Standard.Int32", ((object)(available - requested)));
    }
    public static ResultʹOwnedʹUnrestricted_Of_String_And_String Confirm(int available, int requested)
    {
        ResultʹOwnedʹUnrestricted_Of_Int32_And_String t3 = Program.SeatsLeft(available, requested);
        if (t3.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_String(false, "Standard.String", ((object)((string)t3.Payload)));
        }
        int left = ((int)t3.Payload);
        string t7 = MistText.Format(requested);
        string t8 = MistText.Format(left);
        string text = (((("Booked " + t7) + ", ") + t8) + " left");
        return new ResultʹOwnedʹUnrestricted_Of_String_And_String(true, "Standard.String", ((object)text));
    }
    public static void Show(int requested)
    {
        ResultʹOwnedʹUnrestricted_Of_String_And_String outcome = Program.Confirm(5, requested);
        string text = default(string);
        text = ((string)outcome.Payload);
        if (true)
        {
            if (outcome.Success)
            {
                Console.WriteLine(text);
                return;
            }
            Console.WriteLine(("Declined: " + text));
        }
    }
    public static void Main()
    {
        Program.Show(2);
        Program.Show(6);
        Program.Show(0);
    }
}
