using Standard;

namespace PackedPermissions;

[System.Flags]
public enum Permission : ushort
{
    None = 0,
    Read = 1,
    Write = 2,
    Execute = 4,
    Delete = 8,
    All = 15,
    AllExceptDelete = 7,
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct State : System.IEquatable<State>
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 3, Pack = 1)]
    private struct ǀPackedBuffer0 { public byte First; }
    private ǀPackedBuffer0 ǀPackedBits0;
    private static bool ǀPackedCodec0Read(in byte first, long offset, bool natural = false)
    {
        return natural ? (Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 1) != 0) : (Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 1) != 0);
    }
    private static void ǀPackedCodec0Write(ref byte first, long offset, bool value)
    {
        var bits = (value ? 1UL : 0UL);
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref first, offset, 1, bits);
    }
    private static bool ǀPackedCodec0Equal(bool left, bool right) => left == right;
    private static int ǀPackedCodec0Hash(bool value)
    {
        return value.GetHashCode();
    }
    private static ulong ǀPackedCodec0Number(bool value) => ((value ? 1UL : 0UL) & 0x1UL);
    private static bool ǀPackedCodec0Valid(ulong number, int offset)
    {
        var bits = (number >> offset) & 0x1UL;
        return true;
    }
    internal static readonly Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<State, bool> ǀPackedAccess_5_Ready = new Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<State, bool>(
    static (ref State value) => ǀPackedCodec0Read(in value.ǀPackedBits0.First, 0),
    static (ref State value, bool part) => ǀPackedCodec0Write(ref System.Runtime.CompilerServices.Unsafe.AsRef(in value.ǀPackedBits0.First), 0, part));
    private static Permission ǀPackedCodec1Read(in byte first, long offset, bool natural = false)
    {
        return natural ? unchecked((Permission)(Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 16) & 0x0FUL)) : unchecked((Permission)(Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 16) & 0x0FUL));
    }
    private static void ǀPackedCodec1Write(ref byte first, long offset, Permission value)
    {
        var bits = unchecked((ulong)value);
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref first, offset, 16, bits);
    }
    private static bool ǀPackedCodec1Equal(Permission left, Permission right) => left == right;
    private static int ǀPackedCodec1Hash(Permission value)
    {
        return value.GetHashCode();
    }
    private static ulong ǀPackedCodec1Number(Permission value) => (unchecked((ulong)value) & 0x0FFFFUL);
    private static bool ǀPackedCodec1Valid(ulong number, int offset)
    {
        var bits = (number >> offset) & 0x0FFFFUL;
        return (bits & ~0x0FUL) == 0;
    }
    internal static readonly Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<State, Permission> ǀPackedAccess_6_Access = new Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<State, Permission>(
    static (ref State value) => ǀPackedCodec1Read(in value.ǀPackedBits0.First, 1),
    static (ref State value, Permission part) => ǀPackedCodec1Write(ref System.Runtime.CompilerServices.Unsafe.AsRef(in value.ǀPackedBits0.First), 1, part));
    internal static PackedPermissions.State ǀPackedCodecRead(in byte first, long offset, bool natural = false)
    {
        var value = default(PackedPermissions.State);
        value.Ready = ǀPackedCodec0Read(in first, offset + 0, natural);
        value.Access = ǀPackedCodec1Read(in first, offset + 1, natural);
        return value;
    }
    internal static void ǀPackedCodecWrite(ref byte first, long offset, PackedPermissions.State value)
    {
        ǀPackedCodec0Write(ref first, offset + 0, value.Ready);
        ǀPackedCodec1Write(ref first, offset + 1, value.Access);
    }
    internal static bool ǀPackedCodecEqual(PackedPermissions.State left, PackedPermissions.State right) => ǀPackedCodec0Equal(left.Ready, right.Ready) && ǀPackedCodec1Equal(left.Access, right.Access);
    internal static int ǀPackedCodecHash(PackedPermissions.State value)
    {
        var hash = new System.HashCode();
        hash.Add(ǀPackedCodec0Hash(value.Ready));
        hash.Add(ǀPackedCodec1Hash(value.Access));
        return hash.ToHashCode();
    }
    internal static ulong ǀPackedCodecNumber(PackedPermissions.State value) => (ǀPackedCodec0Number(value.Ready) << 0) | (ǀPackedCodec1Number(value.Access) << 1);
    internal static bool ǀPackedCodecValid(ulong number, int offset)
    {
        return ǀPackedCodec0Valid(number, offset + 0) && ǀPackedCodec1Valid(number, offset + 1);
    }
    public readonly ulong ǀPackedNumber() => ǀPackedCodecNumber(this);
    public static State? ǀPackedFrom(ulong number)
    {
        if(number >> 17 != 0 || !ǀPackedCodecValid(number, 0)) return null;
        System.Span<byte> bytes = stackalloc byte[8];
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref bytes[0], 0, 64, number);
        return ǀPackedCodecRead(in bytes[0], 0, true);
    }
    public static bool operator ==(State left, State right) => ǀPackedCodecEqual(left, right);
    public static bool operator !=(State left, State right) => !(left == right);
    public override readonly bool Equals(object? other) => other is State same && this == same;
    readonly bool System.IEquatable<State>.Equals(State other) => this == other;
    public readonly bool Equals(State other) => this == other;
    public override readonly int GetHashCode() => ǀPackedCodecHash(this);
    public bool Ready
    {
        readonly get => ((((ulong)(System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) >> 0) & 0x1UL)) != 0);
        set
        {
            var bits = (value ? 1UL : 0UL);
            System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) = (byte)(((ulong)System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) & 254UL) | (((bits >> 0) << 0) & 1UL));
        }
    }
    public Permission Access
    {
        readonly get => unchecked((Permission)((((ulong)(System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) >> 1) & 0x7FUL) | (((ulong)(System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) >> 0) & 0xFFUL) << 7) | (((ulong)(System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)2) >> 0) & 0x1UL) << 15)) & 0x0FUL));
        set
        {
            var bits = unchecked((ulong)value);
            System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) = (byte)(((ulong)System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First) & 1UL) | (((bits >> 0) << 1) & 254UL));
            System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) = (byte)(((ulong)System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) & 0UL) | (((bits >> 7) << 0) & 255UL));
            System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)2) = (byte)(((ulong)System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.AsRef(in ǀPackedBits0.First), (nint)2) & 254UL) | (((bits >> 15) << 0) & 1UL));
        }
    }

    private State(bool p0, Permission p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Ready = p0;
        this.Access = p1;
    }

    internal static State __FromParts(bool p0, Permission p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new State(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }

    public State()
    {
    }

    public static State __CreateDefault()
    {
        return new State();
    }
}

