using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using StormSyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// What the binder knows of a local's value where an operand sits, as the interval set
/// (<see cref="Admitted"/>) the refinement engine already reasons in, supplied BEFORE the expression is
/// typed because proof-sensitive arithmetic fixes the type at binding and Stage 5 cannot retype a
/// finished model. A fact is only sound for a local whose value cannot change after the fact is
/// established, so facts are recorded and read only for a local that no assignment, loop step, nested
/// write or <c>ref</c> alias in the callable could move, which keeps a stale fact from surviving a branch
/// join, a backedge or a nested store.
/// </summary>
internal static class OperandFacts
{
    public static Admitted FactFor(BindingContext ctx, Scope scope, LocalVariable local)
    {
        return (Admitted)ScopedOperandFacts.FactFor(new OperandSite(ctx, scope), local);
    }

    public static Admitted For(BindingContext ctx, Scope scope, Expression operand)
    {
        return (Admitted)ScopedOperandFacts.Integer(new OperandSite(ctx, scope), operand);
    }

    public static void Declared(BindingContext ctx, BodyScope scope, LocalVariable local, Expression? initializer)
    {
        ScopedOperandFacts.Declared(new OperandSite(ctx, scope), local, initializer);
    }

    public static void Learn(BindingContext ctx, BodyScope scope, Expression condition, bool holds)
    {
        ScopedOperandFacts.Learn(new OperandSite(ctx, scope), condition, holds);
    }

    public static IReadOnlySet<string> AssignedNames(StormSyntaxNode? root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        if(root is not null)
        {
            Collect(root, names);
        }

        return names;
    }

    public static IReadOnlySet<string> RefArgumentNames(StormSyntaxNode root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectRefArguments(root, names);
        return names;
    }

    private static void CollectRefArguments(StormSyntaxNode node, HashSet<string> names)
    {
        if(node is RefArgumentArgumentNode argument && LeadingIdentifier(argument.Expression) is { } name)
        {
            _ = names.Add(name);
        }

        if(node is RefRebindStatementNode rebind)
        {
            _ = names.Add(rebind.Name.Identifier.Lexeme);
            if(LeadingIdentifier(rebind.Source) is { } source)
            {
                _ = names.Add(source);
            }
        }

        foreach(var child in node.Children())
        {
            CollectRefArguments(child, names);
        }
    }

    private static void Collect(StormSyntaxNode node, HashSet<string> names)
    {
        if(node is ExpressionNode expression
            && expression.AsAssignmentOrNull() is { Group0: not null } write
            && LeadingIdentifier(write.Target) is { } name)
        {
            _ = names.Add(name);
        }

        if(node is ExchangeStatementNode exchange)
        {
            foreach(var operand in new[] { exchange.Left, exchange.Right })
            {
                if(LeadingIdentifier(operand) is { } exchanged)
                {
                    _ = names.Add(exchanged);
                }
            }
        }

        if(node switch
        {
            TypedTakeDeclarationTakeDeclarationStatementNode typed => LeadingIdentifier(typed.Source),
            InferredTakeDeclarationTakeDeclarationStatementNode inferred => LeadingIdentifier(inferred.Source),
            ForInitializerTypedTakeForInitializerNode typed => LeadingIdentifier(typed.Source),
            ForInitializerInferredTakeForInitializerNode inferred => LeadingIdentifier(inferred.Source),
            PrefixIncrementUnaryNode prefix => LeadingIdentifier(prefix.Operand),
            PostfixNode postfix when postfix.Suffix.Any(suffix => suffix is IncrementSuffixPostfixSuffixNode) => LeadingIdentifier(postfix.Target),
            _ => null,
        } is { } incremented)
        {
            _ = names.Add(incremented);
        }

        var exposed = node switch
        {
            RefArgumentArgumentNode argument => (StormSyntaxNode)argument.Expression,
            TypedVariableDeclarationVariableDeclarationStatementNode { OwnershipSpecifier: RefSpecifierOwnershipSpecifierNode or ReadonlyRefSpecifierOwnershipSpecifierNode } alias => alias.Initializer,
            InferredVariableDeclarationVariableDeclarationStatementNode { OwnershipSpecifier: RefSpecifierOwnershipSpecifierNode or ReadonlyRefSpecifierOwnershipSpecifierNode } alias => alias.Initializer,
            ReturnStatementNode { RefKeyword: not null, Value: { } returned } => returned,
            _ => null,
        };

        if(exposed is not null)
        {
            CollectIdentifiers(exposed, names);
        }

        foreach(var child in node.Children())
        {
            Collect(child, names);
        }
    }

    private static void CollectIdentifiers(StormSyntaxNode node, HashSet<string> names)
    {
        if(node is IdentifierExpressionPrimaryNode identifier)
        {
            _ = names.Add(identifier.Name.Lexeme);
        }

        foreach(var child in node.Children())
        {
            CollectIdentifiers(child, names);
        }
    }

    private static string? LeadingIdentifier(StormSyntaxNode target)
    {
        if(target is IdentifierExpressionPrimaryNode identifier)
        {
            return identifier.Name.Lexeme;
        }

        foreach(var child in target.Children())
        {
            if(LeadingIdentifier(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    internal static bool IsMutable(BindingContext ctx, LocalVariable local)
    {
        return ScopedOperandFacts.Mutable(local.IsRef, ctx.AssignedLocals, local.Name);
    }
}