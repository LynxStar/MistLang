#nullable enable annotations
using Console = System.Console;
namespace PackedPermissions;
public class Program
{
    public static void Main()
    {
        State t1 = new State();
        Permission t2 = Permission.None;
        t1.Access = t2;
        State t3 = t1;
        t3.Ready = true;
        Permission t6 = (Permission.Read | Permission.Write);
        t3.Access = t6;
        State state = t3;
        Permission t7 = state.Access;
        Permission t8 = Permission.Read;
        string t11 = MistText.Format(object.Equals((t7 & t8), t8));
        string t15 = MistText.Format(object.Equals(state.Access, Permission.Read));
        Console.WriteLine(((("read: " + t11) + ", exact: ") + t15));
        Permission t19 = Permission.All;
        Permission t20 = Permission.AllExceptDelete;
        Console.WriteLine(("named set: " + MistText.Format(object.Equals((t19 & t20), t20))));
        Permission t27 = (state.Access | Permission.Execute);
        state.Access = t27;
        ushort stored = ((ushort)state.Access);
        ushort t29 = stored;
        System.Nullable<Permission> t30;
        if ((((ushort)(t29 & 15)) == t29))
        {
            t30 = new System.Nullable<Permission>(((Permission)((ushort)(t29 & 15))));
        }
        else
        {
            t30 = default(System.Nullable<Permission>);
        }
        System.Nullable<Permission> loaded = t30;
        string t36 = MistText.Format(stored);
        Permission t37;
        if (loaded.HasValue)
        {
            t37 = loaded.Value;
        }
        else
        {
            t37 = Permission.None;
        }
        string t41 = MistText.Format(t37);
        string t43 = MistText.Format(state.Ready);
        Console.WriteLine(((((("number: " + t36) + ", loaded: ") + t41) + ", neighbour: ") + t43));
        {
            Permission t49 = state.Access;
            int index = 0;
            while (true)
            {
                Permission t50;
                if ((index == 0))
                {
                    t50 = Permission.Read;
                }
                else
                {
                    if ((index == 1))
                    {
                        t50 = Permission.Write;
                    }
                    else
                    {
                        if ((index == 2))
                        {
                            t50 = Permission.Execute;
                        }
                        else
                        {
                            if ((index == 3))
                            {
                                t50 = Permission.Delete;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }
                }
                index = (index + 1);
                bool t61 = object.Equals((t49 & t50), t50);
                Permission flag = t50;
                if (t61)
                {
                    Permission t62 = state.Access;
                    Permission t63 = ((Permission)15);
                    Permission t65 = (t62 & (flag ^ t63));
                    state.Access = t65;
                    Console.WriteLine(("visited: " + MistText.Format(flag)));
                }
            }
        }
        Console.WriteLine(("after: " + MistText.Format(state.Access)));
    }
}

#nullable enable annotations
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

#nullable enable annotations
namespace PackedPermissions;
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 3, Pack = 1)]
public struct State : System.IEquatable<State>
{
    [System.Runtime.InteropServices.FieldOffset(0)]
    private byte __packed0_0;
    [System.Runtime.InteropServices.FieldOffset(1)]
    private byte __packed0_1;
    [System.Runtime.InteropServices.FieldOffset(2)]
    private byte __packed0_2;
    public State()
    {
        this.Access = Permission.None;
    }
    public bool Ready
    {
        get
        {
            bool result = default(bool);
            result = (((ulong)(this.__packed0_0 & 1)) != 0UL);
            return result;
        }
        set
        {
            ulong bits = (value ? 1UL : 0UL);
            this.__packed0_0 = ((byte)((this.__packed0_0 & 254) | (((byte)bits) & 1)));
        }
    }
    public Permission Access
    {
        get
        {
            Permission result = default(Permission);
            result = ((Permission)(((((ulong)(this.__packed0_0 & 254)) >> 1) | (((ulong)(this.__packed0_1 & 255)) << 7)) | (((ulong)(this.__packed0_2 & 1)) << 15)));
            return result;
        }
        set
        {
            ulong bits = ((ulong)value);
            this.__packed0_0 = ((byte)((this.__packed0_0 & 1) | (((byte)(bits << 1)) & 254)));
            this.__packed0_1 = ((byte)((this.__packed0_1 & 0) | (((byte)(bits >> 7)) & 255)));
            this.__packed0_2 = ((byte)((this.__packed0_2 & 254) | (((byte)(bits >> 15)) & 1)));
        }
    }
    public bool Equals(State other)
    {
        return (object.Equals(this.Ready, other.Ready) && object.Equals(this.Access, other.Access));
    }
    public override bool Equals(object? other)
    {
        return ((other is State) && this.Equals(((State)other)));
    }
    public override int GetHashCode()
    {
        System.HashCode hash = default(System.HashCode);
        hash.Add(this.Ready);
        hash.Add(this.Access);
        return hash.ToHashCode();
    }
}
