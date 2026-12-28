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
        int[] slice = numbers[new System.Range(new System.Index(1, false), new System.Index(4, false))];
        Console.WriteLine(("length=" + MistText.Format(slice.Length)));
        Console.WriteLine(("first=" + MistText.Format(slice[0])));
        Console.WriteLine(("last=" + MistText.Format(slice[new System.Index(1, true)])));
        slice[0] = 999;
        Console.WriteLine(("sliceMutated=" + MistText.Format(slice[0])));
        Console.WriteLine(("sourceUnchanged=" + MistText.Format(numbers[1])));
        return 0;
    }
}
