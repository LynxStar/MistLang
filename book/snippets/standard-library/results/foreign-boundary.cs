using Standard;
using System;
using System.IO;
using System.Threading;

namespace ForeignBoundaryExample;

public class Program
{
    public static string PathFor(string name)
    {
        return Path.GetFullPath(name);
    }

    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error Read(string name)
    {
        var __e1 = ((Func<Func<string>, ResultʹOwnedʹUnrestricted__Standard_String__System_Exception>)((__e2) =>
{
    try
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Success(__e2());
    }
    catch (Exception __e3)
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Failure(__e3);
    }
}
))(() => File.ReadAllText(PathFor(name)));
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Failure(((Error)(__e1.Value.AsException)));
        }
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Success(__e1.Value.AsString);
    }

    public static async System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error> ReadUnless(string path, CancellationToken cancelled)
    {
        var __e4 = await ((Func<(Func<string, CancellationToken, System.Threading.Tasks.Task<string>>, string, CancellationToken), System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted__Standard_String__System_Exception>>)(async (__e5) =>
{
    try
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Success(await __e5.Item1(__e5.Item2, __e5.Item3));
    }
    catch (Exception __e6)
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Failure(__e6);
    }
}
))((File.ReadAllTextAsync, path, cancelled));
        if (!__e4.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Failure(((Error)(__e4.Value.AsException)));
        }
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Success(__e4.Value.AsString);
    }

    public static string Describe(ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error result)
    {
        return result.Value switch { { AsStringOrNull: string text } => text, { AsErrorOrNull: Error error } when new bool?(true).GetValueOrDefault() && error.GetOriginalException() is Exception original => original.GetType().Name, { AsErrorOrNull: Error error } => error.Message };
    }

    public static async System.Threading.Tasks.Task Main()
    {
        Console.WriteLine(Describe(Read("")));
        CancellationTokenSource source = new CancellationTokenSource();
        source.Cancel();
        Console.WriteLine(Describe(await ReadUnless("notes.txt", source.Token)));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
