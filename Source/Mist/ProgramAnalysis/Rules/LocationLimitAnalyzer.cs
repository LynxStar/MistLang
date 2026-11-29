using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The C# backend's stand-ins for a value it must hold by location where it cannot (<see cref="LentLocationDecision"/>):
/// a context value installed or read by location, and a ref struct local async code would hold across an await.
/// </summary>
internal sealed class LocationLimitAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            if(node is WithBlockStatement scope && LentLocationDecision.Installed(scope, context.Model.Clones) is { } reason && scope.Value.Node is { } at)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationUnsupported, at, [scope.Value],
                    new NameValue(scope.Binding?.Name ?? OwnershipFlow.Spelled(scope.Value) ?? scope.KeyType.Name), new EnumValue(reason));
            }

            if(node is Expression held && LentLocationDecision.InPlaceAwaited(held, context.Model.Clones) is var (subject, awaited) && held.Node is { } site
                && !(LocalOwnership.For(context.RootOf(held) ?? held).IsCaptured(subject) && EscapeAnalyzer.Refused(subject, every: false)))
            {
                context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, site, [held], new NameValue(subject.Name), new EnumValue(awaited));
            }
        }

        foreach(var root in context.Bodies)
        {
            JudgeAsync(context, root.Root, root.Member is Method { Modifiers.IsAsync: true });
        }

        var methods = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null }).SelectMany(type => type.EnumerateDelegates())
            .Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function));

        foreach(var method in methods)
        {
            foreach(var binding in method.ContextBindingsList)
            {
                if(LentLocationDecision.Bound(binding, context.Model.Clones) is { } unsupported && (binding.Node ?? method.DeclarationNode) is { } at)
                {
                    context.Report(ProgramAnalysisDiagnostics.LentLocationUnsupported, at, [], new NameValue(binding.Identifier), new EnumValue(unsupported));
                }
            }

            foreach(var parameter in method.ParametersList.Where(parameter => method.Modifiers.IsAsync && RefStructs.Is(parameter.Type)))
            {
                JudgeAsyncParameter(context, parameter.Name, parameter.DeclarationNode ?? method.DeclarationNode);
            }
        }

        foreach(var lambda in context.Nodes.OfType<LambdaExpression>().Where(lambda => lambda.IsAsync))
        {
            foreach(var parameter in lambda.Parameters.Where(parameter => RefStructs.Is(parameter.Type)))
            {
                JudgeAsyncParameter(context, parameter.Name, parameter.DeclarationNode ?? lambda.Node);
            }
        }
    }

    private static void JudgeAsyncParameter(AnalysisContext context, string name, Storm.Runtime.SyntaxNode? at)
    {
        if(at is not null)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, at, [], new NameValue(name), new EnumValue("an async member cannot take a ref struct parameter, since its task would hold the value across an await"));
        }
    }

    private static void JudgeAsync(AnalysisContext context, object node, bool asynchronous)
    {
        if(asynchronous && node is Block block)
        {
            for(var i = 0; i < block.Statements.Count; i++)
            {
                if(LentLocationDecision.AcrossAwait(block.Statements, i) is { } reason && block.Statements[i] is LocalDeclarationStatement { Local: var local } declaration
                    && (local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
                {
                    context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, at, [], new NameValue(local.Name), new EnumValue(reason));
                }
            }
        }

        if(asynchronous && node is ForStatement { Initializer: LocalDeclarationStatement { Local: var declared } initializer } loop
            && LentLocationDecision.AcrossAwait(loop) is { } across && (declared.DeclarationNode ?? initializer.Initializer?.Node) is { } site)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, site, [], new NameValue(declared.Name), new EnumValue(across));
        }

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            JudgeAsync(context, child, child switch
            {
                LocalFunctionStatement local => local.Function.Modifiers.IsAsync,
                LambdaExpression lambda => lambda.IsAsync,
                AsyncBlockExpression => true,
                _ => asynchronous,
            });
        }
    }
}