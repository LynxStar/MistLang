using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct ExchangeOperand
{
    public IFailureValue Value { get; }
    public bool RejectedTypeArguments { get; }

    public ExchangeOperand(IFailureValue value, bool rejected)
    {
        Value = value;
        RejectedTypeArguments = rejected;
    }
}

internal interface IExchangeSteps
{
    ExchangeOperand ReadWrite(VoidCoalescingNode node);
    bool IsNarrowed(IFailureValue operand);
    IFailureValue DeclaredRead(IFailureValue operand);
    void WidenLocal(IFailureValue operand);
    IFailureValue BindValue(ExpressionNode node, IFailureValue slot);
    IMistType ReplacementType(IFailureValue slot, IFailureValue value);
    IMistType? DisplacedType(IFailureValue slot);
    IFailureValue Admit(IFailureValue value, IMistType target);
    IFailureValue Convert(IFailureValue value, IMistType target);
    IFailureValue Replacement(SyntaxNode node, IFailureValue slot, IFailureValue value, IMistType result, bool isTake);
    bool ContainsVoid(IMistType subject);
    IFailureValue Absence(SyntaxNode node, IMistType subject);
    IFailureValue DefaultValue(SyntaxNode node, IMistType subject);
    IMistType VoidType();
    object Swap(SyntaxNode node, IFailureValue left, IFailureValue right, IMistType result);
    object Assign(SyntaxNode node, IFailureValue target, IFailureValue value);
    TypeResolution Resolve(TypeReferenceNode node);
    bool Failed(IFailureValue value);
    object Declare(SyntaxNode node, Token name, IMistType localType, bool isDiscard, bool isRef, bool isReadonly,
        OwnershipKind ownership, bool infersOwnership, bool isFailed, IFailureValue taken);
    object UnknownDeclaration(SyntaxNode node);
}

internal static class ExchangeBinding
{
    private static ExchangeOperand Operand(VoidCoalescingNode node, IExchangeSteps steps)
    {
        var read = steps.ReadWrite(node);
        if(steps.IsNarrowed(read.Value))
        {
            return new ExchangeOperand(steps.DeclaredRead(read.Value), read.RejectedTypeArguments);
        }

        return read;
    }

    public static IFailureValue Replace(SyntaxNode node, VoidCoalescingNode slotNode, ExpressionNode valueNode, IExchangeSteps steps)
    {
        var operand = Operand(slotNode, steps);
        var slot = operand.Value;
        if(operand.RejectedTypeArguments)
        {
            return slot;
        }

        var value = steps.BindValue(valueNode, slot);
        steps.WidenLocal(slot);
        var target = steps.ReplacementType(slot, value);
        var stored = steps.Convert(steps.Admit(value, target), target);
        var result = steps.DisplacedType(slot) ?? slot.Type;
        return steps.Replacement(node, slot, stored, result, false);
    }

    public static object Statement(ExchangeStatementNode node, IExchangeSteps steps)
    {
        var left = Operand(node.Left, steps).Value;
        var right = Operand(node.Right, steps).Value;
        if(node.Operator.Lexeme == ":=:")
        {
            steps.WidenLocal(left);
            steps.WidenLocal(right);
            return steps.Swap(node, left, right, steps.VoidType());
        }

        var taken = Taken(node.Right, right, steps);
        steps.WidenLocal(left);
        steps.WidenLocal(right);
        var stored = steps.Convert(steps.Admit(taken, left.Type), left.Type);
        return steps.Assign(node, left, stored);
    }

    private static IFailureValue Taken(VoidCoalescingNode node, IFailureValue source, IExchangeSteps steps)
    {
        var fill = steps.ContainsVoid(source.Type)
            ? steps.Absence(node, source.Type)
            : steps.DefaultValue(node, source.Type);
        return steps.Replacement(node, source, fill, source.Type, true);
    }

    public static object Declaration(SyntaxNode node, IExchangeSteps steps)
    {
        if(node is TypedTakeDeclarationTakeDeclarationStatementNode typed)
        {
            return Publish(node, typed.Name, typed.Type, typed.OwnershipSpecifier, typed.ReadonlyModifier is not null, typed.Source, steps);
        }

        if(node is InferredTakeDeclarationTakeDeclarationStatementNode inferred)
        {
            return Publish(node, inferred.Name, null, inferred.OwnershipSpecifier, inferred.ReadonlyModifier is not null, inferred.Source, steps);
        }

        if(node is ForInitializerTypedTakeForInitializerNode typedLoop)
        {
            return Publish(node, typedLoop.Name, typedLoop.Type, null, false, typedLoop.Source, steps);
        }

        if(node is ForInitializerInferredTakeForInitializerNode inferredLoop)
        {
            return Publish(node, inferredLoop.Name, null, null, false, inferredLoop.Source, steps);
        }

        return steps.UnknownDeclaration(node);
    }

    private static object Publish(SyntaxNode node, Token name, TypeReferenceNode? annotation, OwnershipSpecifierNode? specifier,
        bool isReadonly, VoidCoalescingNode source, IExchangeSteps steps)
    {
        IMistType? declared = null;
        var failed = false;
        if(annotation is TypeReferenceNode written)
        {
            var resolution = steps.Resolve(written);
            declared = resolution.Type;
            failed = resolution.IsFailed;
        }

        var slot = Operand(source, steps).Value;
        var taken = Taken(source, slot, steps);
        steps.WidenLocal(slot);
        var readonlyRef = specifier is ReadonlyRefSpecifierOwnershipSpecifierNode;
        return steps.Declare(node, name, declared ?? taken.Type, name.Lexeme == "_",
            readonlyRef || specifier is RefSpecifierOwnershipSpecifierNode, isReadonly || readonlyRef,
            FieldPlan.Written(specifier), specifier is null, failed || steps.Failed(taken), taken);
    }
}