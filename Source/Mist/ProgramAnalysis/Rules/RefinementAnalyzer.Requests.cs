using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private readonly record struct ValueProof(Expression Value, IMistType Target, Expression At, SlotMeeting Meeting)
        {
            public bool Owed => Refined(Target) || ClosingSites.Owes(Value, Target, Meeting)
                || (Meeting.Alike && SlotReads.HasSlots(Target));
        }

        private StepProof? Requests(FlowStep step, TupleRefinementSites tuples, FlowContent content)
        {
            Check? before = null;
            Check? after = null;
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression value })
            {
                var target = sites.TargetOf(value);
                if(target is { } closing && ClosingSites.Owes(value, closing.Type, closing.Meeting))
                {
                    before = (state, ref replay, _) => NeedClosing(ref replay, state, value, closing.Type, closing.Meeting);
                }

                foreach(var (received, at) in sites.ReceivedBy(value))
                {
                    before += (state, ref _, _) => NeedReceived(state, received, at);
                }

                foreach(var slot in tuples.Owed[value])
                {
                    after += (state, ref replay, _) => Need(ref replay, state, value, slot, value);
                }

                foreach(var slot in tuples.Contested[value])
                {
                    after += (state, ref _, _) => context.Refinements.Prove(value, slot, Meets(state, value, slot, Reading.None, measured: null));
                }

                foreach(var (element, slot) in tuples.Stored[value])
                {
                    after += (state, ref _, _) => NeedStored(state, element, slot, value);
                }

                if(value.Type is not ErrorType && target is { OwesRefinement: true } owed
                    && (Refined(owed.Type) || (owed.Plain == PlainEntry.Conversion && TupleEntry.HoldsRefinedSlot(owed.Type)))
                    && !PlainConstituent.Takes(owed.Type, value, owed.Plain))
                {
                    after += (state, ref replay, _) =>
                    {
                        if(!replay.Refused.Contains(value))
                        {
                            NeedRefinement(state, value, owed.Type, value, onConstraint: null, measured: null, Reading.None, owed.Plain);
                        }
                    };
                }
            }

            switch(step)
            {
                case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: SlotCapture capture, Initializer: { } captured } }:
                    before += Capture(capture, captured);
                    after += (state, ref _, _) =>
                    {
                        if(SlotReads.Handed(state, capture) is { } kept)
                        {
                            context.Refinements.Keep(capture, kept);
                        }
                    };
                    break;

                case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: null, Local.Type: var type } } when Refined(type):
                    return StepProof.ReplayOnly;

                case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement } or { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement }
                    when SourceBinding.Of(step.Node) is { Local: var local, Source: var source } binding
                        && (step.Node is not RefRebindStatement || StorageLocations.NotALocation(source) is null):
                    before += ForValue(new(source, local.Type, source,
                        SlotMeeting.Fit with { Alike = binding.BindsReference, Declared = local.Type, TargetSite = local.DeclarationNode }));
                    break;

                case { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop } when Iterated(loop) is { } read:
                    before += Element(read);
                    break;

                case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } introduced }:
                    foreach(var read in Deconstructed(deconstruction).Where(read => ReferenceEquals(read.Variable, introduced)))
                    {
                        before += Element(read);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } returned, TargetType: { } result } }:
                    before += ForValue(new(returned, result, returned, SlotMeeting.Fit with { Declared = result, TargetSite = returnSite }));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: BinaryExpression operation } when Operands(operation) is { } operands:
                    before += (state, ref replay, replacements) => _ = operands(state, ref replay);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: IndexExpression index }:
                    before += (state, ref replay, _) => NeedIndex(ref replay, state, index);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call }:
                    before += Arguments(call.Arguments, call.ParameterTypes, call.Parameters, (call.Receiver as MemberAccessExpression)?.Receiver, call.Signature,
                        [.. call.Captures, .. (call.Receiver as MemberAccessExpression)?.Captures ?? []], ClosingSites.Stated(call), OwnSlots.Path(call), call.Receiver, call.Form);
                    break;

                case { Node: NewExpression construction } when step.RunsConstructor(content):
                    before += Arguments(construction.Arguments, construction.ParameterTypes, construction.Constructor?.ParametersList,
                        callee: construction.Constructor, exact: construction.Captures, stated: ClosingSites.Stated(construction), form: construction.Form);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } element }:
                    before += Arguments([element.Value], element.AddParameterTypes, add.ParametersList, callee: add, exact: sites.CreatorOf(element), stated: sites.StatedFor(element), form: element.AddForm);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, TargetType: { } member } entry }:
                    before += ForValue(new(entry.Value, member, entry.Value, sites.MemberMeeting(entry)), entry.MemberName);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: FunctionReferenceExpression { Type: IFunctionType function } reference }:
                    before += Signature(reference, function);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: CastExpression cast } when CastAnalyzer.Converts(context, cast):
                    var castValue = cast.Operator is null && Packed.PackedCasts.Packed(cast.Operand.Type, cast.TargetType) is not null
                        && PackedStorage.IsPacked(cast.TargetType)
                        ? new ElementReadExpression(cast.Node, PackedStorage.Unwrap(cast.TargetType))
                        : cast.Operand;
                    before += ForValue(new(castValue, cast.ParameterType ?? cast.TargetType, cast, SlotMeeting.Fit with { TargetSite = cast.Node }));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ImplicitConversionExpression conversion } when EntersRefined(conversion):
                    before += (state, ref _, _) => NeedRefinement(state, conversion.Operand, conversion.ParameterType!, conversion.Operand, null, null, Reading.None, PlainEntry.Factory);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: AsExpression { Kind: AsConversionKind.Widening } converted } when Refined(converted.TargetType):
                    before += (state, ref _, _) => NeedRefinement(state, converted.Operand, converted.TargetType, converted, null, null, Reading.None, PlainEntry.Factory);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: Expression site } when SourceWrite.Direct(site) is { Count: > 0 } writes:
                    before += Stores(site, writes);
                    break;
            }

            return before is null && after is null ? null : new StepProof(before, after);
        }

        private Check? ForValue(ValueProof proof, string? constraint = null)
        {
            return proof.Owed ? (state, ref replay, _) => Need(ref replay, state, proof.Value, proof.Target, proof.At, constraint, meeting: proof.Meeting) : null;
        }

        private Check Capture(SlotCapture capture, Expression captured)
        {
            var sized = Sized(capture);
            return (state, ref replay, _) =>
            {
                if(sized is { } owed)
                {
                    Need(state, captured, owed, captured, target: DiagnosticSnapshot.Type(capture.Type));
                }
                else
                {
                    Need(ref replay, state, captured, capture.Type, captured, reading: Reading.ForClosing(sites.ClosingOf(capture), bound => Later(state, capture, bound)));
                }

                NeedRelations(state, capture);
            };
        }

        private Check? Element(ElementRead read)
        {
            Check? checks = null;
            if(read.Conversion is { } conversion && EntersRefined(conversion))
            {
                checks = (state, ref _, _) => NeedRefinement(state, conversion.Operand, conversion.ParameterType!, read.Source, null, null, Reading.None, PlainEntry.Conversion);
            }

            if(OwesRefinement(read))
            {
                var result = read.Value;
                checks += (state, ref _, _) => NeedRefinement(state, result, read.Variable.Type, read.Source, null, null, Reading.None, PlainEntry.Conversion, read.Variable);
            }

            if(read.Conversion is not null || read.Element is ErrorType || !SlotIdentity.Owes(read.Element, read.Variable.Type))
            {
                return checks;
            }

            var meeting = SlotMeeting.Fit with { TargetSite = read.Variable.DeclarationNode };
            return (state, ref replay, replacements) =>
            {
                if(SlotIdentity.Judge(state, read.Element, read.Variable.Type, through: null, factReading, budget, Met(replay, meeting)) is { } unproven)
                {
                    ReportClosing(ref replay, unproven, read.Source.Node, [read.Source]);
                    return;
                }

                checks?.Invoke(state, ref replay, replacements);
            };
        }
    }
}