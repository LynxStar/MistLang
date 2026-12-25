using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// <c>Enumerable.Any</c> hands its predicate elements the source may still hold. Only the running program knows whether it
/// does: a collection keeps what it yields, so its elements are lent, while a lazy sequence may make each element for the
/// predicate, which then releases it. A lambda C# turns into an expression tree cannot receive that state, and states an alias
/// it passes on through a nested lambda, since a tree admits no <c>out</c> variable.
/// </summary>
internal static partial class ConstructionLowering
{
    public const string LendingAny = "ǀAny";

    [ThreadStatic]
    private static HashSet<LambdaExpression>? queriedLambdas;

    [field: ThreadStatic]
    public static bool WithinQuery { get; private set; }

    public static bool States(IReadOnlyList<Expression> arguments)
    {
        return arguments.Any(argument => Carries(TypeNameEmitter.Closed(argument.Type)) || StatesAlias(argument)
            || (!WithinQuery && (PassesAliases(TypeNameEmitter.Closed(argument.Type)) || MayHoldAlias(Operands.Unwrapped(argument)))));
    }

    public static IDisposable? EnterQuery(LambdaExpression lambda)
    {
        return !WithinQuery && queriedLambdas?.Contains(lambda) == true ? new QueryScope() : null;
    }

    private sealed class QueryScope : IDisposable
    {
        public QueryScope()
        {
            WithinQuery = true;
        }

        public void Dispose()
        {
            WithinQuery = false;
        }
    }

    public static IMistType? LentElement(InvocationExpression call)
    {
        return call.ParameterTypes is [.., var predicate] && !QueriedLambdas.Of(call).Any() && !(WithinQuery && call.Arguments is [.., LambdaExpression]) ? Lent(call.Method, predicate) : null;
    }

    public static IMistType? LentElement(FunctionReferenceExpression group)
    {
        return group.Type is IFunctionType { ParameterTypes: [.., var predicate] } ? Lent(group.Method, predicate) : null;
    }

    private static IMistType? Lent(Method? method, IMistType predicate)
    {
        return AnyPredicate(method, predicate) is { } element && (element is TypeParameter ? aliasedTypes is { Count: > 0 } : PassesAliases(element))
            ? element : null;
    }

    private static IMistType? AnyPredicate(Method? method, IMistType predicate)
    {
        var declared = method switch
        {
            { Name: "Any", DeclaringType.FullyQualifiedName: "System.Linq.Enumerable", ParametersList.Count: 2 } => true,
            { Name: "Any", ReceiverBlock: { DeclarationNode: null, NamespaceName: "System.Linq", CarrierName: "Enumerable" }, ParametersList.Count: 1 } => true,
            _ => false,
        };
        return declared && DelegateShape.Of(predicate)?.ParameterTypes is [var element] ? TypeNameEmitter.Closed(element) : null;
    }

    private static void DiscoverLentElements(IReadOnlyList<object> nodes)
    {
        var elements = nodes.Select(node => node switch
        {
            InvocationExpression { ParameterTypes: [.., var predicate] } call when !QueriedLambdas.Of(call).Any() => AnyPredicate(call.Method, predicate),
            FunctionReferenceExpression { Type: IFunctionType { ParameterTypes: [.., var predicate] } } group => AnyPredicate(group.Method, predicate),
            _ => null,
        }).OfType<IMistType>().ToList();

        if(elements.Exists(element => element is TypeParameter))
        {
            elements.AddRange(nodes.OfType<Expression>().Where(node => node is LambdaExpression or FunctionReferenceExpression)
                .SelectMany(function => DelegateShape.Of(function.Type)?.ParameterTypes ?? []));
        }

        aliasedTypes!.UnionWith(elements.Where(HoldsReference).SelectMany(AliasKeys));
    }

    private static void EmitLendingAny(CSharpWriter writer)
    {
        var sequence = TypeNames.Of("System.Collections.Generic.IEnumerable");
        var function = TypeNames.Of("System.Func");
        var enumerable = TypeNames.Of("System.Linq.Enumerable");
        writer.WriteLine($"public static bool {LendingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate)");
        using(writer.Block())
        {
            writer.WriteLine($"if (predicate is null || source is not ({TypeNames.Of("System.Collections.Generic.ICollection")}<T> or {TypeNames.Of("System.Collections.Generic.IReadOnlyCollection")}<T> or {TypeNames.Of("System.Collections.ICollection")}))");
            using(writer.Block())
            {
                writer.WriteLine($"return {enumerable}.Any(source, predicate!);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"return {enumerable}.Any(source, item => Invoke(Call.Lend<T>(), predicate, item, static (apply, value) => apply(value)));");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static T Within<T>({function}<Call, T> call) => call(Call.Create());");
        writer.WriteLine($"public static void Within({TypeNames.Of("System.Action")}<Call> call) => call(Call.Create());");
        writer.WriteBlankLine();
    }

    private static bool IsQueryInput(Expression value)
    {
        return WithinQuery && aliasReads?.GetValueOrDefault(value) is { } source && FlagOf(source) is null;
    }

    private static void DiscoverTrees(IReadOnlyList<object> nodes)
    {
        queriedLambdas = new HashSet<LambdaExpression>(nodes.OfType<InvocationExpression>().Where(call => QueriedLambdas.Of(call).Any())
            .SelectMany(call => call.Arguments.OfType<LambdaExpression>()).Where(IsTree)
            .SelectMany(BodyWalker.DescendantsAndSelf).OfType<LambdaExpression>(), ReferenceEqualityComparer.Instance);
    }

    private static bool IsTree(LambdaExpression query)
    {
        return BodyWalker.DescendantsAndSelf(query).All(node => node switch
        {
            LambdaExpression lambda => lambda is { Result: not null, IsAsync: false },
            SwitchExpression or AssignmentExpression or ReplaceExpression or ArrayLiteralExpression or MemberAccessExpression { IsConditional: true } => false,
            IsPatternExpression { Pattern: not TypeTestPattern { Binding: null } } => false,
            InvocationExpression { Method.DeclarationNode: LocalFunctionDeclarationNode } or InvocationExpression { Method: null, Arguments.Count: > 8 } => false,
            Expression value when aliasArguments!.Contains(value) => StatesAliasInTree(Operands.Unwrapped(value), query),
            _ => true,
        });
    }

    private static bool StatesAliasInTree(Expression value, LambdaExpression query)
    {
        return aliasReads!.TryGetValue(value, out var source)
            ? source is null ? value is not (IndexExpression or LocalReferenceExpression { Local.IsIterationVariable: true }) && !HasValueArm(value.Type) : query.Parameters.Contains(source)
            : value is LocalReferenceExpression { Local.Parameter: not null };
    }
}