using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The lambdas C# turns into expression trees. Mist binds a query over an <c>IQueryable</c> to <c>Enumerable</c>, but C#
/// prefers the <c>Queryable</c> method of that name, and a tree admits no <c>try</c>, so a parameter released there would
/// not compile. The provider reads the tree and hands the lambda nothing to release. A lambda inside a tree is part of it.
/// </summary>
internal static class QueriedLambdas
{
    private const string Queryable = "System.Linq.IQueryable";

    private static readonly ILookup<string, bool> Operators = typeof(Queryable).GetMethods()
        .ToLookup(method => method.Name, method => method.ReturnType.IsAssignableTo(typeof(IQueryable)));

    public static IEnumerable<LambdaExpression> In(object root)
    {
        return BodyWalker.DescendantsAndSelf(root).OfType<InvocationExpression>().SelectMany(Of);
    }

    public static IEnumerable<LambdaExpression> Of(InvocationExpression call)
    {
        return call.Arguments.Any(argument => argument is LambdaExpression) && IsQuery(call)
            ? call.Arguments.OfType<LambdaExpression>().SelectMany(BodyWalker.DescendantsAndSelf).OfType<LambdaExpression>() : [];
    }

    public static bool IsInferred(Expression node)
    {
        return node is LocalReferenceExpression { Local.IsPatternBound: true } || Present(node.Type) is AnonymousType;
    }

    public static IMistType Present(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is UnionType union && OptionalUnion.InnerType(union) is { } present ? Present(present) : PurityJudge.DefinitionOf(type);
    }

    public static bool IsQueryable(IMistType type)
    {
        return Implements(type, Queryable);
    }

    public static bool Implements(IMistType type, string contract)
    {
        var present = Present(type);
        return present is AbstractType definition
            ? AbstractInheritance.Reached([definition], interner: null).Any(reached => reached.Definition.FullyQualifiedName == contract)
            : ClrCallbacks.Implements(present, contract);
    }

    private static bool IsQuery(InvocationExpression call)
    {
        return call is { Receiver: MemberAccessExpression { Receiver: var source }, Method: { Name: var name, DeclaringBlock.DeclarationNode: null } }
            && Operators.Contains(name) && IsQueried(source);
    }

    private static bool IsQueried(Expression source)
    {
        return IsQueryable(source.Type) || source switch
        {
            ImplicitConversionExpression { Operator: null } conversion => IsQueried(conversion.Operand),
            SwitchExpression choice => choice.Arms.Any(arm => IsQueried(arm.Result)),
            CoalesceExpression coalesce => IsQueried(coalesce.Left) || IsQueried(coalesce.Right),
            InvocationExpression { Method: { } method } call => Operators[method.Name].Contains(true) && IsQuery(call),
            MemberAccessExpression member => IsInferred(member.Receiver) && Present(source.Type) is AbstractType,
            _ => IsInferred(source) && Present(source.Type) is AbstractType,
        };
    }
}