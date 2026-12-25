using Standard;

namespace StampableDefaults;

public enum Mode : byte
{
    Active = 0,
    Idle = 1,
    Paused = 2,
}

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct Port : IClonable<Port>
{
    public readonly ushort Value;

    public Port(ushort value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Port(ushort p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Port __FromParts(ushort p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Port(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public Port Clone()
        => new Port(Value);

    public static implicit operator int(Port value)
        => (int)(value.Value);

    public static implicit operator uint(Port value)
        => (uint)(value.Value);

    public static implicit operator long(Port value)
        => (long)(value.Value);

    public static implicit operator ulong(Port value)
        => (ulong)(value.Value);

    public static implicit operator float(Port value)
        => (float)(value.Value);

    public static implicit operator double(Port value)
        => (double)(value.Value);

    public static implicit operator decimal(Port value)
        => (decimal)(value.Value);

    public static implicit operator ushort(Port value)
        => value.Value;

    public static explicit operator Port(ushort value)
        => new Port(value);

    public static Port operator +(Port a, Port b)
        => new Port(((ushort)((a.Value + b.Value))));

    public static Port operator -(Port a, Port b)
        => new Port(((ushort)((a.Value - b.Value))));

    public static Port operator *(Port a, Port b)
        => new Port(((ushort)((a.Value * b.Value))));

    public static ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError operator /(Port a, Port b)
    {
        var checkedResult = ResultArithmetic.DivideCheckedUInt16(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError.Success(new Port(checkedResult.Value.AsUInt16));
    }

    public static ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError operator %(Port a, Port b)
    {
        var checkedResult = ResultArithmetic.RemainderCheckedUInt16(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__StampableDefaults_Port__Standard_DivisionError.Success(new Port(checkedResult.Value.AsUInt16));
    }

    public static bool operator <(Port a, Port b)
        => (a.Value < b.Value);

    public static bool operator >(Port a, Port b)
        => (a.Value > b.Value);

    public static bool operator <=(Port a, Port b)
        => (a.Value <= b.Value);

    public static bool operator >=(Port a, Port b)
        => (a.Value >= b.Value);

    public static bool operator ==(Port a, Port b)
        => (a.Value == b.Value);

    public static bool operator !=(Port a, Port b)
        => (a.Value != b.Value);
}
#pragma warning restore CS0660, CS0661

public class Program
{
    private static T First<T>()
        where T : unmanaged
    {
        T[] items = MistStamp.Array(new T[4]);
        return items[0];
    }

    public static void Main(string[] args)
    {
        Mode[] modes = MistStamp.Array(new Mode[2], Mode.Idle);
        int[] levels = new int[2];
        Port[] ports = new Port[2];
        System.Console.WriteLine(System.FormattableString.Invariant($"{modes[1]}, {levels[1]}, {ports[1].Value}"));
        System.Console.WriteLine(First<Mode>().ToString());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
