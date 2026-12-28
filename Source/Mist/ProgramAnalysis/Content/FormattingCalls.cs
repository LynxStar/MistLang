using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class FormattingCalls
{
    public static IEnumerable<Expression> Sites(object node)
    {
        return node switch
        {
            InterpolatedStringExpression interpolated => interpolated.Parts.OfType<InterpolatedStringHole>().Select(hole => hole.Expression),
            BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate } concatenation
                when PurityJudge.DefinitionOf(concatenation.Type) is ConcreteType { IsIntrinsic: true, Name: "String" } => [concatenation.Left, concatenation.Right],
            CompoundAssignmentExpression { Operator: null, OperatorKind: BinaryOperatorKind.Add } appended
                when PurityJudge.DefinitionOf(appended.ResultType) is ConcreteType { IsIntrinsic: true, Name: "String" } => [appended.Target, appended.Value],
            _ => [],
        };
    }

    public static IEnumerable<FormatUse> Uses(object node, MistType? enclosing)
    {
        switch(node)
        {
            case InvocationExpression { Method: { } method } call:
                var declared = method.SourceDeclaration ?? method;
                var (receiver, typeArguments) = call.Receiver switch
                {
                    MemberAccessExpression access => (access.Receiver.Type, access.TypeArguments),
                    MethodReferenceExpression reference => (enclosing, reference.TypeArguments),
                    _ => (null, []),
                };
                var closing = method.BlockClosing
                    .Extend(FormattingCallbacks.Inherited(receiver, declared.DeclaringType))
                    .Extend(TypeSubstitution.ForParameters(declared.TypeParametersList, typeArguments));

                yield return new FormatUse(declared, declared.Modifiers, declared.DeclaringType, call, closing);
                break;

            case NewExpression { Constructor: { } constructor } allocation:
                yield return new FormatUse(
                    constructor, constructor.Modifiers, constructor.DeclaringType, allocation, TypeSubstitution.ForReceiver(FormattingCallbacks.Constructed(allocation.Type)));
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: { Getter: { } getter } property } found } access:
                yield return new FormatUse(
                    getter, ReadonlyInference.Declared(getter, property.Modifiers), property.DeclaringType, access,
                    TypeSubstitution.ForMember(FormattingCallbacks.Constructed(access.Receiver.Type), found, interner: null));
                break;

            case IndexExpression { Indexer: { Getter: { } getter } indexer } index:
                yield return new FormatUse(
                    getter, ReadonlyInference.Declared(getter, indexer.Modifiers), indexer.DeclaringType, index, FormattingCallbacks.Inherited(index.Receiver.Type, indexer.DeclaringType));
                break;

            case Expression when AppliedOperator.Dispatch(node) is { } applied:
                yield return new FormatUse(applied.Method, applied.Method.Modifiers, applied.Method.DeclaringType, applied.Site, applied.Closing);
                break;

            case PropertyReferenceExpression { Property: { Getter: { } getter } property } read:
                yield return new FormatUse(
                    getter, ReadonlyInference.Declared(getter, property.Modifiers), property.DeclaringType, read, FormattingCallbacks.Inherited(enclosing, property.DeclaringType));
                break;
        }
    }
}