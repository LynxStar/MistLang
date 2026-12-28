#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int[] t1 = new int[5];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        t1[3] = 40;
        t1[4] = 50;
        int[] numbers = t1;
        int[] trimmed = numbers[new System.Range(new System.Index(1, false), new System.Index(1, true))];
        int[] lastThree = numbers[new System.Range(new System.Index(3, true), new System.Index(0, true))];
        Console.WriteLine(("trimmed=" + MistText.Format(trimmed.Length)));
        Console.WriteLine(("trimmedFirst=" + MistText.Format(trimmed[0])));
        Console.WriteLine(("lastThree=" + MistText.Format(lastThree.Length)));
        Console.WriteLine(("lastThreeFirst=" + MistText.Format(lastThree[0])));
        return 0;
    }
}
