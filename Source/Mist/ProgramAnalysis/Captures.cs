using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Names declared inside a closure, including nested closures' parameters, are not captures
/// of the enclosing body.
/// </summary>
internal static class Captures
{
    public static IReadOnlyList<object> Inside(LambdaExpression lambda)
    {
        var body = (object?)lambda.Body ?? lambda.Result;

        return body is null ? [] : BodyWalker.DescendantsAndSelf(body).ToList();
    }

    public static IReadOnlyList<object> Inside(LocalFunctionStatement function)
    {
        return BodyWalker.DescendantsAndSelf(function.Body).ToList();
    }

    public static IReadOnlyList<object> Inside(AsyncBlockExpression block)
    {
        return BodyWalker.DescendantsAndSelf(block.Body).ToList();
    }

    public static IReadOnlyList<object> Inside(AsyncExpression lift)
    {
        return BodyWalker.DescendantsAndSelf(lift.Operand).ToList();
    }

    public static (IEnumerable<LocalVariable> Parameters, IReadOnlyList<object> Inside) Of(object node)
    {
        return node switch
        {
            LambdaExpression lambda => (lambda.Parameters, Inside(lambda)),
            LocalFunctionStatement function => (function.Parameters, Inside(function)),
            AsyncBlockExpression block => ([], Inside(block)),
            AsyncExpression lift => ([], Inside(lift)),
            _ => ([], []),
        };
    }

    public static IEnumerable<LocalVariable> Outer(object node)
    {
        var (parameters, inside) = Of(node);
        if(inside.Count == 0)
        {
            return [];
        }

        return Outer(OwnNames(parameters, inside), inside);
    }

    public static IEnumerable<LocalVariable> Outer(IReadOnlySet<LocalVariable> own, IReadOnlyList<object> inside)
    {
        return inside.OfType<LocalReferenceExpression>().Select(reference => reference.Local).Where(local => !own.Contains(local)).Distinct();
    }

    public static HashSet<LocalVariable> OwnNames(IEnumerable<LocalVariable> parameters, IReadOnlyList<object> inside)
    {
        var own = new HashSet<LocalVariable>(parameters, ReferenceEqualityComparer.Instance);

        foreach(var node in inside)
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    _ = own.Add(declaration.Local);
                    break;
                case ForEachStatement loop:
                    _ = own.Add(loop.Variable);
                    break;
                case TupleDeconstructionStatement deconstruction:
                    own.UnionWith(deconstruction.Targets);
                    break;
                case LambdaExpression nested:
                    own.UnionWith(nested.Parameters);
                    break;
                case LocalFunctionStatement nested:
                    own.UnionWith(nested.Parameters);
                    break;
                case WithBlockStatement { Binding: { } binding }:
                    _ = own.Add(binding);
                    break;
                case Pattern { Binding: { } binding }:
                    _ = own.Add(binding);
                    break;
            }
        }

        return own;
    }
}