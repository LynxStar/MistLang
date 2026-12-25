using Standard;

namespace ResultCleanupExample;

public class Connection
{
    public int Id;

    public Connection(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"closed {this.Id}"));
    }
}

public class Program
{
    public static Result__ResultCleanupExample_Connection__Standard_String Open(int id)
    {
        if (id < 0)
        {
            return Result__ResultCleanupExample_Connection__Standard_String.Failure("cannot connect");
        }
        return Result__ResultCleanupExample_Connection__Standard_String.Success(new Connection(id));
    }

    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String Copy(int from, int to)
    {
        Result__ResultCleanupExample_Connection__Standard_String __e1 = default!;
        var __e2 = false;
        try
        {
            var __e3 = MistOwnership.Taken(__e1 = Open(from), ref __e2);
            if (!__e3.IsSuccess)
            {
                return MistOwnership.Handed(ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Failure(__e3.Value.AsString), ref __e2);
            }
            Connection source = MistOwnership.Handed(__e3.Value.AsConnection, ref __e2);
            try
            {
                Result__ResultCleanupExample_Connection__Standard_String __e4 = default!;
                var __e5 = false;
                try
                {
                    var __e6 = MistOwnership.Taken(__e4 = Open(to), ref __e5);
                    if (!__e6.IsSuccess)
                    {
                        return MistOwnership.Handed(ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Failure(__e6.Value.AsString), ref __e5);
                    }
                    Connection target = MistOwnership.Handed(__e6.Value.AsConnection, ref __e5);
                    try
                    {
                        System.Console.WriteLine(System.FormattableString.Invariant($"copied {source.Id} to {target.Id}"));
                        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Success(1);
                    }
                    finally
                    {
                        target.Drop();
                    }
                }
                finally
                {
                    if (__e5)
                    {
                        __e4.Drop();
                    }
                }
            }
            finally
            {
                source.Drop();
            }
        }
        finally
        {
            if (__e2)
            {
                __e1.Drop();
            }
        }
    }

    public static void Main()
    {
        Copy(1, 2);
        Copy(3, -1);
        MistOwnership.Ended(Open(4), static __e7 => { __e7.Drop(); });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
