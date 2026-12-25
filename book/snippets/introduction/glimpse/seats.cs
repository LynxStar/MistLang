using Standard;

namespace Seats;

public class Seat
{
    public string Label;

    public Seat(string label)
    {
        this.Label = "";
        this.Label = label;
    }
}

public class Program
{
    public static void Main()
    {
        Seat[] row = MistArray.Generate<Seat>(6, (int i) => new Seat(System.FormattableString.Invariant($"A{i + 1}")));
        System.Console.WriteLine(row[5].Label);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
