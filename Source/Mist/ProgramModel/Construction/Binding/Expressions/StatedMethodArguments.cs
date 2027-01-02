using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class StatedMethodArguments
{
    public static Expression Bind(
        Expression member, TypeArgumentListNode stated, string name, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        switch(StatedArguments.Member(member is ErrorExpression, member is MethodGroupExpression))
        {
            case StatedMember.Keep:
                return member;

            case StatedMember.Refuse:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TypeArgumentsOnANonMethod, node, null, new NameValue(name));
                return new ErrorExpression(node);
        }

        var group = (MethodGroupExpression)member;
        var readings = new StatedReadings(stated, ctx, context);
        var bound = StatedArguments.Bind(group.Candidates, group.LessSpecific, 1 + stated.TypeArguments.Length, StatedFacts.Instance, readings);

        if(bound.RefusedSpread is { } refused)
        {
            return RefuseSpread(group, stated, (SpreadType)bound.Arguments![refused], refused, name, node, ctx, context);
        }

        return new MethodGroupExpression(
            group.Node, group.Receiver, group.MemberName, Methods(bound.Candidates), group.ReceiverConstructed, group.IsConditional)
        {
            Paths = group.Paths,
            LessSpecific = Methods(bound.LessSpecific),
            BoundReceiverType = group.BoundReceiverType,
            EnclosingType = group.EnclosingType,
            CallerConditions = group.CallerConditions,
            ReceiverCaptures = group.ReceiverCaptures,
            ClosingCaptures = group.ClosingCaptures,
            StatedTypeArguments = bound.Arguments,
            StatedShared = readings.Shared,
            StatedSharedCaptures = readings.SharedCaptures,
            StatedPerCandidate = readings.PerCandidate,
        };
    }

    private static ErrorExpression RefuseSpread(
        MethodGroupExpression group, TypeArgumentListNode stated, SpreadType spread, int position, string name, SyntaxNode node,
        BindingContext ctx, BuilderContext context)
    {
        var argument = position == 0 ? stated.TypeArgument : stated.TypeArguments[position - 1];
        var anchor = argument is TypeReferenceTypeArgumentTypeArgumentNode type ? type.Type.First : (SyntaxNode)argument;
        ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.SpreadNonPackArgument, anchor,
            ProjectedWithholding.Frames(group, ctx.Scope, context.ProgramModel.TypeInterner), new NameValue(spread.Operand.Name), new NameValue(name));
        return new ErrorExpression(node, [group]);
    }

    private static IReadOnlyList<Method> Methods(IReadOnlyList<IMethod> chosen)
    {
        return chosen as IReadOnlyList<Method> ?? [.. chosen.Cast<Method>()];
    }
}