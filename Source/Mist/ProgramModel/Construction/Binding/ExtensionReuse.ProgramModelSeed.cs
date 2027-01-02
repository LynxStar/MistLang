namespace Mist.ProgramModel.Construction.Binding;

internal interface IExtensionPart
{
    int Hash { get; }
    bool Same(IExtensionPart other);
}

internal interface IExtensionLocal
{
    string Name { get; }
    IExtensionPart Named { get; }
    IExtensionPart Type { get; }
    IExtensionPart Narrowed { get; }
}

internal interface IExtensionEnvironment
{
    IExtensionPart Syntax { get; }
    IExtensionPart MemberName { get; }
    IExtensionPart TargetType { get; }
    IExtensionPart TargetFailed { get; }
    IExtensionPart ReturnType { get; }
    IExtensionPart ReturnFailed { get; }
    IExtensionPart IsOperand { get; }
    IExtensionPart IsAsync { get; }
    IExtensionPart InLambda { get; }
    IExtensionPart Settled { get; }
    IExtensionPart FlagsWithheld { get; }
    IExtensionPart FlagsSecondChoice { get; }
    IExtensionPart EnumsWithheld { get; }
    IEnumerable<IExtensionLocal> Outward { get; }
}

internal struct ExtensionMeeting : IEquatable<ExtensionMeeting>
{
    private readonly IReadOnlyList<IExtensionPart>? around;
    private readonly int hash;

    public ExtensionMeeting(IReadOnlyList<IExtensionPart> parts)
    {
        var held = new List<IExtensionPart>(parts.Count);
        var combined = new HashCode();
        for(var i = 0; i < parts.Count; i++)
        {
            held.Add(parts[i]);
            combined.Add(parts[i].Hash);
        }

        around = held;
        hash = combined.ToHashCode();
    }

    public bool Equals(ExtensionMeeting other)
    {
        if(hash != other.hash)
        {
            return false;
        }

        if(around is IReadOnlyList<IExtensionPart> mine && other.around is IReadOnlyList<IExtensionPart> theirs)
        {
            if(mine.Count != theirs.Count)
            {
                return false;
            }

            for(var i = 0; i < mine.Count; i++)
            {
                if(!mine[i].Same(theirs[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return (around?.Count ?? 0) == (other.around?.Count ?? 0);
    }

    public override bool Equals(object? obj)
    {
        return obj is ExtensionMeeting other && Equals(other);
    }

    public override int GetHashCode()
    {
        return hash;
    }
}

internal sealed class ExtensionMeetings : IEqualityComparer<ExtensionMeeting>
{
    public bool Equals(ExtensionMeeting left, ExtensionMeeting right)
    {
        return left.Equals(right);
    }

    public int GetHashCode(ExtensionMeeting key)
    {
        return key.GetHashCode();
    }
}

internal sealed class ExtensionDecisionCache
{
    private readonly Dictionary<ExtensionMeeting, bool> answers;

    public ExtensionDecisionCache()
    {
        answers = new Dictionary<ExtensionMeeting, bool>(new ExtensionMeetings());
    }

    public bool? Known(ExtensionMeeting key)
    {
        if(answers.TryGetValue(key, out var answered))
        {
            return answered;
        }

        return null;
    }

    public void Made(ExtensionMeeting key, bool specific)
    {
        answers[key] = specific;
    }
}

internal static class ExtensionReuse
{
    public static IReadOnlyList<IExtensionLocal> Visible(IReadOnlySet<string>? names, IEnumerable<IExtensionLocal> outward)
    {
        var visible = new SortedDictionary<string, IExtensionLocal>(StringComparer.Ordinal);
        foreach(var item in outward)
        {
            if(names?.Contains(item.Name) != false)
            {
                _ = visible.TryAdd(item.Name, item);
            }
        }

        return new List<IExtensionLocal>(visible.Values);
    }

    public static ExtensionMeeting At(IExtensionEnvironment environment, IReadOnlySet<string>? names)
    {
        var parts = new List<IExtensionPart>(13)
        {
            environment.Syntax,
            environment.MemberName,
            environment.TargetType,
            environment.TargetFailed,
            environment.ReturnType,
            environment.ReturnFailed,
            environment.IsOperand,
            environment.IsAsync,
            environment.InLambda,
            environment.Settled,
            environment.FlagsWithheld,
            environment.FlagsSecondChoice,
            environment.EnumsWithheld
        };
        foreach(var item in Visible(names, environment.Outward))
        {
            parts.Add(item.Named);
            parts.Add(item.Type);
            parts.Add(item.Narrowed);
        }

        return new ExtensionMeeting(parts);
    }
}