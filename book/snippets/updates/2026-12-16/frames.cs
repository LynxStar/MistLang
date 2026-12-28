#nullable enable annotations
using Console = System.Console;
namespace FrameExample;
public class Program
{
    public static int[] Readings(int count)
    {
        int t1 = count;
        System.Func<int, int> t4 = (int i) =>
        {
            return (i + 1);
        };
        int[] t5 = new int[t1];
        int index = 0;
        while ((index < t1))
        {
            int t7 = t4(index);
            t5[index] = t7;
            index = (index + 1);
        }
        return t5;
    }
    public static void Copy(int[] source, int[] target, int N)
    {
        int i = 0;
        while ((i < N))
        {
            {
                int[] t4 = target;
                int t5 = i;
                int t8 = source[i];
                t4[t5] = t8;
            }
            i = (i + 1);
        }
    }
    public static void Process(int count)
    {
        if (((count < 1) || (count > 4096)))
        {
            Console.WriteLine("Invalid frame size");
            return;
        }
        int t7 = count;
        int t6 = t7;
        int[] input = Program.Readings(t7);
        int[] output = new int[count];
        int[] t10 = input;
        int t9 = t10.Length;
        Program.Copy(t10, output, t9);
        int last = output[(count - 1)];
        Console.WriteLine(("Last reading: " + MistText.Format(last)));
    }
    public static void CopyIfEqual(int n, int m)
    {
        int t2 = n;
        int t1 = t2;
        int[] input = Program.Readings(t2);
        int[] output = new int[m];
        if ((n == m))
        {
            int[] t8 = input;
            int t7 = t8.Length;
            Program.Copy(t8, output, t7);
            Console.WriteLine((("Copied " + MistText.Format(n)) + " readings"));
        }
    }
    public static void Show(Frame_Of_Runtime_Int32 frame)
    {
        Console.WriteLine(("Size " + MistText.Format(frame.__value_FrameExample_Frame___N)));
        if ((frame.__value_FrameExample_Frame___N == 4))
        {
            Frame_Of_Runtime_Int32 four = frame;
            int channels = four.Samples.Length;
            Console.WriteLine(("Channels: " + MistText.Format(channels)));
        }
    }
    public static void Capture(int count)
    {
        Frame_Of_Runtime_Int32 frame = new Frame_Of_Runtime_Int32(count);
        Program.Show(frame);
    }
    public static void Main()
    {
        Program.Process(3);
        Program.Process(120);
        Program.Process(0);
        int t1 = ((int)3);
        int t2 = ((int)3);
        Program.CopyIfEqual(t1, t2);
        int t3 = ((int)3);
        int t4 = ((int)5);
        Program.CopyIfEqual(t3, t4);
        int t5 = ((int)4);
        Program.Capture(t5);
        int t6 = ((int)120);
        Program.Capture(t6);
    }
}

#nullable enable annotations
namespace FrameExample;
public class Frame_Of_Runtime_Int32
{
    public int[] Samples;
    internal int __value_FrameExample_Frame___N;
    internal static int[] Initialize_Samples(int N)
    {
        int[] t1 = new int[N];
        return t1;
    }
    public Frame_Of_Runtime_Int32(int N)
    {
        this.__value_FrameExample_Frame___N = N;
        int[] t1 = Frame_Of_Runtime_Int32.Initialize_Samples(N);
        this.Samples = t1;
    }
}
