using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether an earlier switch arm answers a later one only because the specialization being emitted closed a type
/// either names: <c>string</c> before <c>T</c>, where T is string. The generic body is right as written, so nothing
/// is reported, while C# refuses the closed arm as unreachable. Two arms that name the same closed types in every
/// instantiation are Stage 5's to judge and are left alone.
/// </summary>
internal static class ClosedArmTests
{
    public static bool Answers(Pattern earlier, Pattern later)
    {
        return (earlier, later) switch
        {
            (DisjunctionPattern any, _) => any.Operands.Any(operand => Answers(operand, later)),
            (_, DisjunctionPattern every) => every.Operands.All(operand => Answers(earlier, operand)),
            (_, ConjunctionPattern conjunction) => conjunction.Operands.Any(operand => Answers(earlier, operand)),
            (_, PropertyPattern { TypeTest: { } heading }) => Answers(earlier, heading),
            (TypeTestPattern { Refinement: null, TestsAbsence: false } wide, TypeTestPattern { TestsAbsence: false } narrow) => Answers(wide, narrow),
            _ => false,
        };
    }

    private static bool Answers(TypeTestPattern wide, TypeTestPattern narrow)
    {
        var asked = TypeNameEmitter.Closed(wide.NarrowedType);
        var held = TypeNameEmitter.Closed(narrow.NarrowedType);

        if(ReferenceEquals(asked, wide.NarrowedType) && ReferenceEquals(held, narrow.NarrowedType))
        {
            return false;
        }

        // An absent value answers no test of a parameter, so its present type is all the test still asks for.
        held = ConversionRelation.Unrefined(TypeNameEmitter.PresentOnly(narrow.NarrowedType) ?? held);
        asked = OptionalUnion.IsOptional(held) ? asked : Present(asked);
        return SameEntry(wide.Constituent, narrow.Constituent)
            && (ConversionRelation.IsIdentity(held, asked) || ConversionRelation.Inherits(held, asked));
    }

    private static IMistType Present(IMistType type)
    {
        return OptionalUnion.InnerType(BodyEmitter.Unaliased(type)) ?? type;
    }

    private static bool SameEntry(IMistType? wide, IMistType? narrow)
    {
        return wide is null || narrow is null
            ? ReferenceEquals(wide, narrow)
            : ConversionRelation.IsIdentity(TypeNameEmitter.Closed(wide), TypeNameEmitter.Closed(narrow));
    }
}