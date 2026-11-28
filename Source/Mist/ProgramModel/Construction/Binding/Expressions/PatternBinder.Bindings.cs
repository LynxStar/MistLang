using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    /// <summary>
    /// The grammar puts the discard in the SAME slot as a name, so <c>int _</c> arrives as a type
    /// pattern carrying a discard token, never as a discard pattern, and the token's kind is the only
    /// thing separating the two readings.
    /// </summary>
    private static LocalVariable? Declare(
        SyntaxNode node,
        Token name,
        IMistType type,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed, TypeParameter? narrowedPack = null, bool moves = false)
    {
        return name.Kind == (int)TokenKind.DISCARD
            ? null
            : DeclareNamed(node, name.Lexeme, type, bindingsPermitted, ctx, context, scrutineeFailed, name.Span, narrowedPack, moves)
            ;
    }

    private static Pattern BindMovingTypeTest(
        PrimaryPatternNode node,
        MovingTypePatternPrimaryPatternNode moving,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        var receives = moving.Name is { } name && name.Kind != (int)TokenKind.DISCARD;

        if(!receives)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MovingPatternWithoutVariable, node, null);
        }

        return BindNamedTypeTest(
            node, moving.Type, moving.Name, movesScrutinee: true, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed || !receives);
    }

    private static LocalVariable? DeclareNamed(
        SyntaxNode node,
        string name,
        IMistType type,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed, SourceSpan? nameSpan = null, TypeParameter? narrowedPack = null, bool moves = false)
    {
        if(!bindingsPermitted)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PatternBindingNotEstablished, node, null, new NameValue(name));

            return null;
        }

        var local = new LocalVariable(name, type)
        {
            Ownership = moves || ctx.PatternOwnsPayload ? OwnershipKind.Owned : OwnershipKind.Unrestricted,
            InfersOwnership = !moves && !ctx.PatternOwnsPayload,
            IsKnownResultError = ctx.IsErrorPattern,
            IsFailed = scrutineeFailed,
            NarrowedPack = narrowedPack,
        };
        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, nameSpan);

        return local;
    }
}