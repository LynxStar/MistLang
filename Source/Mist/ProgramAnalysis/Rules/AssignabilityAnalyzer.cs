using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// <see cref="ValueTargets"/> pairs each value with its destination type. Conversion decisions belong to
/// <see cref="Assignability"/>.
/// </summary>
internal sealed class AssignabilityAnalyzer : IProgramAnalyzer
{
    public string Id => "assignability-core";

    public void Analyze(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var abstractArguments = new Lazy<AbstractArgumentValues>(() => new AbstractArgumentValues(context.Nodes));

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Initializer: ReplaceExpression { IsTake: true } take } local:
                    if(ExchangeDecision.NotAnOperand(take.Slot) is null && local.Local.Type is not ErrorType && !Assignability.Identical(take.Type, local.Local.Type))
                    {
                        context.Refuse(
                            take, ProgramAnalysisDiagnostics.TakeDeclarationTypeDiffers, [take],
                            new NameValue(local.Local.Name), RefinementFindings.Snapshot(local.Local.Type), RefinementFindings.Snapshot(take.Type));
                    }

                    break;

                case SwapExpression swap when ExchangeDecision.NotAnOperand(swap.Left) is null && ExchangeDecision.NotAnOperand(swap.Right) is null
                    && !Assignability.Identical(swap.Left.Type, swap.Right.Type):
                    context.Refuse(
                        swap, ProgramAnalysisDiagnostics.SwapTypesDiffer, [swap.Left, swap.Right],
                        RefinementFindings.Snapshot(swap.Left.Type), RefinementFindings.Snapshot(swap.Right.Type));
                    break;

                case ImplicitConversionExpression conversion when Assignability.JudgeSelection(conversion.AmbiguousOperators.Count) is { } ambiguity:
                    context.Report(
                        ambiguity,
                        conversion.Node,
                        [conversion, conversion.Operand],
                        DiagnosticSnapshot.Type(conversion.Operand.Type),
                        DiagnosticSnapshot.Type(conversion.TargetType),
                        new SequenceValue(SlotKind.Symbol, [.. conversion.AmbiguousOperators.Select(candidate => DiagnosticSnapshot.Symbol(candidate, CastAnalyzer.Signature(candidate)))]));
                    break;

                case ReturnStatement { Value: null, Node: { } at, TargetType: { } result } when Assignability.JudgeBareReturn(result) is { } missing:
                    context.Report(missing, at, [], DiagnosticSnapshot.Type(result));
                    break;

                case InvocationExpression call when context.HasFailure(call.Receiver):
                    continue;

                case InvocationExpression { Receiver: MemberAccessExpression access, Method: { Modifiers.IsStatic: false } method }:
                    CheckExtension(context, access.Receiver, method);
                    break;

