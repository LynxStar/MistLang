using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static ThisExpression? ancestral;

    private static AncestralScope? ThroughAncestor(Expression expression)
    {
        return expression switch
        {
            CastExpression { Operator: null } cast => ThroughAncestor(cast.Operand, cast.Type),
            ImplicitConversionExpression { Operator: null } conversion => ThroughAncestor(conversion.Operand, conversion.TargetType),
            AsExpression { TargetType: { } target } converted => ThroughAncestor(converted.Operand, target),
            IsPatternExpression tested => ThroughTested(tested.Scrutinee, [tested.Pattern], isBare: tested.Pattern is TypeTestPattern { Binding: null, Refinement: null }),
            SwitchExpression choice => ThroughTested(choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern), isBare: false),
            InvocationExpression { Receiver: MemberAccessExpression { Receiver: ThisExpression self } } call when Absorbed(self) is (_, { IsRef: true } absorbing)
                && RefStructDefaults.RunsObjectMember(EmissionFlow.Graphs.Clones, call, absorbing) => new AncestralScope(self),
            _ => null,
        };
    }

    private static AncestralScope? ThroughTested(Expression scrutinee, IEnumerable<Pattern> patterns, bool isBare)
    {
        return ThroughBound(scrutinee, patterns) is { } bound ? bound
            : Operands.Unwrapped(scrutinee) is not ThisExpression ? null
            : !isBare && Absorbed(scrutinee) is var (self, _) && TestsBase([.. patterns.SelectMany(Tests)]) ? new AncestralScope(self)
            : patterns.SelectMany(BodyWalker.DescendantsAndSelf).OfType<TypeTestPattern>()
                .Where(test => UnionSpecialization.GrantsAssemblyAccess(test.NarrowedType))
                .Select(test => ThroughAncestor(scrutinee, test.NarrowedType)).FirstOrDefault(scope => scope is not null);
    }

    /// <summary>
    /// A struct absorbs its base's bodies, where <c>this</c> is still the base. It enters an abstract the absorbing
    /// struct withholds as the base value, which lists it; one the struct lists is entered as the struct itself. A pattern
    /// is asked of the base value only for an abstract C# could not name from the absorbing struct, or for the base itself.
    /// C# converts the absorbing struct to its base only where that is the whole conversion, so the base value is also
    /// what enters a union, and in a ref struct what a tuple holds and what an object member C# would box it for is called on.
    /// </summary>
    private static AncestralScope? ThroughAncestor(Expression value, IMistType? slot)
    {
        return slot is not null && Absorbed(value) is var (self, absorbing)
            && (InheritedAbstracts.Withholds(absorbing, TypeNameEmitter.Closed(slot)) || EntersUnionAsBase(self.Type, slot)) ? new AncestralScope(self) : null;
    }

    /// <summary>
    /// A name a pattern binds to the whole of <c>this</c> has the base's type, so in a ref struct it takes a copy of the
    /// base, as a local declared from <c>this</c> does. The ref struct itself lacks the members that would box it
    /// (<see cref="RefStructMembers"/>).
    /// </summary>
    private static AncestralScope? ThroughBound(Expression scrutinee, IEnumerable<Pattern> patterns)
    {
        if(EnclosingType is not StructType { BaseType: not null, Modifiers.IsRef: true }
            || Operands.Selected(scrutinee).OfType<ThisExpression>().FirstOrDefault() is not { } self
            || PurityJudge.DefinitionOf(self.Type) is not StructType { Modifiers.IsRef: false } || !patterns.Any(BindsWhole))
        {
            return null;
        }

        return new AncestralScope(self);
    }

    private static bool BindsWhole(Pattern pattern)
    {
        return pattern switch
        {
            CatchAllPattern or PropertyPattern { TypeTest: null } => pattern.Binding is not null,
            ConjunctionPattern conjunction => conjunction.Operands.Any(BindsWhole),
            _ => false,
        };
    }

    private static AncestralScope? ThroughElement(Expression element, IMistType? slot)
    {
        return Absorbed(element) is (var self, { IsRef: true })
            && (slot is null || PurityJudge.DefinitionOf(TypeNameEmitter.Closed(OptionalUnion.InnerType(slot) ?? slot)) is StructType or UnknownType) ? new AncestralScope(self) : null;
    }

    private static (ThisExpression Self, StructType Absorbing)? Absorbed(Expression value)
    {
        return Operands.Unwrapped(value) is ThisExpression self && ImplicitReceiver is StructType { BaseType: not null } absorbing
            && !ReferenceEquals(PurityJudge.DefinitionOf(self.Type), absorbing) ? (self, absorbing) : null;
    }

    private static bool EntersUnionAsBase(IMistType from, IMistType slot)
    {
        return UnionEntry.Arm(from, slot) is var (constituent, _) && PurityJudge.DefinitionOf(TypeNameEmitter.Closed(constituent)) is StructType;
    }

    private static bool TestsBase(List<TypeTestPattern> tests)
    {
        return tests.Count > 0 && tests.TrueForAll(test => PurityJudge.DefinitionOf(TypeNameEmitter.Closed(test.NarrowedType)) is StructType);
    }

    private static IEnumerable<TypeTestPattern> Tests(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => [test],
            PropertyPattern { TypeTest: { } test } => [test],
            NegatedPattern negated => Tests(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(Tests),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(Tests),
            _ => [],
        };
    }

    private sealed class AncestralScope : IDisposable
    {
        private readonly ThisExpression? outer = ancestral;

        public AncestralScope(ThisExpression self)
        {
            ancestral = self;
        }

        public void Dispose()
        {
            ancestral = outer;
        }
    }
}