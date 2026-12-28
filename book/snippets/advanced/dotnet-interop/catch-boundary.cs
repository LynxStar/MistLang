#nullable enable annotations
using Console = System.Console;
namespace CatchBoundaryExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_String_And_Error Read(string path)
    {
        System.Func<string, string> t2 = (string path_1) =>
        {
            return System.IO.File.ReadAllText(path_1);
        };
        string t3 = path;
        ResultʹOwnedʹUnrestricted_Of_String_And_Exception t4 = new System.Func<ResultʹOwnedʹUnrestricted_Of_String_And_Exception>(() =>
        {
            try
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(true, default(string), t2(t3));
            }
            catch (System.Exception error)
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(false, default(string), error);
            }
        })();
        if (t4.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(false, "Standard.Error", ((object)((Standard.Error)((System.Exception)t4.Payload))));
        }
        return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(true, "Standard.String", ((object)((string)t4.Payload)));
    }
    public static void Main()
    {
        string text = default(string);
        Standard.Error error = default(Standard.Error);
        System.Exception original = default(System.Exception);
        Standard.Error error_1 = default(Standard.Error);
        ResultʹOwnedʹUnrestricted_Of_String_And_Error t1 = Program.Read("");
        Union_Error_String t2 = new Union_Error_String(t1.Tag, t1.Payload);
        string t3;
        bool t4 = (t2.Payload is string);
        if (t4)
        {
            text = ((string)t2.Payload);
            t3 = text;
        }
        else
        {
            bool t6 = (t2.Payload is Standard.Error);
            if (t6)
            {
                error = ((Standard.Error)t2.Payload);
            }
            bool t8;
            if (t6)
            {
                System.Exception t9 = error.GetOriginalException();
                bool t10 = (t9 is not null);
                if (t10)
                {
                    original = t9;
                }
                t8 = t10;
            }
            else
            {
                t8 = false;
            }
            if (t8)
            {
                t3 = original.GetType().Name;
            }
            else
            {
                bool t15 = (t2.Payload is Standard.Error);
                if (t15)
                {
                    error_1 = ((Standard.Error)t2.Payload);
                    t3 = error_1.__storage_Message;
                }
                else
                {
                    throw new System.Diagnostics.UnreachableException();
                }
            }
        }
        Console.WriteLine(t3);
    }
}
