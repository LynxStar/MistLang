using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// <c>Enumerable.Any</c> hands its predicate elements the source may still hold. Only the running program knows whether it
/// does: a collection keeps what it yields, so its elements are lent, while a lazy sequence may make each element for the
/// predicate, which then releases it. A lambda C# turns into an expression tree cannot receive that state, and states a field
/// it passes on through a nested lambda, since a tree admits no <c>out</c> variable.
/// A query lambda taking an alias the program passes itself, whatever <c>Any</c> lends, is wrapped as a delegate instead. That binds
/// the call and every later one in its chain to <c>Enumerable</c>, whose lambdas may then hold what no tree admits.
/// A lambda nested in a tree cannot declare the state of an element it passes on, so its predicate first states it on the reference.
/// No property of a wrapped query tells whether EF Core or LINQ to Objects runs it, so that statement is <c>mark || true</c>: EF Core
/// drops it unread before translating, while a compiled tree runs it. <c>Any</c> itself marks where reading the source again could be seen.
/// </summary>
internal static partial class ConstructionLowering
{
    public const string LendingAny = "ǀAny";

    public const string MarkingAny = "ǀAnyHeld";

    public const string Mark = "ǀMark";

    public const string UsesEfCore = "ǀUsesEfCore";

    [ThreadStatic]
    private static HashSet<LambdaExpression>? queriedLambdas;

    [ThreadStatic]
    private static Dictionary<LocalVariable, InvocationExpression>? markedElements;

    [ThreadStatic]
    private static (InvocationExpression? Query, bool ForProvider) written;

    [field: ThreadStatic]
    public static bool WithinQuery { get; private set; }

