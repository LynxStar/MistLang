#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine(Outer.Inner.Hello());
        Outer.Demo();
    }
}

#nullable enable annotations
using Console = System.Console;
using HashCode = System.HashCode;
namespace Snippet;
public class Outer
{
    public static void Demo()
    {
        Console.WriteLine(Outer.Inner.Hello());
        Console.WriteLine(("Status.Active = " + MistText.Format(Outer.Status.Active)));
    }
    public class Inner
    {
        public static string Hello()
        {
            return "Outer.Inner";
        }
    }
    public readonly struct Status
    {
        internal readonly byte __position;
        public static readonly Outer.Status Active = new Outer.Status(0, true);
        public static readonly Outer.Status Inactive = new Outer.Status(1, true);
        private static readonly string __payload0 = Outer.Status.Initialize_Active();
        private static readonly string __payload1 = Outer.Status.Initialize_Inactive();
        internal static string Initialize_Active()
        {
            return "active";
        }
        internal static string Initialize_Inactive()
        {
            return "inactive";
        }
        private Status(byte tag, bool __1)
        {
            this.__position = tag;
        }
        public string Value
        {
            get
            {
                if ((this.__position == 0))
                {
                    return Outer.Status.__payload0;
                }
                if ((this.__position == 1))
                {
                    return Outer.Status.__payload1;
                }
                throw new System.InvalidOperationException();
            }
        }
        public override string ToString()
        {
            if ((this.__position == 0))
            {
                return "Active";
            }
            if ((this.__position == 1))
            {
                return "Inactive";
            }
            throw new System.InvalidOperationException();
        }
        public override bool Equals(object other)
        {
            return ((other is Outer.Status) && ((this.__position == ((Outer.Status)other).__position) || object.Equals(this.Value, ((Outer.Status)other).Value)));
        }
        public override int GetHashCode()
        {
            return HashCode.Combine(this.Value);
        }
        public static implicit operator string(Outer.Status member)
        {
            return member.Value;
        }
        [System.Text.Json.Serialization.JsonConstructor]
        public Status(string value)
        {
            if (object.Equals(value, Outer.Status.__payload0))
            {
                this = Outer.Status.Active;
                return;
            }
            if (object.Equals(value, Outer.Status.__payload1))
            {
                this = Outer.Status.Inactive;
                return;
            }
            throw new System.Text.Json.JsonException();
        }
    }
}
