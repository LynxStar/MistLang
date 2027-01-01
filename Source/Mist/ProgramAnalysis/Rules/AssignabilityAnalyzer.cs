using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class AssignabilityAnalyzer : IProgramAnalyzer
{
    public string Id => "assignability-core";

    public void Analyze(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var abstractArguments = new Lazy<AbstractArgumentValues>(() => new AbstractArgumentValues(context.Nodes));
        var armTypes = new Lazy<IReadOnlyDictionary<Expression, IMistType>>(() => CommonArmType.Of(context.Nodes, interner));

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

                case SwapExpression swap when SourceWrite.Sides(swap) is (var left, var right)
                    && ExchangeDecision.NotAnOperand(left, byReference: true) is null && ExchangeDecision.NotAnOperand(right, byReference: true) is null
                    && Assignability.JudgeSwap(left.Type, right.Type) is { } differ:
                    context.Refuse(
                        swap, differ, [left, right],
                        RefinementFindings.Snapshot(left.Type), RefinementFindings.Snapshot(right.Type));
                    break;

                case ImplicitConversionExpression conversion when Assignability.JudgeSelection(conversion.AmbiguousOperators.Count) is { } ambiguity:
                    context.Report(
                        ambiguity,
                        conversion.Node,
                        [conversion, conversion.Operand],
                        DiagnosticSnapshot.Type(conversion.Operand.Type),
                        DiagnosticSnapshot.Type(conversion.TargetType),
                        CastAnalyzer.Signatures(conversion.AmbiguousOperators));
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
                Check(context, target, abstractArguments, armTypes);
            }

            foreach(var (value, to) in TupleRefinementSites.Converted(context, node))
            {
                CheckTuples(context, value, to, node is CastExpression ? ProgramAnalysisDiagnostics.AmbiguousCast : ProgramAnalysisDiagnostics.AmbiguousImplicitConversion);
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
                Check(context, target, abstractArguments, armTypes);
            }
        }

        foreach(var block in context.Extensions)
        {
            foreach(var target in ValueTargets.Getters(block))
            {
                Check(context, target, abstractArguments, armTypes);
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
                Assignability.Reported(ProgramAnalysisDiagnostics.NoImplicitConversion, receiver.Type, target, context.Model.TypeInterner));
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

    private static void Check(AnalysisContext context, ValueTarget target, Lazy<AbstractArgumentValues> abstractArguments, Lazy<IReadOnlyDictionary<Expression, IMistType>> armTypes)
    {
        var interner = context.Model.TypeInterner;
        var descriptor = Assignability.JudgeSlot(target, interner);
        var isCarried = new Lazy<bool>(() => target.Value is { } arm && armTypes.Value.TryGetValue(arm, out var common)
            && CommonArmType.Carries(arm, common, target.To, interner));

        if(descriptor == ProgramAnalysisDiagnostics.NoImplicitConversion && !target.RequiresIdentity
            && ConversionClassifier.WidensRefinement(target.From, target.To, interner) && isCarried.Value)
        {
            descriptor = null;
        }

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
            context.Report(descriptor, at, target.About, Assignability.Reported(descriptor, target.From, target.ReportedParameterType ?? target.To, interner));
        }

        if(descriptor is null && !target.RequiresIdentity)
        {
            CheckTuples(context, target.Value ?? (target.At is { } read ? new ElementReadExpression(read, target.From) : null), target.To,
                ProgramAnalysisDiagnostics.AmbiguousImplicitConversion, isCarried);
        }
    }

    private static void CheckTuples(AnalysisContext context, Expression? value, IMistType target, MistDiagnostic ambiguity, Lazy<bool>? isCarried = null)
    {
        if(value is null)
        {
            return;
        }

        foreach(var (entering, slot, tuples) in TupleRefinementSites.Ambiguous(value, target, context.Model.TypeInterner))
        {
            if(TupleEntry.Entered(context.Model.TypeInterner.Emitted.Unions, entering, slot) is null && isCarried?.Value == true)
            {
                continue;
            }

            context.Report(ambiguity, entering.Node, [value], DiagnosticSnapshot.Type(entering.Type), DiagnosticSnapshot.Type(slot),
                new SequenceValue(SlotKind.Symbol, [.. tuples.Select(tuple => new SymbolValue(DiagnosticSnapshot.Type(tuple).Identity, $"'{TypeDisplay.Mist(tuple)}'"))]));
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