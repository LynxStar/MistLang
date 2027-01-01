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
        int[] both = numbers[new System.Range(new System.Index(1, false), new System.Index(4, false))];
        int[] startOnly = numbers[new System.Range(new System.Index(2, false), new System.Index(0, true))];
        int[] t10 = numbers;
        System.Index t11 = new System.Index(2, false);
        int[] endOnly = t10[new System.Range(new System.Index(0, false), t11)];
        int[] full = numbers[new System.Range(new System.Index(0, false), new System.Index(0, true))];
        Console.WriteLine(("both=" + MistText.Format(both.Length)));
        Console.WriteLine(("startOnly=" + MistText.Format(startOnly.Length)));
        Console.WriteLine(("endOnly=" + MistText.Format(endOnly.Length)));
        Console.WriteLine(("full=" + MistText.Format(full.Length)));
        return 0;
    }
}
