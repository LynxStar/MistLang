using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A function declared as a statement, in two passes. <see cref="Declare"/> runs over a whole
/// statement list before any statement of it is bound, so the name is in scope for every statement
/// of the list -- a call may precede the declaration, and two functions may call each other.
/// <see cref="BindBody"/> runs when the statement is reached, in a scope of its own, so the body sees
/// exactly the locals declared before it. The first pass stops at a <c>with</c> declaration, which
/// scopes the rest of the list into a body of its own that declares its functions when it is bound;
/// declaring them here too would make them callable from before the <c>with</c>, through a Method
/// whose body is never bound.
/// </summary>
internal static class LocalFunctionBinder
{
    public static void Declare(IReadOnlyList<StatementNode> nodes, BindingContext ctx, BuilderContext context)
    {
        LocalFunctionBinding.Declare(nodes, new Declarations(ctx, context));
    }

    public static Statement BindBody(LocalFunctionDeclarationNode node, BindingContext ctx, BuilderContext context)
    {
        var function = ctx.Scope.LocalFunctions[node];
        var body = new Body(node, ctx, context, new BodyScope(function.Scope), function.ParametersList.Count);
        LocalFunctionBinding.BindBody(function, function.ReturnTypeIsFailed, body);
        return new LocalFunctionStatement(function, body.Parameters);
    }

    internal static bool IsRejected(Method function)
    {
        return function.Scope is RejectedLocalFunctionScope;
    }

    private sealed class Declarations(BindingContext ctx, BuilderContext context) : ILocalFunctionList
    {
        public ILocalSignature Begin(LocalFunctionDeclarationNode node)
        {
            return new Signature(node, ctx, context);
        }
    }

    private sealed class Signature(LocalFunctionDeclarationNode node, BindingContext ctx, BuilderContext context) : ILocalSignature
    {
        private Scope scope = null!;
        private List<Parameter> parameters = null!;
        private Method function = null!;

        public MemberModifiers Modifiers()
        {
            return ModifierBuilder.Build(node, context.Diagnostics, declaringType: null);
        }

        public void RefuseModifier(string spelling)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LocalFunctionModifier, node, null, new EnumValue(spelling));
        }

        public void RefuseGeneric(string name)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LocalFunctionGeneric, node, null, new NameValue(name));
        }

        public void RecoveryScope(TypeParameterListNode parameters)
        {
            scope = new RejectedLocalFunctionScope(ctx.Scope, parameters);
        }

        public void MemberScope()
        {
            scope = new MemberScope(ctx.Scope);
        }

        public void ResolveParameters()
        {
            parameters = new ParameterBuilder(context.Resolver, context.Attributes, context.Diagnostics).Resolve(node.Parameters, scope);
        }

        public TypeResolution ResolveReturn()
        {
            return context.Resolver.ResolveWithFailure(node.ReturnType, scope);
        }

        public IMistType WrapTask(IMistType result)
        {
            return context.Resolver.ConstructTask(result);
        }

        public void Create(string name, MemberModifiers modifiers, IMistType returned, bool failed)
        {
            function = new Method(name, returned, parameters, modifiers)
            {
                DeclarationNode = node,
                Body = new Block(node.Body),
                Scope = scope,
                ReturnTypeIsFailed = failed,
            };
        }

        public void ResolveConstraints()
        {
            new ConstraintResolver(context, context.Resolver)
                .Resolve(node.Constraints, function.TypeParametersList, function.ParametersList, ctx.Scope);
        }

        public void BindPredicates()
        {
            PredicateBinder.BindParameters(function.ParametersList, ctx.Scope, context);
        }

        public void Register()
        {
            ctx.Scope.DeclareLocalFunction(node, function, context.Diagnostics);
        }
    }

    private sealed class Body(LocalFunctionDeclarationNode node, BindingContext ctx, BuilderContext context,
        BodyScope scope, int count) : ILocalBody
    {
        public List<LocalVariable> Parameters { get; } = new(count);

        public void AddParameter(IParameter parameter)
        {
            Parameters.Add(BodyBinder.ParameterLocal((Parameter)parameter));
        }

        public void DeclareParameter(int index)
        {
            var parameter = Parameters[index];
            var declaration = parameter.Parameter!.DeclarationNode;
            scope.DeclareLocal(parameter, declaration ?? (Storm.Runtime.SyntaxNode)node, context.Diagnostics, declaration?.Name.Span);
        }

        public IMistType? TaskArgument(IMistType returned)
        {
            return TaskResult.Of(returned);
        }

        public void Bind(IMethod enclosing, IMistType result, bool isAsync, bool failed, IMistType? exitCode)
        {
            var function = (Method)enclosing;
            var bodyCtx = new BindingContext(scope, result, ctx)
            {
                IsAsyncContext = isAsync,
                EnclosingMethod = function,
                ReturnTypeIsFailed = failed,
                ExitCodeType = exitCode,
            };

            BodyBinder.BindNestedBlock(function.Body!, scope, bodyCtx, context, result);
        }
    }
}