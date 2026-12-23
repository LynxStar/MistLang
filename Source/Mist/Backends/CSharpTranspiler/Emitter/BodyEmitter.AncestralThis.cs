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
            IsPatternExpression { Pattern: TypeTestPattern test } tested => ThroughAncestor(tested.Scrutinee, test.NarrowedType),
            _ => null,
        };
    }

    /// <summary>
    /// A struct absorbs its base's bodies, where <c>this</c> is still the base. It enters an abstract the absorbing
    /// struct withholds as the base value, which lists it; one the struct lists is entered as the struct itself.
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

    private sealed class AncestralScope(ThisExpression? outer) : IDisposable
    {
        public void Dispose()
        {
            ancestral = outer;
        }
    }
}