using Standard;
using System;
using System.IO;

namespace CatchBoundaryExample;

public class Program
{
    public static Result__Standard_String__Standard_Error Read(string path)
    {
        var __e1 = (((Func<(Func<string, string>, string), Result__Standard_String__System_Exception>)((__e2) =>
{
    try
    {
        return Result__Standard_String__System_Exception.Success(__e2.Item1(__e2.Item2));
    }
    catch (Exception __e3)
    {
        return Result__Standard_String__System_Exception.Failure(__e3);
    }
}
))((File.ReadAllText, path))).Inspect();
        if (__e1.IsTuple_2_Boolean_Exception)
        {
            return Result__Standard_String__Standard_Error.Failure(((ExceptionError)(__e1.AsTuple_2_Boolean_Exception.Item2)));
        }
        return Result__Standard_String__Standard_Error.Success(__e1.AsTuple_2_Boolean_String.Item2);
    }

    public static void Main()
    {
        Console.WriteLine(Read("").Inspect() switch { { AsTuple_2_Boolean_StringOrNull: (true, var text) } => text, { AsTuple_2_Boolean_ErrorOrNull: (false, var error) } => error.Message, var _ => "unreachable" });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
