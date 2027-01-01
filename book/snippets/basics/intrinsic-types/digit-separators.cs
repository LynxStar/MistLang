#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int million = 1000000;
        long cardNumber = 1234567890123456L;
        int hexColor = 16753920;
        int bits = 61605;
        string t1 = MistText.Format(million);
        string t2 = MistText.Format(hexColor);
        string t3 = MistText.Format(bits);
        Console.WriteLine(((((("million=" + t1) + ", hex=") + t2) + ", bits=") + t3));
        return 0;
    }
}