public class Program
{
    public static void Main()
    {
        PackedPermissions.State state = new PackedPermissions.State() { Ready = true, Access = unchecked((Permission)(((Permission)(Permission.Read)) | ((Permission)(Permission.Write)))) };
        System.Console.WriteLine($"read: {(((state.Access) & Permission.Read) == Permission.Read)}, exact: {(state.Access == Permission.Read)}");
        System.Console.WriteLine($"named set: {(((Permission.All) & Permission.AllExceptDelete) == Permission.AllExceptDelete)}");
        state.Access |= Permission.Execute;
        ushort stored = ((ushort)state.Access);
        Permission? loaded = ((stored) switch { var __e1 => (unchecked((ulong)(__e1)) & ~15UL) == 0 ? (Permission?)(unchecked((Permission)(unchecked((ulong)(__e1)) & 15UL))) : null });
        System.Console.WriteLine(System.FormattableString.Invariant($"number: {stored}, loaded: {loaded ?? Permission.None}, neighbour: {state.Ready}"));
        foreach (Permission flag in ((state.Access) switch { var __e2 => System.Array.FindAll(new Permission[] { Permission.Read, Permission.Write, Permission.Execute, Permission.Delete }, __e3 => (__e2 & __e3) != default(Permission)) }))
        {
            state.Access &= unchecked((Permission)(~(flag) & (Permission)15UL));
            System.Console.WriteLine($"visited: {flag}");
        }
        System.Console.WriteLine($"after: {state.Access}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
