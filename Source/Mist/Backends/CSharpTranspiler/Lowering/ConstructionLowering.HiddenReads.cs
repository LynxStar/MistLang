using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Code a predicate runs may read the element it is testing out of another sequence and release it, so the element is recorded
/// before that code. Recording it on the source hides <c>Any</c> from query providers. That is why it takes both a program that can
/// release an element CLR code hands it and a call whose body is not known to leave every sequence alone.
/// </summary>
internal static partial class ConstructionLowering
{
    private static bool MayRelease(IReadOnlyList<object> nodes)
    {
        var lent = nodes.OfType<InvocationExpression>().Where(LendsHeld).SelectMany(call => call.Arguments).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var kept = lent.OfType<LambdaExpression>().SelectMany(lambda => lambda.Parameters).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.Any(node => ReceivesElement(node, lent))
            || queriedLambdas!.SelectMany(BodyWalker.DescendantsAndSelf).SelectMany(MistArguments).Select(QueryRead).Any(read => read is not null && !kept.Contains(aliasReads![read]!));
    }

    private static bool LendsHeld(InvocationExpression call)
    {
        return call is { ParameterTypes: [.., var predicate] } && AnyPredicate(call.Method, predicate) is { } element && SourceOf(call) is { } source
            && (HoldsElements(source.Type, element) || HoldsElements(Operands.Unwrapped(source).Type, element));
    }

    private static Expression? SourceOf(InvocationExpression call)
    {
        return call.Method?.ReceiverBlock is null ? call.Arguments.FirstOrDefault() : Operands.ReceiverOf(call);
    }

