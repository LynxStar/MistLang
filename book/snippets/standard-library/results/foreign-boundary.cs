#nullable enable annotations
using Console = System.Console;
namespace ForeignBoundaryExample;
public class Program
{
    public static string PathFor(string name)
    {
        return System.IO.Path.GetFullPath(name);
    }
    public static ResultʹOwnedʹUnrestricted_Of_String_And_Error Read(string name)
    {
        System.Func<string> t4 = () =>
        {
            return System.IO.File.ReadAllText(Program.PathFor(name));
        };
        ResultʹOwnedʹUnrestricted_Of_String_And_Exception t5 = new System.Func<ResultʹOwnedʹUnrestricted_Of_String_And_Exception>(() =>
        {
            try
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(true, default(string), t4());
            }
            catch (System.Exception error)
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(false, default(string), error);
            }
        })();
        if (t5.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(false, "Standard.Error", ((object)((Standard.Error)((System.Exception)t5.Payload))));
        }
        return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(true, "Standard.String", ((object)((string)t5.Payload)));
    }
    public static async System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted_Of_String_And_Error> ReadUnless(string path, System.Threading.CancellationToken cancelled)
    {
        System.Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<string>> t2 = (string path_1, System.Threading.CancellationToken cancellationToken) =>
        {
            return System.IO.File.ReadAllTextAsync(path_1, cancellationToken);
        };
        string t3 = path;
        System.Threading.CancellationToken t4 = cancelled;
        ResultʹOwnedʹUnrestricted_Of_String_And_Exception t6 = await new System.Func<System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted_Of_String_And_Exception>>(async () =>
        {
            try
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(true, default(string), (await t2(t3, t4)));
            }
            catch (System.Exception error)
            {
                return new ResultʹOwnedʹUnrestricted_Of_String_And_Exception(false, default(string), error);
            }
        })();
        if (t6.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(false, "Standard.Error", ((object)((Standard.Error)((System.Exception)t6.Payload))));
        }
        return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(true, "Standard.String", ((object)((string)t6.Payload)));
    }
    public static string Describe(ResultʹOwnedʹUnrestricted_Of_String_And_Error result)
    {
        string text = default(string);
        Standard.Error error = default(Standard.Error);
        System.Exception original = default(System.Exception);
        Standard.Error error_1 = default(Standard.Error);
        Union_Error_String t1 = new Union_Error_String(result.Tag, result.Payload);
        string t2;
        bool t3 = (t1.Payload is string);
        if (t3)
        {
            text = ((string)t1.Payload);
            t2 = text;
        }
        else
        {
            bool t5 = (t1.Payload is Standard.Error);
            if (t5)
            {
                error = ((Standard.Error)t1.Payload);
            }
            bool t7;
            if (t5)
            {
                System.Exception t8 = error.GetOriginalException();
                bool t9 = (t8 is not null);
                if (t9)
                {
                    original = t8;
                }
                t7 = t9;
            }
            else
            {
                t7 = false;
            }
            if (t7)
            {
                t2 = original.GetType().Name;
            }
            else
            {
                bool t14 = (t1.Payload is Standard.Error);
                if (t14)
                {
                    error_1 = ((Standard.Error)t1.Payload);
                    t2 = error_1.__storage_Message;
                }
                else
                {
                    throw new System.Diagnostics.UnreachableException();
                }
            }
        }
        return t2;
    }
    public static async System.Threading.Tasks.Task Main()
    {
        Console.WriteLine(Program.Describe(Program.Read("")));
        System.Threading.CancellationTokenSource source = new System.Threading.CancellationTokenSource();
        source.Cancel();
        ResultʹOwnedʹUnrestricted_Of_String_And_Error t5 = await Program.ReadUnless("notes.txt", source.Token);
        Console.WriteLine(Program.Describe(t5));
    }
}
