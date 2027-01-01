#nullable enable annotations
using Console = System.Console;
namespace ResultCleanupExample;
public class Program
{
    public static Result_Of_ResultCleanupExample_Connection_And_String Open(int id)
    {
        if ((id < 0))
        {
            return new Result_Of_ResultCleanupExample_Connection_And_String(false, "Standard.String", ((object)"cannot connect"));
        }
        return new Result_Of_ResultCleanupExample_Connection_And_String(true, "ResultCleanupExample.Connection", ((object)new Connection(id)));
    }
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_String Copy(int from, int to)
    {
        Result_Of_ResultCleanupExample_Connection_And_String t1 = default(Result_Of_ResultCleanupExample_Connection_And_String);
        bool owns2 = false;
        try
        {
            t1 = Program.Open(from);
            owns2 = true;
            if (t1.Success)
            {
            }
            else
            {
                ResultʹOwnedʹUnrestricted_Of_Int32_And_String t9 = new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(false, "Standard.String", ((object)((string)t1.Payload)));
                owns2 = false;
                return t9;
            }
            Connection t10 = ((Connection)t1.Payload);
            owns2 = false;
            Connection source = t10;
            try
            {
                Result_Of_ResultCleanupExample_Connection_And_String t11 = default(Result_Of_ResultCleanupExample_Connection_And_String);
                bool owns12 = false;
                try
                {
                    t11 = Program.Open(to);
                    owns12 = true;
                    if (t11.Success)
                    {
                    }
                    else
                    {
                        ResultʹOwnedʹUnrestricted_Of_Int32_And_String t19 = new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(false, "Standard.String", ((object)((string)t11.Payload)));
                        owns12 = false;
                        return t19;
                    }
                    Connection t20 = ((Connection)t11.Payload);
                    owns12 = false;
                    Connection target = t20;
                    try
                    {
                        string t22 = MistText.Format(source.Id);
                        string t24 = MistText.Format(target.Id);
                        Console.WriteLine(((("copied " + t22) + " to ") + t24));
                        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_String(true, "Standard.Int32", ((object)1));
                    }
                    finally
                    {
                        target.Drop();
                    }
                }
                finally
                {
                    if (owns12)
                    {
                        if (t11.Success)
                        {
                            Connection t14 = ((Connection)t11.Payload);
                            t14.Drop();
                        }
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
            if (owns2)
            {
                if (t1.Success)
                {
                    Connection t4 = ((Connection)t1.Payload);
                    t4.Drop();
                }
            }
        }
    }
    public static void Main()
    {
        Program.Copy(1, 2);
        int t1 = unchecked(-(1));
        Program.Copy(3, t1);
        Result_Of_ResultCleanupExample_Connection_And_String t2 = Program.Open(4);
        if (t2.Success)
        {
            Connection t4 = ((Connection)t2.Payload);
            t4.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace ResultCleanupExample;
public class Connection
{
    public int Id;
    public Connection(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine(("closed " + MistText.Format(this.Id)));
    }
}
