using Standard;

namespace Enums;

public readonly struct Permission : System.IEquatable<Permission>
{
    private byte numberλ { get; init; }

    public static readonly Permission Read = new Permission { numberλ = 0 };
    public static readonly Permission Write = new Permission { numberλ = 1 };
    public static readonly Permission Execute = new Permission { numberλ = 2 };

    private static readonly string ReadλHeld = "Read";
    private static readonly string WriteλHeld = "Write";
    private static readonly string ExecuteλHeld = "Execute";

    public string Value => numberλ switch
    {
        1 => Enums.Permission.WriteλHeld,
        2 => Enums.Permission.ExecuteλHeld,
        _ => Enums.Permission.ReadλHeld,
    };

    public static implicit operator string(Permission e) => e.Value;

    public static explicit operator Permission?(string value)
    {
        if(Equals(value, Enums.Permission.ReadλHeld)) return Enums.Permission.Read;
        if(Equals(value, Enums.Permission.WriteλHeld)) return Enums.Permission.Write;
        if(Equals(value, Enums.Permission.ExecuteλHeld)) return Enums.Permission.Execute;
        return null;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    public Permission(string value) => this = (Permission?)value ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'Permission'.");

    public bool Equals(Permission other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is Permission variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(Permission left, Permission right) => left.Equals(right);

    public static bool operator !=(Permission left, Permission right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Write",
        2 => "Execute",
        _ => "Read",
    };
}

public readonly struct Environment : System.IEquatable<Environment>
{
    private byte numberλ { get; init; }

    public static readonly Environment Development = new Environment { numberλ = 0 };
    public static readonly Environment Staging = new Environment { numberλ = 1 };
    public static readonly Environment Production = new Environment { numberλ = 2 };

    private static readonly string DevelopmentλHeld = "dev";
    private static readonly string StagingλHeld = "Staging";
    private static readonly string ProductionλHeld = "prod";

    public string Value => numberλ switch
    {
        1 => Enums.Environment.StagingλHeld,
        2 => Enums.Environment.ProductionλHeld,
        _ => Enums.Environment.DevelopmentλHeld,
    };

    public static implicit operator string(Environment e) => e.Value;

    public static explicit operator Environment?(string value)
    {
        if(Equals(value, Enums.Environment.DevelopmentλHeld)) return Enums.Environment.Development;
        if(Equals(value, Enums.Environment.StagingλHeld)) return Enums.Environment.Staging;
        if(Equals(value, Enums.Environment.ProductionλHeld)) return Enums.Environment.Production;
        return null;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    public Environment(string value) => this = (Environment?)value ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'Environment'.");

    public bool Equals(Environment other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is Environment variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(Environment left, Environment right) => left.Equals(right);

    public static bool operator !=(Environment left, Environment right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Staging",
        2 => "Production",
        _ => "Development",
    };
}

public class Program
{
    public static void Main()
    {
        string perm = Enums.Permission.Read;
        System.Console.WriteLine(perm);
        string env = Enums.Environment.Staging;
        System.Console.WriteLine(env);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
