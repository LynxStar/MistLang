using Standard;

namespace FrameExample;

public class Frame
{
    public int[] Samples;
    public readonly int __N;

    public Frame(int __N)
    {
        this.__N = __N;
        this.Samples = new int[__N];
    }

    public static Frame __CreateDefault(int __N)
    {
        return new Frame(__N);
    }
}

public class Program
{
    public static int[] Readings(int count)
    {
        return MistArray.Generate<int>(count, (int i) => i + 1);
    }

    public static void Copy(int __N, int[] source, int[] target)
    {
        for (int i = 0; i < __N; i++)
        {
            target[i] = source[i];
        }
    }

    public static void Process(int count)
    {
        if (count < 1 || count > 4096)
        {
            System.Console.WriteLine("Invalid frame size");
            return;
        }
        int[] input = Readings(count);
        int[] output = new int[count];
        Copy(input.Length, input, output);
        int last = output[count - 1];
        System.Console.WriteLine(System.FormattableString.Invariant($"Last reading: {last}"));
    }

    public static void CopyIfEqual(int n, int m)
    {
        int[] input = Readings(n);
        int[] output = new int[m];
        if (n == m)
        {
            Copy(input.Length, input, output);
            System.Console.WriteLine(System.FormattableString.Invariant($"Copied {n} readings"));
        }
    }

    public static void Show(Frame frame)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"Size {frame.__N}"));
        if (frame.__N == 4)
        {
            Frame four = frame;
            int channels = four.Samples.Length;
            System.Console.WriteLine(System.FormattableString.Invariant($"Channels: {channels}"));
        }
    }

    public static void Capture(int count)
    {
        Frame frame = new Frame(count);
        Show(frame);
    }

    public static void Main()
    {
        Process(3);
        Process(120);
        Process(0);
        CopyIfEqual(3, 3);
        CopyIfEqual(3, 5);
        Capture(4);
        Capture(120);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
