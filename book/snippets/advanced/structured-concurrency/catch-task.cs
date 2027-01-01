#nullable enable annotations
using Console = System.Console;
namespace CatchTaskExample;
public class Program
{
    public static async System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted_Of_Int32_And_Error> DelaySafely(int milliseconds)
    {
        System.Func<int, System.Threading.Tasks.Task> t2 = (int milliseconds_1) =>
        {
            return System.Threading.Tasks.Task.Delay(milliseconds_1);
        };
        int t3 = milliseconds;
        ResultʹOwnedʹUnrestricted_Of_Void_And_Exception t5 = await new System.Func<System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted_Of_Void_And_Exception>>(async () =>
        {
            try
            {
                await t2(t3);
                return new ResultʹOwnedʹUnrestricted_Of_Void_And_Exception(true, default(string), default(object));
            }
            catch (System.Exception error)
            {
                return new ResultʹOwnedʹUnrestricted_Of_Void_And_Exception(false, default(string), error);
            }
        })();
        if (t5.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(false, "Standard.Error", ((object)((Standard.Error)((System.Exception)t5.Payload))));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(true, "Standard.Int32", ((object)1));
    }
    public static async System.Threading.Tasks.Task Main()
    {
        int value = default(int);
        Standard.Error error = default(Standard.Error);
        ResultʹOwnedʹUnrestricted_Of_Int32_And_Error t1 = await Program.DelaySafely(0);
        Union_Error_Int32 t2 = new Union_Error_Int32(t1.Tag, t1.Payload);
        string t3;
        bool t4 = (t2.Payload is int);
        if (t4)
        {
            value = ((int)t2.Payload);
            t3 = ("completed=" + MistText.Format(value));
        }
        else
        {
            bool t8 = (t2.Payload is Standard.Error);
            if (t8)
            {
                error = ((Standard.Error)t2.Payload);
                t3 = error.__storage_Message;
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        Console.WriteLine(t3);
    }
}
