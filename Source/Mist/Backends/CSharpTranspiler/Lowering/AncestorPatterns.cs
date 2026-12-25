using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A type test, bare or heading a property pattern, against a struct the matched value's own struct inherits. The value
/// converts to it, so the test passes and binds a copy (struct-inheritance Requirement 4; as-operator Requirement 2, a widening), while C#
/// relates no two struct types and would refuse or fail the test as written. The answer is the value's struct, the present
/// type where the value is optional, and the ancestor's closing that struct fixes, which the rest of the pattern tests.
/// </summary>
internal static class AncestorPatterns
{
    public static AncestorTest? Tested(Pattern pattern, IMistType? subject)
    {
        var test = pattern switch
        {
            TypeTestPattern typeTest => typeTest,
            PropertyPattern property => property.TypeTest,
            _ => null,
        };

        if(test is null || test.TestsAbsence || test.Refinement is not null || (test.Constituent ?? subject) is not { } matched)
        {
            return null;
        }

        var held = Unwrapped(matched);
        held = OptionalUnion.InnerType(held) is { } present ? Unwrapped(present) : held;

        if(Declaration(held) is not { } derived || Declaration(Unwrapped(test.NarrowedType)) is not { } target || ReferenceEquals(derived, target))
        {
            return null;
        }

        var closing = target.TypeParametersList.Count == 0 && StructFlattener.CollectAncestors(derived).Any(each => ReferenceEquals(each.Definition, target))
            ? target
            : SlotBases.Inherited(held, target);

        return closing is null ? null : new AncestorTest(test, held, closing);
    }

    private static StructType? Declaration(IMistType type)
    {
        return type switch
        {
            ConstructedType { Definition: StructType definition } => definition,
            StructType definition => definition,
            _ => null,
        };
    }

    private static IMistType Unwrapped(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
    }
}

internal sealed record AncestorTest(TypeTestPattern Test, IMistType Held, IMistType Closing);