                case ExtensionPropertyAccessExpression { Property: { Modifiers.IsStatic: false } property } access:
                    CheckExtension(context, access.Receiver, property);
                    break;
            }

            foreach(var target in ValueTargets.Of(node, interner))
            {
                Check(context, target, abstractArguments);
            }

            foreach(var site in SlotBorrowArguments.Of(node))
            {
                CheckBorrow(context, site);
            }

            foreach(var unwritten in RefArguments.Unwritten(node))
            {
                ReportUnwritten(context, unwritten);
            }
        }

        foreach(var type in context.Types)
        {
            foreach(var target in ValueTargets.Declared(type, interner))
            {
                Check(context, target, abstractArguments);
            }
        }

        foreach(var block in context.Extensions)
        {
            foreach(var target in ValueTargets.Getters(block))
            {
                Check(context, target, abstractArguments);
            }
        }

        foreach(var root in context.Bodies)
        {
            if(SlotBorrowArguments.OfChain(root) is { } site)
            {
                CheckBorrow(context, site);
            }

            if(RefArguments.UnwrittenInChain(root) is { } unwritten)
            {
                ReportUnwritten(context, unwritten);
            }
        }
    }

    private static void CheckExtension(AnalysisContext context, Expression receiver, object member)
    {
        if(PositionDecision.ExtensionReceiver(member) is { Type: var target } && InheritedAbstracts.Withholds(receiver.Type, target, toOpen: true))
        {
            context.Report(ProgramAnalysisDiagnostics.NoImplicitConversion, receiver.Node, [receiver],
                DiagnosticSnapshot.Type(receiver.Type), DiagnosticSnapshot.Type(target));
        }
    }

    private static void ReportUnwritten(AnalysisContext context, UnwrittenRef unwritten)
    {
        context.Report(
            unwritten.Descriptor, unwritten.Argument.Node, [unwritten.Argument],
            new NameValue(unwritten.Parameter.Name), new NameValue(Spelled(SlotBorrowArguments.Location(unwritten.Argument)) ?? "argument"));
    }

    private static void CheckBorrow(AnalysisContext context, SlotBorrowSite site)
    {
        var location = SlotBorrowArguments.Location(site.Argument);
        if(site.ParameterType is { } parameterType && SlotBorrowArguments.DeclaredType(location) is var declared
            && SlotBorrowArguments.TypeDiffers(declared, parameterType))
        {
            context.Report(
                ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers, site.Argument.Node, [site.Argument],
                new NameValue(Spelled(location) ?? "the argument"), DiagnosticSnapshot.Type(declared),
                new NameValue(site.Parameter.Name), DiagnosticSnapshot.Type(parameterType));
        }
    }

    private static string? Spelled(Expression location)
    {
        return Operands.Unwrapped(location) switch
        {
            LocalReferenceExpression { Local: var local } => local.Name,
            ThisExpression => "this",
            FieldReferenceExpression { Field: var field } => field.Name,
            MemberAccessExpression { Member: FieldResult { Field: var field } } access => Spelled(access.Receiver) is { } holder ? $"{holder}.{field.Name}" : field.Name,
            _ => null,
        };
    }

    private static void Check(AnalysisContext context, ValueTarget target, Lazy<AbstractArgumentValues> abstractArguments)
    {
        var interner = context.Model.TypeInterner;
        var descriptor = target.RequiresIdentity ? Assignability.JudgeByReference(target.From, target.To)
            : target.Value is { } value
            ? Assignability.Judge(value, target.To, interner) ?? Assignability.Boxing(value.Type, target.To, interner)
            : Assignability.Judge(target.From, target.To, interner) ?? Assignability.Boxing(target.From, target.To, interner);

        if(descriptor is null && target.AbstractParameter is { } declared)
        {
            descriptor = Assignability.JudgeAbstractArgument(target.From, target.To, declared.Type);
            if(descriptor is null && target.At is { } argument
                && NeedsExactAbstractArgument(target, declared, abstractArguments))
            {
                context.Report(ProgramAnalysisDiagnostics.AbstractArgumentNeedsExactType, argument, target.About, DiagnosticSnapshot.Type(target.To));
                return;
            }
        }

        if(descriptor is not null && target.At is { } at
            && (target.RequiresIdentity || !UnheldCopies.Report(context, target.From, target.To, at, target.About)))
        {
            var types = new SlotValue[] { DiagnosticSnapshot.Type(target.From), DiagnosticSnapshot.Type(target.To) };
            context.Report(descriptor, at, target.About, descriptor == ProgramAnalysisDiagnostics.NoImplicitConversion
                ? [.. types, Assignability.Remedy(target.From, target.To, interner)]
                : types);
        }
    }

    private static bool NeedsExactAbstractArgument(ValueTarget target, Parameter declared, Lazy<AbstractArgumentValues> values)
    {
        var passesLocation = LendingConvention.PassesLocation(declared);
        if(AbstractCallTypes.RequiresNominalConstruction(declared.Type, target.To) && AbstractCallTypes.IsConstructedView(target.From))
        {
            return passesLocation || !values.Value.ProvesExact(target.Value, target.To);
        }

        return AbstractSlotViews.CompositeArgumentMismatch(declared.Type, target.From, target.To, passesLocation)
            && (passesLocation || !values.Value.ProvesComposite(target.Value, declared.Type, target.To));
    }
}