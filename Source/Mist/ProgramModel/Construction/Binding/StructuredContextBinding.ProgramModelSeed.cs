using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct ContextDeclaration
{
    public SyntaxNode Node { get; }
    public Token? Name { get; }
    public TypeReferenceNode? Key { get; }
    public ExpressionNode Initializer { get; }

    public ContextDeclaration(SyntaxNode node, Token? name, TypeReferenceNode? key, ExpressionNode initializer)
    {
        Node = node;
        Name = name;
        Key = key;
        Initializer = initializer;
    }
}

internal interface IKeyedSteps
{
    IFailureValue BindInitializer(ExpressionNode node, IMistType? target, bool targetFailed);
    IFailureValue Admit(IFailureValue value, IMistType key);
    IFailureValue Convert(IFailureValue value, IMistType key);
}

internal interface IContextSteps : IKeyedSteps
{
    TypeResolution ResolveKey(TypeReferenceNode node);
    IFailureValue BindValue(ExpressionNode node);
    bool Failed(IFailureValue value);
    void OpenScope();
    void Publish(SyntaxNode node, Token name, IMistType localType, bool isFailed, IFailureValue source);
    object BindBody(BlockNode node, IReadOnlyList<StatementNode> statements);
    object BindBlock(BlockNode node);
    object Complete(SyntaxNode? node, IFailureValue value, IMistType? key, object body);
}

internal static class StructuredContextBinding
{
    public static ContextDeclaration? Tail(StatementNode node)
    {
        var form = DeclarationBinding.TailForm(node);
        if(form == WithTailForm.Inferred && node is WithVarDeclarationStatementStatementNode inferred)
        {
            var declaration = inferred.WithVarDeclaration;
            return new ContextDeclaration(declaration, declaration.Name, null, declaration.Initializer);
        }

        if(form == WithTailForm.Typed && node is WithTypedDeclarationStatementStatementNode typed)
        {
            var declaration = typed.WithTypedDeclaration;
            return new ContextDeclaration(declaration, declaration.Name, declaration.Type, declaration.Initializer);
        }

        if(form == WithTailForm.Discard && node is WithDiscardDeclarationStatementStatementNode discard)
        {
            var declaration = discard.WithDiscardDeclaration;
            return new ContextDeclaration(declaration, null, declaration.Type, declaration.Initializer);
        }

        if(form == WithTailForm.Push && node is WithPushStatementStatementNode push)
        {
            return new ContextDeclaration(push.WithPushStatement, null, null, push.WithPushStatement.Value);
        }

        return null;
    }

    public static object Bind(
        ContextDeclaration declaration, BlockNode bodyNode, IReadOnlyList<StatementNode> body, IContextSteps steps)
    {
        IMistType? key = null;
        var keyFailed = false;
        if(declaration.Key is { } written)
        {
            var resolution = steps.ResolveKey(written);
            key = resolution.Type;
            keyFailed = resolution.IsFailed;
        }

        var value = Keyed(declaration.Initializer, key, keyFailed, steps);
        steps.OpenScope();
        if(declaration.Name is { } name)
        {
            steps.Publish(declaration.Node, name, key ?? value.Type, keyFailed || steps.Failed(value), value);
        }

        return steps.Complete(declaration.Node, value, key, steps.BindBody(bodyNode, body));
    }

    public static object VariableBlock(WithVarBlockStatementNode node, IContextSteps steps)
    {
        return Bind(new ContextDeclaration(node, node.Name, null, node.Initializer), node.Body, node.Body.Statements, steps);
    }

    public static object Block(WithBlockStatementNode node, IContextSteps steps)
    {
        var value = steps.BindValue(node.Expression);
        return steps.Complete(null, value, null, steps.BindBlock(node.Body));
    }

    public static IFailureValue Keyed(ExpressionNode initializer, IMistType? key, bool keyFailed, IKeyedSteps steps)
    {
        var value = steps.BindInitializer(initializer, key, keyFailed);
        if(key is { } target)
        {
            return steps.Convert(steps.Admit(value, target), target);
        }

        return value;
    }
}