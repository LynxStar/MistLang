#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[5];
        object five = ((object)t1);
        object t2 = five;
        int[] t3 = default(int[]);
        if (((((object)t2) is int[]) && (((int[])((object)t2)).Length == 3)))
        {
            t3 = ((int[])((object)t2));
        }
        int[] three = t3;
        Console.WriteLine(MistText.Format(((object)(three is null))));
        int[] t14 = new int[3];
        object pair = ((object)new System.ValueTuple<int[], string>(t14, "label"));
        object t16 = pair;
        System.Nullable<System.ValueTuple<int[], string>> t17 = default(System.Nullable<System.ValueTuple<int[], string>>);
        bool t19;
        if ((((object)t16) is System.ValueTuple<int[], string>))
        {
            System.ValueTuple<int[], string> t20 = ((System.ValueTuple<int[], string>)((object)t16));
            t19 = (t20.Item1.Length == 3);
        }
        else
        {
            t19 = false;
        }
        if (t19)
        {
            t17 = new System.Nullable<System.ValueTuple<int[], string>>(((System.ValueTuple<int[], string>)((object)t16)));
        }
        System.Nullable<System.ValueTuple<int[], string>> found = t17;
        System.ValueTuple<int[], string> labelled = default(System.ValueTuple<int[], string>);
        {
            System.Nullable<System.ValueTuple<int[], string>> t26 = found;
            bool t27 = t26.HasValue;
            if (t27)
            {
                labelled = t26.Value;
                string t29 = labelled.Item2;
                string t32 = MistText.Format(labelled.Item1.Length);
                Console.WriteLine(((t29 + ": ") + t32));
            }
        }
    }
}
