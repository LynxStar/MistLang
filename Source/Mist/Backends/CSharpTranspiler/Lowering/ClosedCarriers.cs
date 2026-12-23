using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A copy of a generic holds a value typed by a parameter in the carrier of the union its argument is, and an optional over
/// that parameter flattens into a carrier with <c>void</c> among its entries. A pattern bound on the parameter names no
/// entry, so it is restated here as a test of the entry it asks for, or of all the present ones where it asks for the
/// parameter itself. What names no entry is asked of the object the carrier holds (type-unions 8.5).
/// </summary>
internal static class ClosedCarriers
{
    public static bool Holds(IMistType? subject)
    {
        return Of(subject) is not null;
    }

    public static bool Combines(Pattern pattern, IMistType? subject)
    {
        return pattern is NegatedPattern or DisjunctionPattern or ConjunctionPattern && Asks(pattern) && Holds(subject);
    }

    public static Pattern Restated(Pattern pattern, IMistType? subject)
    {
        return Of(subject) is { } carrier ? Restated(pattern, carrier) : pattern;
    }

    public static bool IsForeign(IMistType tested, IMistType? subject)
    {
        return subject is not null && BodyEmitter.Unaliased(subject) is var written && BodyEmitter.Unaliased(OptionalUnion.InnerType(written) ?? written) is TypeParameter present
            && ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(present))) is not (TypeParameter or UnionType or UnknownType) and var held
            && ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(tested))) is not UnknownType and var asked
            && !ConversionRelation.IsIdentity(held, asked) && !ConversionRelation.Inherits(held, asked);
    }

    private static bool Asks(Pattern pattern)
    {
        return pattern switch
        {
            CatchAllPattern => false,
            NegatedPattern negated => Asks(negated.Operand),
            DisjunctionPattern any => any.Operands.Any(Asks),
            ConjunctionPattern every => every.Operands.Any(Asks),
            _ => true,
        };
    }

    private static Closed? Of(IMistType? subject)
    {
        if(subject is null || UnknownUnions.Carrier(subject) is not { } union)
        {
            return null;
        }

        var written = BodyEmitter.Unaliased(subject);
        var present = OptionalUnion.InnerType(written) ?? written;
        return BodyEmitter.Unaliased(present) is TypeParameter && UnknownUnions.Carrier(present) is { } payload ? new Closed(union, present, payload) : null;
    }

    private static Pattern Restated(Pattern pattern, Closed carrier)
    {
        return pattern switch
        {
            NegatedPattern negated => new NegatedPattern(negated.Node, carrier.Union, Restated(negated.Operand, carrier)) { IsFailed = negated.IsFailed },
            DisjunctionPattern any => new DisjunctionPattern(any.Node, carrier.Union, [.. any.Operands.Select(operand => Restated(operand, carrier))]) { IsFailed = any.IsFailed },
            ConjunctionPattern every => new ConjunctionPattern(every.Node, every.NarrowedType, [.. every.Operands.Select(operand => Restated(operand, carrier))])
            {
                IsFailed = every.IsFailed,
                UnionInput = every.UnionInput ?? carrier.Union,
            },
            TypeTestPattern test => Tested(test, test.Binding, carrier) ?? pattern,
            PropertyPattern { TypeTest: null, Subpatterns.Count: 0 } property => Entry(property, carrier.Present, property.Binding, carrier.Payload, carrier),
            PropertyPattern { TypeTest: { } heading, Subpatterns.Count: 0 } property => Tested(heading, property.Binding ?? heading.Binding, carrier) ?? pattern,
            PropertyPattern { TypeTest: { } heading } property when Tested(heading, heading.Binding, carrier) is { } tested
                => new PropertyPattern(property.Node, property.NarrowedType, property.Subpatterns, property.Binding, tested) { IsFailed = property.IsFailed },
            _ => pattern,
        };
    }

    private static TypeTestPattern? Tested(TypeTestPattern test, LocalVariable? binding, Closed carrier)
    {
        if(test is not { Constituent: null, Refinement: null })
        {
            return null;
        }

        var tested = TypeNameEmitter.Closed(test.NarrowedType);
        return UnknownUnions.Carrier(tested) is { } whole && ConversionRelation.IsIdentity(whole, carrier.Payload)
            ? Entry(test, test.NarrowedType, binding, carrier.Payload, carrier)
            : carrier.Union.Constituents.FirstOrDefault(entry => ConversionRelation.IsIdentity(entry, tested)) is { } named
            ? Entry(test, test.NarrowedType, binding, named, carrier) : null;
    }

    private static TypeTestPattern Entry(Pattern written, IMistType tested, LocalVariable? binding, IMistType entry, Closed carrier)
    {
        return new TypeTestPattern(written.Node, tested, binding, entry) { UnionInput = carrier.Union, IsFailed = written.IsFailed };
    }

    private sealed record Closed(UnionType Union, IMistType Present, UnionType Payload);
}