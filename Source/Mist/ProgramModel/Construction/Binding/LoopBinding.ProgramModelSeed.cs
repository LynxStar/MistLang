using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILoopBodySteps : IBodySteps
{
    TypeResolution ResolveType(TypeReferenceNode node, IClosingScope scope);
}

internal interface IForSteps : ILoopBodySteps, IConditionSteps
{
    IBoundStatement Declare(SyntaxNode node, Token name, ExpressionNode initializer, TypeResolution? declared);
    IBoundStatement Take(ForInitializerNode node);
    IBoundStatement Evaluate(IFailureValue value);
    IBoundStatement Unsupported(ForInitializerNode node);
    IBoundStatement CompleteFor(IBoundStatement? initializer, IFailureValue? condition, IFailureValue? iterator, IBoundStatement body);
}

internal interface IForeachSteps : ILoopBodySteps
{
    bool Failed(IFailureValue value);
    bool HoldsFailure(IFailureValue value);
    bool IsRejected(IMistType subject);
    bool IsError(IMistType subject);
    IMistType MissingElement();
    IMistType? Element(IMistType collection);
    void ReportNoElement(ExpressionNode node, IMistType collection);
    void Publish(ForeachStatementNode node, IterationVariable variable, IClosingScope scope);
    void ConvertElement(IFailureValue collection, IMistType element, IMistType target);
    void SelectMembers(ForeachStatementNode node, IMistType collection);
    IBoundStatement CompleteForeach(IFailureValue collection, IBoundStatement body);
    IBoundStatement Unresolved(ForeachStatementNode node);
}

internal readonly struct IterationVariable
{
    public Token Name { get; }
    public IMistType Type { get; }
    public bool TypeIsFailed { get; }
    public bool IsFailed { get; }
    public bool IsDiscard { get; }
    public bool IsReadonly { get; }

    // Read-only as C#'s iteration variable is. It is emitted as an ordinary local, so Roslyn cannot be the one to
    // refuse a reassignment.
    public IterationVariable(Token name, IMistType subject, bool typeIsFailed, bool isFailed)
    {
        Name = name;
        Type = subject;
        TypeIsFailed = typeIsFailed;
        IsFailed = isFailed;
        IsDiscard = DeclarationBinding.IsDiscard(name.Lexeme);
        IsReadonly = true;
    }
}

internal static class LoopBinding
{
    public static IBoundStatement BindFor(ForStatementNode node, IForSteps steps)
    {
        var enclosing = steps.CurrentScope();
        var scope = steps.NestedScope(enclosing);
        steps.EnterScope(scope);

        IBoundStatement? initializer = null;
        if(node.Initializer is { } written)
        {
            initializer = Initializer(written, scope, steps);
        }

        IFailureValue? condition = null;
        if(node.Condition is { } tested)
        {
            condition = BranchBinding.AsCondition(steps.BindValue(tested), scope, steps);
        }

        IFailureValue? iterator = null;
        if(node.Iterator is { } advanced)
        {
            iterator = steps.BindValue(advanced);
        }

        var body = steps.BindBlock(node.Body, steps.NestedScope(scope));
        steps.EnterScope(enclosing);
        return steps.CompleteFor(initializer, condition, iterator, body);
    }

    public static IBoundStatement Initializer(ForInitializerNode node, IClosingScope scope, IForSteps steps)
    {
        if(node is ForInitializerVariableDeclarationForInitializerNode typed)
        {
            return steps.Declare(typed, typed.Name, typed.Initializer, steps.ResolveType(typed.VariableDeclaration, scope));
        }

        if(node is ForInitializerVarDeclarationForInitializerNode inferred)
        {
            return steps.Declare(inferred, inferred.Name, inferred.Initializer, null);
        }

        if(node is ForInitializerTypedTakeForInitializerNode or ForInitializerInferredTakeForInitializerNode)
        {
            return steps.Take(node);
        }

        if(node is ForInitializerExpressionForInitializerNode evaluated)
        {
            return steps.Evaluate(steps.BindValue(evaluated.Expression));
        }

        return steps.Unsupported(node);
    }

    public static IBoundStatement BindForeach(ForeachStatementNode node, IForeachSteps steps)
    {
        var scope = steps.NestedScope(steps.CurrentScope());
        if(node is TypedForeachForeachStatementNode typed)
        {
            var declared = steps.ResolveType(typed.Type, scope);
            var collection = steps.BindValue(typed.Collection);
            var variable = new IterationVariable(typed.Name, declared.Type, declared.IsFailed, steps.Failed(collection));
            return Iterate(node, variable, collection, typed.Body, scope, steps);
        }

        if(node is VarForeachForeachStatementNode inferred)
        {
            var collection = steps.BindValue(inferred.Collection);
            var variable = Inferred(inferred, collection, steps);
            return Iterate(node, variable, collection, inferred.Body, scope, steps);
        }

        return steps.Unresolved(node);
    }

    private static IterationVariable Inferred(
        VarForeachForeachStatementNode node, IFailureValue collection, IForeachSteps steps)
    {
        var sequence = collection.Type;
        var element = steps.Element(sequence) ?? steps.MissingElement();
        if(!steps.IsError(element))
        {
            return new IterationVariable(node.Name, element, false, false);
        }

        if(steps.IsError(sequence))
        {
            return new IterationVariable(node.Name, element, false, steps.Failed(collection));
        }

        if(!steps.IsRejected(sequence) && !steps.HoldsFailure(collection))
        {
            steps.ReportNoElement(node.Collection, sequence);
        }

        return new IterationVariable(node.Name, element, false, true);
    }

    private static IBoundStatement Iterate(
        ForeachStatementNode node, IterationVariable variable, IFailureValue collection, BlockNode bodyNode,
        IClosingScope scope, IForeachSteps steps)
    {
        steps.Publish(node, variable, scope);
        var body = steps.BindBlock(bodyNode, steps.NestedScope(scope));
        if(steps.Element(collection.Type) is { } element)
        {
            steps.ConvertElement(collection, element, variable.Type);
        }

        steps.SelectMembers(node, collection.Type);
        return steps.CompleteForeach(collection, body);
    }
}