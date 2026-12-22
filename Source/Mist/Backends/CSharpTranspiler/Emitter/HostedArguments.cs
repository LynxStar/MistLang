using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// What moving a chain argument into a <see cref="StatementHost"/> method must keep of the constructor's parameters.
/// One the argument writes or lends by location is passed by reference, for the later arguments and the body read it.
/// C# lets no closure capture such a parameter, so an argument whose closure shares a written one stays in the clause.
/// </summary>
internal static class HostedArguments
{
    public static bool CanHost(Expression value, Constructor constructor)
    {
        if(RefStructs.Is(value.Type) && ViewsATemporary(value))
        {
            return false;
        }

        var captured = Captured(value);
        return captured.Count == 0
            || !constructor.ChainArgumentsList.Append(constructor.Body as object).OfType<object>().SelectMany(Written).Any(captured.Contains);
    }

    public static bool ByReference(Parameter parameter, Expression value, Constructor? constructor)
    {
        return ArgumentKeywords.Prefix(parameter, constructor).Length == 0 && !BorrowedCarrier.PassesLoan(parameter, constructor)
            && Written(value).Contains(parameter) && !Captured(value).Contains(parameter);
    }

    private static HashSet<Parameter> Captured(Expression value)
    {
        return [.. BodyWalker.DescendantsAndSelf(value)
            .SelectMany(node => node switch
            {
                LambdaExpression lambda => Captures.Inside(lambda),
                LocalFunctionStatement function => Captures.Inside(function),
                AsyncBlockExpression block => BodyWalker.DescendantsAndSelf(block.Body),
                _ => [],
            })
            .OfType<LocalReferenceExpression>().Select(reference => reference.Local.Parameter).OfType<Parameter>()];
    }

    private static IEnumerable<Parameter> Written(object root)
    {
        return BodyWalker.DescendantsAndSelf(root)
            .SelectMany(node => UnseenWrites.Stores(node).Select(store => store.Target).Concat(WrittenReceivers(node)))
            .Select(Rooted).OfType<Parameter>();
    }

    private static IEnumerable<Expression> WrittenReceivers(object node)
    {
        return node is InvocationExpression { Method: { Modifiers.IsStatic: false } method } call && Operands.ReceiverOf(call) is { } receiver
            && PurityJudge.DefinitionOf(receiver.Type) is StructType { IsReadonly: false, IsIntrinsic: false } structure
            && !ReadonlyEmission.For(structure).OnMethod(method.SourceDeclaration ?? method) ? [receiver] : [];
    }

    private static Parameter? Rooted(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression reference => reference.Local.Parameter,
            MemberAccessExpression access => Rooted(access.Receiver),
            IndexExpression index => Rooted(index.Receiver),
            ImplicitConversionExpression { Operator: null } conversion => Rooted(conversion.Operand),
            _ => null,
        };
    }

    private static bool ViewsATemporary(Expression value)
    {
        return BodyWalker.DescendantsAndSelf(value).Any(node => node is StackallocExpression || (node is ArrayLiteralExpression literal && RefStructs.Is(literal.Type))
            || (node is Expression built && BodyHolders.Arguments(built) is ({ } arguments, { } parameters)
                && arguments.Zip(parameters).Any(passed => passed.Second.Modifier.IsRef && Rooted(passed.First) is null)));
    }
}