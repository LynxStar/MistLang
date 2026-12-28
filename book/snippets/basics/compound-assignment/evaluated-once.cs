#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[3];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        int[] items = t1;
        Picker picker = new Picker();
        int[] t2 = items;
        int t4 = picker.Next();
        int t6 = (t2[t4] + 5);
        t2[t4] = t6;
        int[] t7 = items;
        int t9 = picker.Next();
        int t11 = (t7[t9] * 3);
        t7[t9] = t11;
        string t14 = MistText.Format(items[0]);
        string t17 = MistText.Format(items[1]);
        string t20 = MistText.Format(items[2]);
        string t22 = MistText.Format(picker.Calls);
        Console.WriteLine((((((((t14 + ", ") + t17) + ", ") + t20) + "; Next ran ") + t22) + " times"));
        Picker order = new Picker();
        int[] t30 = items;
        Picker t31 = order;
        int t32 = ((int)2);
        int t33 = t31.Logged("index", t32);
        int t37 = (t30[t33] + order.Logged("value", 100));
        t30[t33] = t37;
        string t38 = order.Log;
        string t41 = MistText.Format(items[2]);
        Console.WriteLine(((t38 + "-> items[2] is ") + t41));
    }
}

#nullable enable annotations
namespace Snippet;
public class Picker
{
    public int Calls;
    public string Log = Picker.Initialize_Log();
    public int Next()
    {
        int t2 = (this.Calls + 1);
        this.Calls = t2;
        int next = (this.Calls - 1);
        int slot = default(int);
        {
            int t4 = next;
            bool t8;
            if (((t4 >= 0) && (t4 < 3)))
            {
                slot = t4;
                t8 = true;
            }
            else
            {
                t8 = false;
            }
            if (t8)
            {
                return slot;
            }
        }
        int t10 = ((int)0);
        return t10;
    }
    public int Logged(string step, int result)
    {
        string t4 = (this.Log + (step + " "));
        this.Log = t4;
        return result;
    }
    internal static string Initialize_Log()
    {
        return "";
    }
}
