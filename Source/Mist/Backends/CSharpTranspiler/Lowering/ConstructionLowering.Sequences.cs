using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// <c>Enumerable.Any</c> hands its predicate elements the source may still hold. A collection lends its elements, while a lazy
/// sequence may make each element for the predicate, which then releases it.
/// A lambda C# turns into an expression tree cannot receive that state, and states a field
/// it passes on through a nested lambda, since a tree admits no <c>out</c> variable.
/// A query lambda taking an alias the program passes itself, whatever <c>Any</c> lends, is wrapped as a delegate instead. That binds
/// the call and every later one in its chain to <c>Enumerable</c>, whose lambdas may then hold what no tree admits.
/// A lambda nested in a tree cannot declare the state of an element it passes on, so the state is recorded on the reference. The
/// read passed to Mist code records it, which leaves <c>Any</c> and the rest of the predicate visible to query providers. Where
/// asking the source again could run code or find another sequence, or CLR code may hand the element back to Mist, <c>Any</c> itself records it.
/// A <c>System.Linq</c> operator that always returns a lazy sequence lends nothing, so <c>Any</c> over it stays as written.
/// The same object can arrive again through such a sequence, so a held element in scope is recorded before any other element is read.
/// </summary>
internal static partial class ConstructionLowering
{
    public const string LendingAny = "ǀAny";

    public const string MarkingAny = "ǀAnyHeld";

    public const string LendingElement = "ǀHeld";

    public const string LaterElement = "ǀAfter";

    [ThreadStatic]
    private static HashSet<LambdaExpression>? queriedLambdas;

    [ThreadStatic]
    private static HashSet<LocalVariable>? markedElements;

    [ThreadStatic]
    private static HashSet<LocalVariable>? renamedElements;

    [ThreadStatic]
    private static Dictionary<Expression, ElementRead>? elementReads;

