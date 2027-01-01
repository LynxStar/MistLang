#nullable enable annotations
using Console = System.Console;
namespace Enums;
public class Program
{
    public static void Main()
    {
        Permission t1 = Permission.Read;
        string perm = t1.Value;
        Console.WriteLine(perm);
        Environment t3 = Environment.Staging;
        string env = t3.Value;
        Console.WriteLine(env);
    }
}

#nullable enable annotations
using HashCode = System.HashCode;
namespace Enums;
public readonly struct Permission
{
    internal readonly byte __position;
    public static readonly Permission Read = new Permission(0, true);
    public static readonly Permission Write = new Permission(1, true);
    public static readonly Permission Execute = new Permission(2, true);
    private static readonly string __payload0 = Enums.Permission.Initialize_Read();
    private static readonly string __payload1 = Enums.Permission.Initialize_Write();
    private static readonly string __payload2 = Enums.Permission.Initialize_Execute();
    internal static string Initialize_Read()
    {
        return "Read";
    }
    internal static string Initialize_Write()
    {
        return "Write";
    }
    internal static string Initialize_Execute()
    {
        return "Execute";
    }
    private Permission(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public string Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Enums.Permission.__payload0;
            }
            if ((this.__position == 1))
            {
                return Enums.Permission.__payload1;
            }
            if ((this.__position == 2))
            {
                return Enums.Permission.__payload2;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "Read";
        }
        if ((this.__position == 1))
        {
            return "Write";
        }
        if ((this.__position == 2))
        {
            return "Execute";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is Permission) && ((this.__position == ((Permission)other).__position) || object.Equals(this.Value, ((Permission)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator string(Permission member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public Permission(string value)
    {
        if (object.Equals(value, Enums.Permission.__payload0))
        {
            this = Enums.Permission.Read;
            return;
        }
        if (object.Equals(value, Enums.Permission.__payload1))
        {
            this = Enums.Permission.Write;
            return;
        }
        if (object.Equals(value, Enums.Permission.__payload2))
        {
            this = Enums.Permission.Execute;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}

#nullable enable annotations
using HashCode = System.HashCode;
namespace Enums;
public readonly struct Environment
{
    internal readonly byte __position;
    public static readonly Environment Development = new Environment(0, true);
    public static readonly Environment Staging = new Environment(1, true);
    public static readonly Environment Production = new Environment(2, true);
    private static readonly string __payload0 = Enums.Environment.Initialize_Development();
    private static readonly string __payload1 = Enums.Environment.Initialize_Staging();
    private static readonly string __payload2 = Enums.Environment.Initialize_Production();
    internal static string Initialize_Development()
    {
        return "dev";
    }
    internal static string Initialize_Staging()
    {
        return "Staging";
    }
    internal static string Initialize_Production()
    {
        return "prod";
    }
    private Environment(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public string Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Enums.Environment.__payload0;
            }
            if ((this.__position == 1))
            {
                return Enums.Environment.__payload1;
            }
            if ((this.__position == 2))
            {
                return Enums.Environment.__payload2;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "Development";
        }
        if ((this.__position == 1))
        {
            return "Staging";
        }
        if ((this.__position == 2))
        {
            return "Production";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is Environment) && ((this.__position == ((Environment)other).__position) || object.Equals(this.Value, ((Environment)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator string(Environment member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public Environment(string value)
    {
        if (object.Equals(value, Enums.Environment.__payload0))
        {
            this = Enums.Environment.Development;
            return;
        }
        if (object.Equals(value, Enums.Environment.__payload1))
        {
            this = Enums.Environment.Staging;
            return;
        }
        if (object.Equals(value, Enums.Environment.__payload2))
        {
            this = Enums.Environment.Production;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}
