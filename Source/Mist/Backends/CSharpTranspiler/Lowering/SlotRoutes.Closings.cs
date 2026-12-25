using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotRoutes
{
    public static ConstructedType? Closing(IMistType? type)
    {
        return type switch
        {
            ConstructedType { Enclosing: null, Definition: MemberType { DeclaringType: MemberType outer } definition } bare when ValueRouted(outer).Count > 0
                => new ConstructedType(definition, bare.TypeArguments, Own(outer)),
            ConstructedType constructed => constructed,
            MemberType { DeclaringType: MemberType outer } nested when ValueRouted(nested).Count > 0 => new ConstructedType(nested, nested.TypeParametersList, Own(outer)),
            _ => null,
        };
    }

    public static ConstructedType? Enclosed(IMistType bare)
    {
        return bare switch
        {
            ConstructedType { Definition: MemberType { DeclaringType: MemberType outer } definition } closing => new ConstructedType(definition, closing.TypeArguments, Own(outer)),
            MemberType { DeclaringType: MemberType outer } nested => new ConstructedType(nested, nested.TypeParametersList, Own(outer)),
            _ => null,
        };
    }

    /// <summary>
    /// The closing with a type for every parameter in scope of its definition: a body names a type nested beside it
    /// without the types around it, and substituting a nested definition binds those and not its own.
    /// </summary>
    public static ConstructedType Whole(ConstructedType closing)
    {
        if(closing.Definition is not MemberType definition)
        {
            return closing;
        }

        var arguments = closing.TypeArguments.Count == 0 ? definition.TypeParametersList : closing.TypeArguments;
        var enclosing = closing.Enclosing is { } outer ? Whole(outer) : Own(definition.DeclaringType);
        return ReferenceEquals(enclosing, closing.Enclosing) && arguments.Count == closing.TypeArguments.Count ? closing : new ConstructedType(definition, arguments, enclosing);
    }

    private static ConstructedType? Own(IMistType? declaring)
    {
        if(declaring is not MemberType member)
        {
            return null;
        }

        var outer = Own(member.DeclaringType);
        return outer is null && member.TypeParametersList.Count == 0 ? null : new ConstructedType(member, member.TypeParametersList, outer);
    }
}