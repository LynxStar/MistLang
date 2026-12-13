using global::Standard;

namespace Snippet;

public class Outer
{
    public static void Demo()
    {
        global::System.Console.WriteLine(global::Snippet.Outer.Inner.Hello());
        global::System.Console.WriteLine($"Status.Active = {(global::Snippet.Outer.Status.Active)}");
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

    public sealed record class Status(string Value)
    {
        public static readonly Status Active = new Status("active");
        public static readonly Status Inactive = new Status("inactive");

        public static implicit operator string(Status e) => e.Value;

        public static explicit operator Status?(string value)
        {
            if(Equals(value, global::Snippet.Outer.Status.Active.Value)) return global::Snippet.Outer.Status.Active;
            if(Equals(value, global::Snippet.Outer.Status.Inactive.Value)) return global::Snippet.Outer.Status.Inactive;
            return null;
        }

        public override string ToString()
        {
            if(ReferenceEquals(this, global::Snippet.Outer.Status.Active)) return "Active";
            if(ReferenceEquals(this, global::Snippet.Outer.Status.Inactive)) return "Inactive";
            return Value.ToString()!;
        }
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::Snippet.Outer.Inner.Hello());
        global::Snippet.Outer.Demo();
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
