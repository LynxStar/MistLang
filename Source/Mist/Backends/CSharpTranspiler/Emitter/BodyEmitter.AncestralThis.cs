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
            IsPatternExpression tested => ThroughTested(tested.Scrutinee, [tested.Pattern]),
            SwitchExpression choice => ThroughTested(choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern)),
            _ => null,
        };
    }

    private static AncestralScope? ThroughTested(Expression scrutinee, IEnumerable<Pattern> patterns)
    {
        return Operands.Unwrapped(scrutinee) is not ThisExpression ? null
            : patterns.SelectMany(BodyWalker.DescendantsAndSelf).OfType<TypeTestPattern>()
                .Where(test => UnionSpecialization.GrantsAssemblyAccess(test.NarrowedType))
                .Select(test => ThroughAncestor(scrutinee, test.NarrowedType)).FirstOrDefault(scope => scope is not null);
    }

    /// <summary>
    /// A struct absorbs its base's bodies, where <c>this</c> is still the base. It enters an abstract the absorbing
    /// struct withholds as the base value, which lists it; one the struct lists is entered as the struct itself. A pattern
    /// is asked of the base value only for an abstract C# could not name from the absorbing struct.
    /// C# converts the absorbing struct to its base only where that is the whole conversion, so the base value is also
    /// what enters a union, and what a tuple holds in a ref struct.
    /// </summary>
    private static AncestralScope? ThroughAncestor(Expression value, IMistType? slot)
    {
        return slot is not null && Absorbed(value) is var (self, absorbing)
            && (InheritedAbstracts.Withholds(absorbing, TypeNameEmitter.Closed(slot)) || EntersUnionAsBase(self.Type, slot)) ? new AncestralScope(self) : null;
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