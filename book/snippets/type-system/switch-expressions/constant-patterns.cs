#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int day = 3;
        int t1 = day;
        string dayName = ((t1 == 1) ? "Monday" : ((t1 == 2) ? "Tuesday" : ((t1 == 3) ? "Wednesday" : ((t1 == 4) ? "Thursday" : ((t1 == 5) ? "Friday" : "Weekend")))));
        string t8 = MistText.Format(day);
        string t9 = dayName;
        Console.WriteLine(((("Day " + t8) + " is ") + t9));
        string command = "quit";
        string t13 = command;
        string response = ((t13 == "start") ? "Starting..." : ((t13 == "stop") ? "Stopping..." : ((t13 == "quit") ? "Goodbye!" : "Unknown command")));
        string t19 = response;
        Console.WriteLine(((("Command '" + command) + "' => ") + t19));
        bool isActive = true;
        bool t23 = isActive;
        string t24;
        if ((t23 == true))
        {
            t24 = "Active";
        }
        else
        {
            if ((t23 == false))
            {
                t24 = "Inactive";
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        string status = t24;
        string t27 = MistText.Format(isActive);
        string t28 = status;
        Console.WriteLine(((("isActive=" + t27) + " => ") + t28));
    }
}
