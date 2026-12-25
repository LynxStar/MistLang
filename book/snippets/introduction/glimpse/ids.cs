using Standard;

namespace Identity;

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct UserId : IClonable<UserId>
{
    public readonly int Value;

    public UserId(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private UserId(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static UserId __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new UserId(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public UserId Clone()
        => new UserId(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(UserId value)
        => (long)(value.Value);

    public static implicit operator float(UserId value)
        => (float)(value.Value);

    public static implicit operator double(UserId value)
        => (double)(value.Value);

    public static implicit operator decimal(UserId value)
        => (decimal)(value.Value);

    public static implicit operator int(UserId value)
        => value.Value;

    public static explicit operator UserId(int value)
        => new UserId(value);

    public static UserId operator +(UserId a, UserId b)
        => new UserId((a.Value + b.Value));

    public static UserId operator -(UserId a, UserId b)
        => new UserId((a.Value - b.Value));

    public static UserId operator *(UserId a, UserId b)
        => new UserId((a.Value * b.Value));

    public static ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError operator /(UserId a, UserId b)
    {
        var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
    }

    public static ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError operator %(UserId a, UserId b)
    {
        var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Identity_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
    }

    public static bool operator <(UserId a, UserId b)
        => (a.Value < b.Value);

    public static bool operator >(UserId a, UserId b)
        => (a.Value > b.Value);

    public static bool operator <=(UserId a, UserId b)
        => (a.Value <= b.Value);

    public static bool operator >=(UserId a, UserId b)
        => (a.Value >= b.Value);

    public static bool operator ==(UserId a, UserId b)
        => (a.Value == b.Value);

    public static bool operator !=(UserId a, UserId b)
        => (a.Value != b.Value);

    public static UserId operator -(UserId a)
        => new UserId((-a.Value));
}
#pragma warning restore CS0660, CS0661

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct ProjectId : IClonable<ProjectId>
{
    public readonly int Value;

    public ProjectId(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private ProjectId(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static ProjectId __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new ProjectId(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public ProjectId Clone()
        => new ProjectId(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(ProjectId value)
        => (long)(value.Value);

    public static implicit operator float(ProjectId value)
        => (float)(value.Value);

    public static implicit operator double(ProjectId value)
        => (double)(value.Value);

    public static implicit operator decimal(ProjectId value)
        => (decimal)(value.Value);

    public static implicit operator int(ProjectId value)
        => value.Value;

    public static explicit operator ProjectId(int value)
        => new ProjectId(value);

    public static ProjectId operator +(ProjectId a, ProjectId b)
        => new ProjectId((a.Value + b.Value));

    public static ProjectId operator -(ProjectId a, ProjectId b)
        => new ProjectId((a.Value - b.Value));

    public static ProjectId operator *(ProjectId a, ProjectId b)
        => new ProjectId((a.Value * b.Value));

    public static ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError operator /(ProjectId a, ProjectId b)
    {
        var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError.Success(new ProjectId(checkedResult.Value.AsInt32));
    }

    public static ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError operator %(ProjectId a, ProjectId b)
    {
        var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Identity_ProjectId__Standard_DivisionError.Success(new ProjectId(checkedResult.Value.AsInt32));
    }

    public static bool operator <(ProjectId a, ProjectId b)
        => (a.Value < b.Value);

    public static bool operator >(ProjectId a, ProjectId b)
        => (a.Value > b.Value);

    public static bool operator <=(ProjectId a, ProjectId b)
        => (a.Value <= b.Value);

    public static bool operator >=(ProjectId a, ProjectId b)
        => (a.Value >= b.Value);

    public static bool operator ==(ProjectId a, ProjectId b)
        => (a.Value == b.Value);

    public static bool operator !=(ProjectId a, ProjectId b)
        => (a.Value != b.Value);

    public static ProjectId operator -(ProjectId a)
        => new ProjectId((-a.Value));
}
#pragma warning restore CS0660, CS0661

public class Program
{
    private static void GrantAccess(UserId user, ProjectId project)
    {
        System.Console.WriteLine($"{user} -> {project}");
    }

    public static void Main()
    {
        UserId user = ((UserId)(42));
        ProjectId project = ((ProjectId)(7));
        GrantAccess(user, project);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