    private static bool ReceivesElement(object node, HashSet<object> lent)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call when IsClr(method) => MayBeElement(call.Type) || call.Arguments.Any(takesElement),
            NewExpression { Constructor.DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } creation => creation.Arguments.Any(takesElement),
            MemberAccessExpression { Member: PropertyResult { Property.DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } } access => MayBeElement(access.Type),
            ForEachStatement { Collection.Type: var type } => EnumerableElement.Of(type) is { } element && MayBeElement(element) && !HoldsElements(type, element),
            _ => false,
        };

        bool takesElement(Expression argument)
        {
            var function = Operands.Unwrapped(argument);
            return !lent.Contains(argument) && !(function is LambdaExpression lambda && queriedLambdas!.Contains(lambda))
                && DelegateShape.Of(argument.Type)?.ParameterTypes.Any(MayBeElement) == true;
        }
    }

    private static bool MayBeElement(IMistType type)
    {
        return type is TypeParameter || PassesAliases(type);
    }

    private static bool IsClr(Method method)
    {
        return EntersClr(method) || method.ReceiverBlock is { DeclarationNode: null };
    }

    private static LocalReferenceExpression? QueryRead(Expression argument)
    {
        return Operands.Unwrapped(argument) is LocalReferenceExpression read && aliasReads!.GetValueOrDefault(read) is { } source && FlagOf(source) is null ? read : null;
    }

    private static bool RunsUnmarked(
        IReadOnlyList<object> nodes, HashSet<object> reads, Lazy<ILookup<object, Expression?>> writes, List<LocalReferenceExpression> carriers)
    {
        foreach(var node in nodes.Where(node => new HiddenCode(writes).RunsCode(node)))
        {
            var passed = MistArguments(node).Select(QueryRead).OfType<LocalReferenceExpression>().ToList();
            if(passed.Exists(reads.Contains))
            {
                continue;
            }

            if((passed.FirstOrDefault() ?? CalledLocal(node)) is not { } carrier)
            {
                return true;
            }

            carriers.Add(carrier);
        }

        return false;
    }

    private static LocalReferenceExpression? CalledLocal(object node)
    {
        return node is InvocationExpression { Method: null, Receiver: LocalReferenceExpression function } ? function : null;
    }

    private sealed class HiddenCode(Lazy<ILookup<object, Expression?>> writes)
    {
        private readonly HashSet<object> entered = new(ReferenceEqualityComparer.Instance);

        public bool RunsCode(object node)
        {
            return node switch
            {
                InvocationExpression { Method: null } call => call.Receiver.Type is not IFunctionType { IsPure: true },
                InvocationExpression { Method: { } method } call when IsClr(method) => call.Arguments.Append(Operands.ReceiverOf(call)).Any(MayCallBack),
                InvocationExpression { Method: { } method } => !method.Modifiers.IsPure && (method.DeclaringType is AbstractType || HoldsReference(method.ReturnType)
                    || method.ParametersList.Exists(parameter => HoldsReference(parameter.Type)) || BodyRunsCode(method.Body)),
                NewExpression { Constructor.DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } creation => creation.Arguments.Any(MayCallBack),
                PropertyReferenceExpression { Property: var property } => GetterRunsCode(property),
                ExtensionPropertyAccessExpression { Property: var property } => GetterRunsCode(property),
                MemberAccessExpression { Member: PropertyResult { Property.DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } } access => MayCallBack(access.Receiver),
                MemberAccessExpression { Member: PropertyResult { Property: var property } } => GetterRunsCode(property),
                BinaryExpression binary => binary.AmbiguousOperators.Count > 0 || IsWritten(binary.Operator),
                UnaryExpression unary => unary.AmbiguousOperators.Count > 0 || IsWritten(unary.Operator),
                CastExpression cast => cast.AmbiguousOperators.Count > 0 || IsWritten(cast.Operator),
                ImplicitConversionExpression conversion => conversion.AmbiguousOperators.Count > 0 || IsWritten(conversion.Operator),
                IndexExpression index => index.Indexer is { Modifiers.IsIntrinsic: false, DeclaringType.Assembly.Kind: not MistAssemblyKind.Ambient } || MayCallBack(index.Receiver),
                InterpolatedStringHole hole => MayCallBack(hole.Expression),
                LocalDeclarationStatement declaration => HoldsReference(declaration.Local.Type),
                MemberAccessExpression or LocalReferenceExpression or FieldReferenceExpression or BackingFieldReferenceExpression or ThisExpression or LiteralExpression
                    or VoidLiteralExpression or DefaultExpression or TypeLiteralExpression or TypeReferenceExpression or NamespaceReferenceExpression
                    or FunctionReferenceExpression or MethodReferenceExpression or MethodGroupExpression or LambdaExpression or AsExpression or CoalesceExpression
                    or InterpolatedStringExpression or InterpolatedStringText or IsPatternExpression or SwitchExpression or SwitchArm
                    or TypeTestPattern or NegatedPattern or ComparisonPattern or ConjunctionPattern or DisjunctionPattern or CatchAllPattern
                    or Block or ReturnStatement or IfStatement or ExpressionStatement => false,
                _ => true,
            };
        }

        private static bool IsWritten(Method? called)
        {
            return called is not null && !EntersClr(called);
        }

        private bool GetterRunsCode(Property property)
        {
            return property.DeclaringType is AbstractType
                || (property is not { Getter.IsAuto: true } && BodyRunsCode((object?)property.Getter?.Body ?? property.Getter?.ExpressionBody));
        }

        private bool BodyRunsCode(object? body)
        {
            return body is null || (entered.Add(body) && BodyWalker.DescendantsAndSelf(body).Any(RunsCode));
        }

        private bool MayCallBack(Expression? operand)
        {
            return operand is not null && Operands.Unwrapped(operand) is not (LambdaExpression or TypeReferenceExpression or LiteralExpression)
                && !(Operands.Unwrapped(operand) is InvocationExpression { Method: { } method } && IsEnumerable(method))
                && !StoresCollections(Operands.Unwrapped(operand)) && !IsInert(TypeNameEmitter.Closed(Operands.Unwrapped(operand).Type));
        }

        private bool StoresCollections(Expression source)
        {
            return EnumerableElement.Of(source.Type) is { } element && StorageOf(source) is Field { DeclaringType: ConcreteType } or Property { Getter.IsAuto: true, DeclaringType: ConcreteType }
                && writes.Value[StorageOf(source)!].All(value => value is not null && IsInert(TypeNameEmitter.Closed(Operands.Unwrapped(value).Type)) && HoldsElements(Operands.Unwrapped(value).Type, element));
        }

        private static bool IsInert(IMistType type)
        {
            if(UnionMembers.Of(type) is { } members)
            {
                return members.All(member => OptionalUnion.IsVoid(member) || IsInert(member));
            }

            var isHeld = type is not ConstructedType { TypeArguments: var arguments } || arguments.All(IsInert);
            return isHeld && PurityJudge.DefinitionOf(type) switch
            {
                EnumType => true,
                AbstractType => EnumerableElement.Of(type) is { } element && HoldsElements(type, element),
                ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } declared =>
                    !ConformanceAnalyzer.ReceiverChain(declared).SelectMany(entry => entry.Type.MethodsList).Any(NativeSlotFills.Fills),
                StructType or { FullyQualifiedName: "System.String" } => true,
                ClassType => EnumerableElement.Of(type) is { } element && HoldsElements(type, element),
                _ => false,
            };
        }
    }
}