#nullable enable annotations
using Console = System.Console;
namespace Identity;
public class Program
{
    private static void GrantAccess(UserId user, ProjectId project)
    {
        string t2 = MistText.Format(((int)user));
        string t4 = MistText.Format(((int)project));
        Console.WriteLine(((t2 + " -> ") + t4));
    }
    public static void Main()
    {
        UserId user = ((UserId)42);
        ProjectId project = ((ProjectId)7);
        Program.GrantAccess(user, project);
    }
}

#nullable enable annotations
namespace Identity;
internal readonly struct UserId
{
    public readonly int Value;
    public static implicit operator int(UserId value)
    {
        return value.Value;
    }
    public static explicit operator UserId(int value)
    {
        return new UserId(value);
    }
    internal UserId(int value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}

#nullable enable annotations
namespace Identity;
internal readonly struct ProjectId
{
    public readonly int Value;
    public static implicit operator int(ProjectId value)
    {
        return value.Value;
    }
    public static explicit operator ProjectId(int value)
    {
        return new ProjectId(value);
    }
    internal ProjectId(int value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}
