#nullable enable annotations
using Console = System.Console;
namespace Seats;
public class Program
{
    public static void Main()
    {
        System.Func<int, Seat> t6 = (int i) =>
        {
            return new Seat(("A" + MistText.Format((i + 1))));
        };
        Seat[] t7 = new Seat[6];
        int index = 0;
        while ((index < 6))
        {
            Seat t9 = t6(index);
            t7[index] = t9;
            index = (index + 1);
        }
        Seat[] row = t7;
        Console.WriteLine(row[5].Label);
    }
}

#nullable enable annotations
namespace Seats;
public class Seat
{
    public string Label;
    public Seat(string label)
    {
        this.Label = label;
    }
}
