using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IAnonymousMemberSteps
{
    void RefuseProjection(PostfixNode projection);
    void RefuseRepeat(AnonymousPropertyNode member, string name);
    IMistType BindUntargeted(ExpressionNode value);
    IMistType BindUntargeted(PostfixNode projection);
}

internal sealed class AnonymousMembers
{
    public IReadOnlyList<string> Names { get; }
    public IReadOnlyList<IMistType> Types { get; }
    public bool HasRepeat { get; }

    private AnonymousMembers(IReadOnlyList<string> names, IReadOnlyList<IMistType> types, bool hasRepeat)
    {
        Names = names;
        Types = types;
        HasRepeat = hasRepeat;
    }

    public static AnonymousMembers? Bind(AnonymousPropertyListNode list, IAnonymousMemberSteps steps)
    {
        var names = new List<string>();
        var types = new List<IMistType>();
        var hasRepeat = false;
        for(var i = 0; i <= list.AnonymousPropertys.Length; i++)
        {
            var member = i == 0 ? list.AnonymousProperty : list.AnonymousPropertys[i - 1];
            if(NameOf(member) is not { } name)
            {
                if(member is ProjectedAnonymousPropertyAnonymousPropertyNode unnamed)
                {
                    steps.RefuseProjection(unnamed.Projection);
                }

                return null;
            }

            if(names.Contains(name))
            {
                steps.RefuseRepeat(member, name);
                hasRepeat = true;
            }

            if(BindValue(member, steps) is { } bound)
            {
                names.Add(name);
                types.Add(bound);
            }
        }

        return new AnonymousMembers(names, types, hasRepeat);
    }

    public static string? NameOf(AnonymousPropertyNode member)
    {
        return member switch
        {
            ExplicitAnonymousPropertyAnonymousPropertyNode written => written.Name.Lexeme,
            ProjectedAnonymousPropertyAnonymousPropertyNode projected => ProjectedName(projected.Projection),
            _ => null,
        };
    }

    private static string? ProjectedName(PostfixNode projection)
    {
        if(projection.Suffix.Length > 0)
        {
            return projection.Suffix[^1] switch
            {
                MemberAccessSuffixPostfixSuffixNode access => access.Name.Lexeme,
                OptionalMemberAccessSuffixPostfixSuffixNode optional => optional.Name.Lexeme,
                _ => null,
            };
        }

        return (projection.Target as IdentifierExpressionPrimaryNode)?.Name.Lexeme;
    }

    private static IMistType? BindValue(AnonymousPropertyNode member, IAnonymousMemberSteps steps)
    {
        return member switch
        {
            ExplicitAnonymousPropertyAnonymousPropertyNode written => steps.BindUntargeted(written.Value),
            ProjectedAnonymousPropertyAnonymousPropertyNode projected => steps.BindUntargeted(projected.Projection),
            _ => null,
        };
    }
}