using Standard;
using System;
using System.IO;

namespace CatchBoundaryExample;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error Read(string path)
    {
        var __e1 = ((Func<(Func<string, string>, string), ResultʹOwnedʹUnrestricted__Standard_String__System_Exception>)((__e2) =>
{
    try
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Success(__e2.Item1(__e2.Item2));
    }
    catch (Exception __e3)
    {
        return ResultʹOwnedʹUnrestricted__Standard_String__System_Exception.Failure(__e3);
    }
}
))((File.ReadAllText, path));
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Failure(((Error)(__e1.Value.AsException)));
        }
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Success(__e1.Value.AsString);
    }

    public static void Main()
    {
        Console.WriteLine(Read("").Value switch { { AsStringOrNull: string text } => text, { AsErrorOrNull: Error error } when new bool?(true).GetValueOrDefault() && error.GetOriginalException() is Exception original => original.GetType().Name, { AsErrorOrNull: Error error } => error.Message });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
