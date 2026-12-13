using global::Standard;

namespace Enums;

public sealed record class Permission(string Value)
{
    public static readonly Permission Read = new Permission("Read");
    public static readonly Permission Write = new Permission("Write");
    public static readonly Permission Execute = new Permission("Execute");

    public static implicit operator string(Permission e) => e.Value;

    public static explicit operator Permission?(string value)
    {
        if(Equals(value, global::Enums.Permission.Read.Value)) return global::Enums.Permission.Read;
        if(Equals(value, global::Enums.Permission.Write.Value)) return global::Enums.Permission.Write;
        if(Equals(value, global::Enums.Permission.Execute.Value)) return global::Enums.Permission.Execute;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Enums.Permission.Read)) return "Read";
        if(ReferenceEquals(this, global::Enums.Permission.Write)) return "Write";
        if(ReferenceEquals(this, global::Enums.Permission.Execute)) return "Execute";
        return Value.ToString()!;
    }
}

public sealed record class Environment(string Value)
{
    public static readonly Environment Development = new Environment("dev");
    public static readonly Environment Staging = new Environment("Staging");
    public static readonly Environment Production = new Environment("prod");

    public static implicit operator string(Environment e) => e.Value;

    public static explicit operator Environment?(string value)
    {
        if(Equals(value, global::Enums.Environment.Development.Value)) return global::Enums.Environment.Development;
        if(Equals(value, global::Enums.Environment.Staging.Value)) return global::Enums.Environment.Staging;
        if(Equals(value, global::Enums.Environment.Production.Value)) return global::Enums.Environment.Production;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Enums.Environment.Development)) return "Development";
        if(ReferenceEquals(this, global::Enums.Environment.Staging)) return "Staging";
        if(ReferenceEquals(this, global::Enums.Environment.Production)) return "Production";
        return Value.ToString()!;
    }
}

public class Program
{
    public static void Main()
    {
        string perm = global::Enums.Permission.Read;
        global::System.Console.WriteLine(perm);
        string env = global::Enums.Environment.Staging;
        global::System.Console.WriteLine(env);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
