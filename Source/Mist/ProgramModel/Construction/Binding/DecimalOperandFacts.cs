using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal static class DecimalOperandFacts
{
    public static RealSet For(BindingContext ctx, Scope scope, Expression operand)
    {
        return (RealSet)ScopedOperandFacts.DecimalValues(new OperandSite(ctx, scope), operand);
    }

    public static IEnumerable<RealSet> Held(BindingContext ctx, Scope scope, LocalVariable local)
    {
        var site = new OperandSite(ctx, scope);
        for(var body = ScopedOperandFacts.FirstBody(site); body is not null; body = body.Enclosing)
        {
            if(site.DecimalAt(body, local) is RealSet held)
            {
                yield return held;
            }
        }
    }

    public static void Declared(BindingContext ctx, BodyScope scope, LocalVariable local, Expression? initializer)
    {
        ScopedOperandFacts.DeclareDecimal(new OperandSite(ctx, scope), local, initializer);
    }

    public static void Narrow(BindingContext ctx, BodyScope scope, LocalVariable local, ComparisonKind kind, Expression bound, bool holds)
    {
        ScopedOperandFacts.NarrowDecimal(new OperandSite(ctx, scope), local, OperandSite.Relation(kind), bound, holds);
    }
}