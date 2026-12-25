using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// <c>Enumerable.Any</c> hands its predicate elements the source may still hold. Only the running program knows whether it
/// does: a collection keeps what it yields, so its elements are lent, while a lazy sequence may make each element for the
/// predicate, which then releases it. A lambda C# turns into an expression tree admits none of this and stays untracked.
/// </summary>
internal static partial class ConstructionLowering
{
    public const string LendingAny = "ǀAny";

    [ThreadStatic]
    private static HashSet<LambdaExpression>? queriedLambdas;

    [ThreadStatic]
    private static bool withinQuery;

    public static IDisposable? EnterQuery(LambdaExpression lambda)
    {
        return !withinQuery && queriedLambdas?.Contains(lambda) == true ? new QueryScope() : null;
    }

    private sealed class QueryScope : IDisposable
    {
        public QueryScope()
        {
            withinQuery = true;
        }

        public void Dispose()
        {
            withinQuery = false;
        }
    }

    public static IMistType? LentElement(InvocationExpression call)
    {
        return call.ParameterTypes is [.., var predicate] && !QueriedLambdas.Of(call).Any() ? Lent(call.Method, predicate) : null;
    }

    public static IMistType? LentElement(FunctionReferenceExpression group)
    {
        return group.Type is IFunctionType { ParameterTypes: [.., var predicate] } ? Lent(group.Method, predicate) : null;
    }

    private static IMistType? Lent(Method? method, IMistType predicate)
    {
        return AnyPredicate(method, predicate) is { } element && (element is TypeParameter ? aliasedTypes is { Count: > 0 } && !withinQuery : PassesAliases(element))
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
        queriedLambdas = new HashSet<LambdaExpression>(nodes.OfType<InvocationExpression>().SelectMany(QueriedLambdas.Of), ReferenceEqualityComparer.Instance);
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
        writer.WriteLine($"public static bool {LendingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate) => {LendingAny}(source, predicate, typeof(T).IsValueType ? null : static item => item);");
        writer.WriteLine($"public static bool {LendingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate, {function}<T, object?>? payload)");
        using(writer.Block())
        {
            writer.WriteLine($"if (predicate is null || payload is null || source is not ({TypeNames.Of("System.Collections.Generic.ICollection")}<T> or {TypeNames.Of("System.Collections.Generic.IReadOnlyCollection")}<T> or {TypeNames.Of("System.Collections.ICollection")}))");
            using(writer.Block())
            {
                writer.WriteLine($"return {enumerable}.Any(source, predicate!);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"return {enumerable}.Any(source, item =>");
            using(writer.Block())
            {
                writer.WriteLine("var call = Call.Create();");
                writer.WriteLine($"return Invoke(call, predicate, call.Argument(0, (item, (State)(payload(item) is {TypeNames.Of("System.ValueType")}))), static (apply, value) => apply(value));");
            }

            writer.WriteLine(");");
        }

        writer.WriteBlankLine();
    }
}