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
        System.Index fromEnd = new System.Index(2, true);
        Console.WriteLine(("valueAtStored=" + MistText.Format(numbers[fromEnd])));
        System.Range window = new System.Range(new System.Index(0, false), new System.Index(2, false));
        int[] slice = numbers[window];
        Console.WriteLine(("slice0=" + MistText.Format(slice[0])));
        Console.WriteLine(("slice1=" + MistText.Format(slice[1])));
        return 0;
    }
}
