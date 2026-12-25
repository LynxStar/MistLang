using Standard;

namespace Snippet;

public class Outer
{
    public static void Demo()
    {
        System.Console.WriteLine(Outer.Inner.Hello());
        System.Console.WriteLine($"Status.Active = {Outer.Status.Active}");
    }

    public Outer()
    {
    }

    public static Outer __CreateDefault()
    {
        return new Outer();
    }

    public class Inner
    {
        public static string Hello()
        {
            return "Outer.Inner";
        }

        public Inner()
        {
        }

        public static Inner __CreateDefault()
        {
            return new Inner();
        }
    }

    public readonly struct Status : System.IEquatable<Status>
    {
        private byte numberλ { get; init; }

        public static readonly Status Active = new Status { numberλ = 0 };
        public static readonly Status Inactive = new Status { numberλ = 1 };

        private static readonly string ActiveλHeld = "active";
        private static readonly string InactiveλHeld = "inactive";

        public string Value => numberλ switch
        {
            1 => Outer.Status.InactiveλHeld,
            _ => Outer.Status.ActiveλHeld,
        };

        public static implicit operator string(Status e) => e.Value;

        public static explicit operator Status?(string value)
        {
            if(Equals(value, Outer.Status.ActiveλHeld)) return Outer.Status.Active;
            if(Equals(value, Outer.Status.InactiveλHeld)) return Outer.Status.Inactive;
            return null;
        }

        [System.Text.Json.Serialization.JsonConstructor]
        public Status(string value) => this = (Status?)value ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'Status'.");

        public bool Equals(Status other) => numberλ == other.numberλ;

        public override bool Equals(object? other) => other is Status variant && Equals(variant);

        public override int GetHashCode() => numberλ.GetHashCode();

        public static bool operator ==(Status left, Status right) => left.Equals(right);

        public static bool operator !=(Status left, Status right) => !left.Equals(right);

        public override string ToString() => numberλ switch
        {
            1 => "Inactive",
            _ => "Active",
        };
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        System.Console.WriteLine(Outer.Inner.Hello());
        Outer.Demo();
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
