using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a predicate can mark its own element. A type that is always a collection needs no look at the source. Any other
/// source is read again for each element, so it may only read storage or build a deferred sequence.
/// </summary>
internal static partial class ConstructionLowering
{
    private static readonly string[] Collections =
        ["System.Collections.Generic.ICollection<>", "System.Collections.Generic.IReadOnlyCollection<>", "System.Collections.ICollection"];

    private static readonly HashSet<string> DeferredOperators =
        ["Where", "Select", "SelectMany", "OfType", "Cast", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Skip", "Take", "Distinct",
            "Concat", "Union", "Intersect", "Except"];

    public static (IMistType Element, Expression? Source)? MarkedBy(LambdaExpression lambda)
    {
        return WithinQuery && !written.ForProvider && lambda.Parameters is [var element] && markedElements!.GetValueOrDefault(element) is { } call
            && Lent(call.Method, call.ParameterTypes![^1]) is { } lent && MarksInPredicate(call)
            ? (lent, IsCollection(SourceOf(call)!.Type) ? null : SourceOf(call)) : null;
    }

    private static bool MarksInPredicate(InvocationExpression call)
    {
        return SourceOf(call) is { } source && ConvertedReceivers.Of(call.Method, source.Type) is null && DynamicOperands.ExtendedAs(call.Method, source) is null
            && (IsCollection(source.Type) || (ReadsAgain(source) && !Hides(((LambdaExpression)call.Arguments[^1]).Parameters[0], source)));
    }

    private static Expression? SourceOf(InvocationExpression call)
    {
        return call.Method is { Modifiers.IsStatic: true } ? call.Arguments[0] : (call.Receiver as MemberAccessExpression)?.Receiver;
    }

    private static bool IsCollection(IMistType type)
    {
        return Indexability.ArrayElement(type) is not null || Collections.Any(contract => QueriedLambdas.Implements(type, contract));
    }

    private static bool ReadsAgain(Expression source)
    {
        return source switch
        {
            LocalReferenceExpression or ThisExpression or TypeReferenceExpression or FieldReferenceExpression or BackingFieldReferenceExpression or LiteralExpression => true,
            PropertyReferenceExpression { Property: var property } => ReadsStorage(property),
            MemberAccessExpression { Member: FieldResult, Receiver: var holder } => ReadsAgain(holder),
            MemberAccessExpression { Member: PropertyResult { Property: var property }, Receiver: var holder } => ReadsStorage(property) && ReadsAgain(holder),
            ImplicitConversionExpression { Operator: null, Operand: var operand } => ReadsAgain(operand),
            InvocationExpression { Method: { ReceiverBlock: { DeclarationNode: null, NamespaceName: "System.Linq", CarrierName: "Enumerable" } } method, Receiver: MemberAccessExpression { Receiver: var inner } } call
                => DeferredOperators.Contains(method.Name) && ReadsAgain(inner) && call.Arguments.All(argument => argument is LambdaExpression || ReadsAgain(argument)),
            _ => false,
        };
    }

    private static bool ReadsStorage(Property property)
    {
        return IsAutomatic(property) || (property is { DeclaringType: ConcreteType, Getter: { } getter } && ReturnedBy(getter) is { } value
            && Operands.Unwrapped(value) is FieldReferenceExpression or BackingFieldReferenceExpression or MemberAccessExpression { Member: FieldResult, Receiver: ThisExpression });
    }

    private static Expression? ReturnedBy(PropertyAccessor getter)
    {
        return getter.ExpressionBody ?? (getter.Body is { Statements: [ReturnStatement { Value: var value }] } ? value : null);
    }

    private static bool Hides(LocalVariable element, Expression source)
    {
        var name = LocalNames.Identifier(element);
        var nodes = BodyWalker.DescendantsAndSelf(source).ToList();
        var declared = nodes.OfType<LambdaExpression>().SelectMany(lambda => lambda.Parameters).ToHashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        return nodes.Any(node => node switch
        {
            LocalReferenceExpression { Local: var local } => !declared.Contains(local) && LocalNames.Identifier(local) == name,
            FieldReferenceExpression { Field.Name: var field } => field == name,
            PropertyReferenceExpression { Property.Name: var property } => property == name,
            _ => false,
        });
    }
}