    internal sealed record ElementRead(bool IsHeld, Expression? Source, List<LocalReferenceExpression> Marked);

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
        return WithinQuery && call.Arguments is [.., LambdaExpression { Parameters: [var element] }] && renamedElements!.Contains(element);
    }

    public static ElementRead? ReadOf(Expression value)
    {
        return WithinQuery ? elementReads!.GetValueOrDefault(value) : null;
    }

    private static IMistType? Lent(Method? method, IMistType predicate)
    {
        return AnyPredicate(method, predicate) is { } element && (element is TypeParameter ? aliasedTypes is { Count: > 0 } : PassesAliases(element))
            ? element : null;
    }

    private static IMistType? AnyPredicate(Method? method, IMistType predicate)
    {
        var declared = method is { Name: "Any" } && IsEnumerable(method) && method.ParametersList.Count == (method.ReceiverBlock is null ? 2 : 1);
        return declared && DelegateShape.Of(predicate)?.ParameterTypes is [var element] ? TypeNameEmitter.Closed(element) : null;
    }

    private static bool IsEnumerable(Method method)
    {
        return method is { DeclaringType.FullyQualifiedName: "System.Linq.Enumerable" }
            or { ReceiverBlock: { DeclarationNode: null, NamespaceName: "System.Linq", CarrierName: "Enumerable" } };
    }

    private static bool IsLazy(Expression source)
    {
        return Operands.Unwrapped(source) is InvocationExpression { Method: { } method } && IsEnumerable(method)
            && method.Name is "Where" or "Select" or "SelectMany" or "OfType" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending";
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

    private static void DiscoverQueryElements(ProgramModel.Model.ProgramModel model, IReadOnlyList<object> nodes)
    {
        markedElements = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        renamedElements = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        elementReads = new Dictionary<Expression, ElementRead>(ReferenceEqualityComparer.Instance);
        var isCalledBack = new Lazy<bool>(() => MayHandBack(model, nodes));
        var writes = new Lazy<ILookup<object, Expression?>>(() => SlotWrites(model, countsFirst: false));
        var stored = new Lazy<ILookup<object, Expression?>>(() => SlotWrites(model, countsFirst: true));
        var releases = new Lazy<bool>(() => isCalledBack.Value || MayRelease(nodes));
        var held = new List<(LocalReferenceExpression Read, IReadOnlyList<object> Scope, List<LocalReferenceExpression> Carriers)>();
        foreach(var call in nodes.OfType<InvocationExpression>())
        {
            if(call is not { Arguments: [.., LambdaExpression { Parameters: [var element] } lambda], ParameterTypes: [.., var predicate] }
                || !queriedLambdas!.Contains(lambda) || QueriedLambdas.Of(call).Any() || AnyPredicate(call.Method, predicate) is null)
            {
                continue;
            }

            var nested = BodyWalker.DescendantsAndSelf(lambda).ToList();
            var passed = nested.SelectMany(MistArguments).Where(argument => Passes(argument, element)).ToList();
            if(passed.Count == 0)
            {
                continue;
            }

            _ = markedElements.Add(element);
            var source = call.Arguments is [var sequence, _] ? sequence : Operands.ReceiverOf(call);
            if(source is not null && IsLazy(source))
            {
                continue;
            }

            var holds = source is not null && (HoldsElements(source.Type, element.Type) || HoldsElements(Operands.Unwrapped(source).Type, element.Type));
            var reads = passed.SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>()
                .Where(read => ReferenceEquals(aliasReads!.GetValueOrDefault(read), element)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
            var carriers = new List<LocalReferenceExpression>();
            if(HoldsPayload(element.Type) || !(holds || (source is not null && IsRepeatable(source, element.Type, writes.Value))) || NeedsMarkFirst(nested, element, reads, isCalledBack)
                || (releases.Value && RunsUnmarked(nested, reads, stored, carriers)))
            {
                _ = renamedElements.Add(element);
                continue;
            }

            foreach(var read in reads.Cast<LocalReferenceExpression>())
            {
                elementReads[read] = new ElementRead(IsHeld: true, holds ? null : source, []);
            }

            held.Add(((LocalReferenceExpression)reads.First(), nested, carriers));
        }

        foreach(var (marked, scope, carriers) in held)
        {
            foreach(var read in scope.SelectMany(MistArguments).SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>()
                .Where(read => aliasReads!.GetValueOrDefault(read) is { } source && FlagOf(source) is null).Distinct())
            {
                _ = elementReads.TryAdd(read, new ElementRead(IsHeld: false, Source: null, []));
                if(elementReads[read] is { IsHeld: false, Marked: var earlier })
                {
                    earlier.Add(marked);
                }
            }

            foreach(var carrier in carriers.Distinct())
            {
                _ = elementReads.TryAdd(carrier, new ElementRead(IsHeld: false, Source: null, []));
                if(!elementReads[carrier].Marked.Contains(marked))
                {
                    elementReads[carrier].Marked.Add(marked);
                }
            }
        }
    }

    private static bool NeedsMarkFirst(IReadOnlyList<object> nodes, LocalVariable element, HashSet<object> reads, Lazy<bool> isCalledBack)
    {
        if(nodes.Any(RunsCapturedSequence))
        {
            return true;
        }

        var inspected = nodes.SelectMany(Inspected).SelectMany(Operands.Selected).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var others = nodes.OfType<LocalReferenceExpression>()
            .Where(read => ReferenceEquals(read.Local, element) && !reads.Contains(read) && !inspected.Contains(read)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        if(others.Count == 0)
        {
            return false;
        }

        others.ExceptWith(nodes.OfType<InvocationExpression>().Where(call => MistArguments(call).Count == 0).SelectMany(call => call.Arguments).Select(Operands.Unwrapped));
        return others.Count > 0 || isCalledBack.Value;
    }

    private static bool RunsCapturedSequence(object node)
    {
        return node is InvocationExpression { Method: { } method } call && IsEnumerable(method)
            && (method.ReceiverBlock is null ? call.Arguments.FirstOrDefault() : Operands.ReceiverOf(call)) is { } source && IsCaptured(source)
            && EnumerableElement.Of(source.Type) is { } element && PassesAliases(element) && !HoldsElements(source.Type, element);
    }

    private static bool IsCaptured(Expression source)
    {
        return Operands.Unwrapped(source) switch
        {
            LocalReferenceExpression { Local: var local } => !queriedLambdas!.Any(lambda => lambda.Parameters.Contains(local)),
            MemberAccessExpression access => IsCaptured(access.Receiver),
            FieldReferenceExpression or PropertyReferenceExpression or ThisExpression or TypeReferenceExpression => true,
            _ => false,
        };
    }

    private static IReadOnlyList<Expression> Inspected(object node)
    {
        return node switch
        {
            MemberAccessExpression access => [access.Receiver],
            BinaryExpression { Operator: null } comparison => [comparison.Left, comparison.Right],
            IsPatternExpression test when BodyWalker.DescendantsAndSelf(test.Pattern).All(StaysInTest) => [test.Scrutinee],
            _ => [],
        };
    }

    private static bool StaysInTest(object part)
    {
        return part is not Pattern pattern || pattern is TypeTestPattern { Binding: null, Refinement: null } or NegatedPattern or ComparisonPattern;
    }

    private static bool MayHandBack(ProgramModel.Model.ProgramModel model, IReadOnlyList<object> nodes)
    {
        return EmittedSources.Types(model).OfType<ConcreteType>().Any(AnswersClr) || nodes.Any(ComparesForClr);
    }

    private static bool AnswersClr(ConcreteType type)
    {
        var received = ConformanceAnalyzer.ReceiverChain(type).SelectMany(entry => entry.Type.MethodsList)
            .Where(method => method.ParametersList.Exists(ReceivedFromClr)).ToList();
        return received.Exists(ReceivesFromClr) || (received.Count > 0 && AbstractInheritance.Reached(Implemented(type), interner: null)
            .Any(reached => reached.Definition.Assembly.Kind == MistAssemblyKind.Ambient
                && reached.Definition.MethodsList.Exists(slot => received.Exists(method => method.ParametersList.Count == slot.ParametersList.Count))));
    }

    private static bool ComparesForClr(object node)
    {
        var arguments = node switch
        {
            InvocationExpression { Method: not null } call when MistArguments(call).Count == 0 => call.Arguments,
            NewExpression { Constructor.DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } creation => creation.Arguments,
            _ => [],
        };
        return arguments.Any(argument => DelegateShape.Of(argument.Type)?.ParameterTypes is { Count: > 1 } parameters && parameters.Any(PassesAliases));
    }

    private static IEnumerable<IMistType> Implemented(IMistType type)
    {
        return ConformanceAnalyzer.ReceiverChain(type).SelectMany(entry => entry.Type.BaseAbstractTypes
            .Concat(entry.Type.ConformancesList.Select(conformance => conformance.AbstractType)).Select(implemented => entry.Substitution.Apply(implemented, interner: null)));
    }

    private static bool HoldsElements(IMistType source, IMistType element)
    {
        var roots = PurityJudge.DefinitionOf(source) is AbstractType ? [source] : Implemented(source);
        return AbstractInheritance.Reached(roots, interner: null).Any(reached => reached.Definition.FullyQualifiedName switch
        {
            "System.Collections.ICollection" => true,
            "System.Collections.Generic.ICollection<>" or "System.Collections.Generic.IReadOnlyCollection<>" =>
                reached.Type is ConstructedType { TypeArguments: [var held] } && TypeIdentity.Same(held, element),
            _ => false,
        });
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
        writer.WriteLine($"public static T {LendingElement}<T>(T item) => PassToClr(Read(item, false)).Value;");
        writer.WriteLine($"public static T {LendingElement}<T>(T item, {sequence}<T> source) => source is null || HoldsElements(source) ? {LendingElement}(item) : item;");
        writer.WriteLine($"public static T {LaterElement}<T, TMarked>(T item, TMarked marked) => item;");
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
        return IsQueryInput(value) && markedElements!.Contains(aliasReads![value]!);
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