    public static bool States(IReadOnlyList<Expression> arguments)
    {
        return arguments.Any(argument => Carries(TypeNameEmitter.Closed(argument.Type)) || StatesArgument(argument)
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

    public static bool IsWrittenTwice(InvocationExpression query)
    {
        return !WithinQuery && !ReferenceEquals(written.Query, query) && markedElements is { Count: > 0 }
            && QueriedLambdas.Of(query).Any(lambda => lambda.Parameters is [var element] && markedElements.ContainsKey(element));
    }

    public static IDisposable Write(InvocationExpression query, bool forProvider)
    {
        return new WrittenQuery(query, forProvider);
    }

    private sealed class WrittenQuery : IDisposable
    {
        private readonly (InvocationExpression?, bool) enclosing = written;

        public WrittenQuery(InvocationExpression query, bool forProvider)
        {
            written = (query, forProvider);
        }

        public void Dispose()
        {
            written = enclosing;
        }
    }

    public static IMistType? LentElement(InvocationExpression call)
    {
        return call.ParameterTypes is [.., var predicate] && !QueriedLambdas.Of(call).Any() && (!(WithinQuery && call.Arguments is [.., LambdaExpression]) || MarksElements(call)) ? Lent(call.Method, predicate) : null;
    }

    public static IMistType? LentElement(FunctionReferenceExpression group)
    {
        return group.Type is IFunctionType { ParameterTypes: [.., var predicate] } ? Lent(group.Method, predicate) : null;
    }

    public static bool MarksElements(InvocationExpression call)
    {
        return WithinQuery && !written.ForProvider && call.Arguments is [.., LambdaExpression { Parameters: [var element] }] && markedElements!.ContainsKey(element) && !MarksInPredicate(call);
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

    private static void DiscoverMarkedElements(IReadOnlyList<object> nodes)
    {
        markedElements = nodes.OfType<InvocationExpression>()
            .Where(call => call is { Arguments: [.., LambdaExpression lambda], ParameterTypes: [.., var predicate] }
                && queriedLambdas!.Contains(lambda) && !QueriedLambdas.Of(call).Any() && AnyPredicate(call.Method, predicate) is not null)
            .Where(call => call.Arguments[^1] is LambdaExpression { Parameters: [var element] } lambda && BodyWalker.DescendantsAndSelf(lambda).SelectMany(MistArguments).Any(argument => Passes(argument, element)))
            .DistinctBy<InvocationExpression, LocalVariable>(ElementOf, ReferenceEqualityComparer.Instance)
            .ToDictionary<InvocationExpression, LocalVariable>(ElementOf, ReferenceEqualityComparer.Instance);
    }

    private static LocalVariable ElementOf(InvocationExpression call)
    {
        return ((LambdaExpression)call.Arguments[^1]).Parameters[0];
    }

    private static IReadOnlyList<Expression> MistArguments(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } when EntersClr(method) || method.ReceiverBlock is { DeclarationNode: null } => [],
            InvocationExpression call => call.Arguments,
            NewExpression { Constructor.DeclaringType.Assembly.Kind: not MistAssemblyKind.Ambient } creation => creation.Arguments,
            _ => [],
        };
    }

    private static bool Passes(Expression argument, LocalVariable element)
    {
        return aliasArguments!.Contains(argument)
            && BodyWalker.DescendantsAndSelf(argument).OfType<LocalReferenceExpression>().Any(read => ReferenceEquals(aliasReads!.GetValueOrDefault(read), element));
    }

    private static void EmitLendingAny(CSharpWriter writer)
    {
        var sequence = TypeNames.Of("System.Collections.Generic.IEnumerable");
        var function = TypeNames.Of("System.Func");
        var enumerable = TypeNames.Of("System.Linq.Enumerable");
        writer.WriteLine($"public static bool {LendingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate)");
        using(writer.Block())
        {
            writer.WriteLine("if (predicate is null || !HoldsElements(source))");
            using(writer.Block())
            {
                writer.WriteLine($"return {enumerable}.Any(source, predicate!);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"return {enumerable}.Any(source, item => Invoke(Call.Lend<T>(), predicate, item, static (apply, value) => apply(value)));");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static bool {MarkingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate) => {MarkingAny}(source, predicate, static value => value);");
        writer.WriteLine($"public static bool {MarkingAny}<T>(this {sequence}<T> source, {function}<T, bool> predicate, {function}<T, object?> payload)");
        using(writer.Block())
        {
            writer.WriteLine($"return {enumerable}.Any(source, HoldsElements(source) ? item => predicate(PassToClr(Read(item, false), payload).Value) : predicate);");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static bool {Mark}<T>({sequence}<T>? source, T item) => {Mark}(source, item, static value => value);");
        writer.WriteLine($"public static bool {Mark}<T>({sequence}<T>? source, T item, {function}<T, object?> payload)");
        using(writer.Block())
        {
            writer.WriteLine("if (source is null || HoldsElements(source))");
            using(writer.Block())
            {
                writer.WriteLine("_ = PassToClr(Read(item, false), payload);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("return true;");
        }

        writer.WriteBlankLine();
        var queryable = TypeNames.Of("System.Linq.IQueryable");
        writer.WriteLine($"public static bool {UsesEfCore}<T>(T source, out T read)");
        using(writer.Block())
        {
            writer.WriteLine("read = source;");
            writer.WriteLine($"if (!typeof({queryable}).IsAssignableFrom(typeof(T)) || source is not {queryable} query)");
            using(writer.Block())
            {
                writer.WriteLine("return false;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("var assembly = query.GetType().Assembly;");
            writer.WriteLine("return assembly.GetName().Name == \"Microsoft.EntityFrameworkCore\"");
            writer.WriteLine("    && query.Provider.GetType() is { Assembly: var owner, FullName: \"Microsoft.EntityFrameworkCore.Query.Internal.EntityQueryProvider\" }");
            writer.WriteLine("    && owner == assembly;");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"private static bool HoldsElements<T>({sequence}<T> source) => source is {TypeNames.Of("System.Collections.Generic.ICollection")}<T> or {TypeNames.Of("System.Collections.Generic.IReadOnlyCollection")}<T> or {TypeNames.Of("System.Collections.ICollection")};");
        writer.WriteBlankLine();
        writer.WriteLine($"public static T Within<T>({function}<Call, T> call) => call(Call.Create());");
        writer.WriteLine($"public static void Within({TypeNames.Of("System.Action")}<Call> call) => call(Call.Create());");
        writer.WriteBlankLine();
    }

    private static bool IsQueryInput(Expression value)
    {
        return WithinQuery && aliasReads?.GetValueOrDefault(value) is { } source && FlagOf(source) is null;
    }

    public static bool IsMarkedElement(Expression value)
    {
        return IsQueryInput(value) && markedElements!.ContainsKey(aliasReads![value]!);
    }

    private static void DiscoverQueries(IReadOnlyList<object> nodes)
    {
        queriedLambdas = new HashSet<LambdaExpression>(nodes.OfType<InvocationExpression>().Where(call => QueriedLambdas.Of(call).Any())
            .Select(call => call.Arguments.OfType<LambdaExpression>().SelectMany(BodyWalker.DescendantsAndSelf).ToList())
            .Where(query => query.TrueForAll(StaysInQuery)).SelectMany(query => query).OfType<LambdaExpression>(), ReferenceEqualityComparer.Instance);
    }

    private static bool StaysInQuery(object node)
    {
        return node switch
        {
            LambdaExpression lambda => !((lambda.UnionCarrierDelegateType ?? lambda.Type) is IFunctionType function && BodyEmitter.TracksDelegate(function)),
            InvocationExpression call => !PassesAliases(call.Type) && call.Arguments.All(StatesFieldOnly),
            NewExpression creation => !PassesAliases(creation.Type) && creation.Arguments.All(StatesFieldOnly),
            ArrayLiteralExpression literal => !PassesAliases(literal.ElementType),
            _ => true,
        };
    }

    private static bool StatesFieldOnly(Expression argument)
    {
        return !(PassesAliases(argument.Type) || aliasArguments!.Contains(argument))
            || (ReadsSlot(Operands.Unwrapped(argument)) && !HasValueArm(argument.Type));
    }
}