using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    private static LocalVariable? Declare(
        SyntaxNode node,
        Token name,
        IMistType type,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed, TypeParameter? narrowedPack = null, bool moves = false)
    {
        return DeclareNamed(node, name.Lexeme, type, bindingsPermitted, ctx, context, scrutineeFailed, name.Span, narrowedPack, moves, name.Kind);
    }

    private static Pattern BindMovingTypeTest(
        PrimaryPatternNode node,
        MovingTypePatternPrimaryPatternNode moving,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        var receives = PatternBindingPlan.Receives(moving.Name?.Kind);

        if(!receives)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MovingPatternWithoutVariable, node, null);
        }

        return BindNamedTypeTest(
            node, moving.Type, moving.Name, movesScrutinee: true, scrutineeType, bindingsPermitted, ctx, context, PatternBindingPlan.MovingFailed(scrutineeFailed, receives));
    }

    private static LocalVariable? DeclareNamed(
        SyntaxNode node,
        string name,
        IMistType type,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed, SourceSpan? nameSpan = null, TypeParameter? narrowedPack = null, bool moves = false,
        int kind = (int)TokenKind.IDENTIFIER)
    {
        var plan = new PatternBindingPlan(kind, bindingsPermitted, moves, scrutineeFailed, ctx.IsErrorPattern, narrowedPack);
        if(plan.Refuse)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PatternBindingNotEstablished, node, null, new NameValue(name));
        }

        if(!plan.Declare)
        {
            return null;
        }

        var local = new LocalVariable(name, type)
        {
            Ownership = plan.Ownership,
            IsKnownResultError = plan.IsKnownResultError,
            IsFailed = plan.IsFailed,
            NarrowedPack = (TypeParameter?)plan.NarrowedPack,
            IsPatternBound = true,
        };
        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, nameSpan);

        return local;
    }
}