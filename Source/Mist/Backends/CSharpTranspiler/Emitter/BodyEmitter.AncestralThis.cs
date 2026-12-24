using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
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
        return ThroughBound(scrutinee, patterns) is { } bound ? bound
            : Operands.Unwrapped(scrutinee) is not ThisExpression ? null
            : patterns.SelectMany(BodyWalker.DescendantsAndSelf).OfType<TypeTestPattern>()
                .Where(test => UnionSpecialization.GrantsAssemblyAccess(test.NarrowedType))
                .Select(test => ThroughAncestor(scrutinee, test.NarrowedType)).FirstOrDefault(scope => scope is not null);
    }

    /// <summary>
    /// A struct absorbs its base's bodies, where <c>this</c> is still the base. It enters an abstract the absorbing
    /// struct withholds as the base value, which lists it; one the struct lists is entered as the struct itself. A pattern
    /// is asked of the base value only for an abstract C# could not name from the absorbing struct.
    /// </summary>
    private static AncestralScope? ThroughAncestor(Expression value, IMistType? slot)
    {
        if(slot is null || Operands.Unwrapped(value) is not ThisExpression self || EnclosingType is not StructType { BaseType: not null } absorbing
            || ReferenceEquals(PurityJudge.DefinitionOf(self.Type), absorbing)
            || !InheritedAbstracts.Withholds(absorbing, TypeNameEmitter.Closed(slot)))
        {
            return null;
        }

        var scope = new AncestralScope(ancestral);
        ancestral = self;
        return scope;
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

        var scope = new AncestralScope(ancestral);
        ancestral = self;
        return scope;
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

    private sealed class AncestralScope(ThisExpression? outer) : IDisposable
    {
        public void Dispose()
        {
            ancestral = outer;
        }
    }
}