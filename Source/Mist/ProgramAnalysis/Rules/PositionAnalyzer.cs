using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PositionAnalyzer : IProgramAnalyzer
{
    private delegate ReadonlyHit? StorageCheck(Expression source, bool holdsPart = false, object? use = null);

    public string Id => "operator-and-positional-checks";

    public void Analyze(AnalysisContext context)
    {
        var statementLevel = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var readonlyReturns = new HashSet<ReturnStatement>(ReferenceEqualityComparer.Instance);
        var check = new Lazy<OwnershipResults>(() => OwnershipResults.Of(context));
        ThisTier level(Method method)
        {
            return check.Value.Signatures.Of(method).Level;
        }

        Expression? patternLender(LocalVariable local)
        {
            return check.Value.PatternLenderOf(local);
        }

        ReadonlyHit? storage(Expression source, bool holdsPart, object? use)
        {
            return ReadonlyStorage.Of(source, ReadonlyStorage.MemberOf(context, use ?? source), context.Model.Clones, level, holdsPart, patternLender);
        }

        foreach(var root in context.Bodies)
        {
            if(root.Member is Method { Modifiers.ReturnsReadonlyRef: true }
                or Property { Modifiers.ReturnsReadonlyRef: true }
                or Indexer { Modifiers.ReturnsReadonlyRef: true })
            {
                readonlyReturns.UnionWith(BodyWalker.RefReturns(root.Root));
            }
        }

        foreach(var node in context.Nodes)
        {
            if(node is ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: true } assignment })
            {
                _ = statementLevel.Add(assignment);
            }
            else if(node is LocalFunctionStatement { Function.Modifiers.ReturnsReadonlyRef: true } function)
            {
                readonlyReturns.UnionWith(BodyWalker.RefReturns(function.Body));
            }
        }

        foreach(var node in context.Nodes)
        {
            if(node is Expression called && UnknownViewReferences.LostWrite(context.Graphs, called) is { } lost)
            {
                context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, called.Node, [called], new NameValue(lost.Copy), new EnumValue($"the receiver of '{lost.Member}', which writes to it"));
            }

            switch(node)
            {
                case AssignmentExpression assignment when ReadonlyLocalReceivers.WriteOf(assignment) is { } localWrite:
                    localWrite.Report(context, "assigned to");
                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is null && StorageLocations.NotAssignable(assignment.Target) is { } value:
                    ReportNotAssignable(context, assignment.Target, value);
                    break;

                case AssignmentExpression { IsCoalescing: true } coalescing when PositionDecision.Coalescing(statementLevel.Contains(coalescing)) is { } positional:
                    context.Report(positional, coalescing.Node, [coalescing.Target]);
                    break;

                case AssignmentExpression { Target: LocalReferenceExpression target } assignment
                    when PositionDecision.Reassignment(target.Local, context.MemberOf(target), context.Model.Clones) is { } reassigned:
                    ReportReadonly(context, reassigned, assignment.Node, target, "reassigned");
                    break;

                case AssignmentExpression { Target: not LocalReferenceExpression and var target } assignment
                    when PositionDecision.ReadonlyReference(target) is { } through:
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, assignment.Node, [target], new NameValue(through), new EnumValue("assigned to"));
                    break;

                case AssignmentExpression { Target: var target } when HolderOf(context, target, storage) is { } held:
                    held.Report(context, "assigned to");
                    break;

                case CompoundAssignmentExpression compound when ReadonlyLocalReceivers.WriteOf(compound) is { } localWrite:
                    localWrite.Report(context, "assigned to");
                    break;

                case CompoundAssignmentExpression compound when StorageLocations.NotAssignable(compound.Target) is { } value:
                    ReportNotAssignable(context, compound.Target, value);
                    break;

                case CompoundAssignmentExpression { Target: LocalReferenceExpression target } compound
                    when PositionDecision.Reassignment(target.Local, context.MemberOf(target), context.Model.Clones) is { } reassigned:
                    ReportReadonly(context, reassigned, compound.Node, target, "reassigned");
                    break;

                case CompoundAssignmentExpression { Target: not LocalReferenceExpression and var target } compound
                    when PositionDecision.ReadonlyReference(target) is { } through:
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, compound.Node, [target], new NameValue(through), new EnumValue("assigned to"));
                    break;

                case CompoundAssignmentExpression { Target: var target } when HolderOf(context, target, storage) is { } held:
                    held.Report(context, "assigned to");
                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var written in Exchanges.Written(node))
                    {
                        JudgeExchanged(context, (Expression)node, written, storage);
                    }

                    break;

                case RefRebindStatement rebind when rebind.Local is { } rebound:
                    JudgeReference(
                        context, rebind.Source, $"bound to ref local '{rebound.Name}'", writable: !rebound.IsReadonly, storage,
                        () => ValueWrites.ThroughReference(context.Graphs, context.RootOf(rebind), rebind.Source));
                    break;

                case RefRebindStatement rebind when !context.HasFailure(rebind.Target):
                    context.Report(ProgramAnalysisDiagnostics.RefRebindRequiresLocal, rebind.Target.Node, [rebind.Target]);
                    break;

                case LocalDeclarationStatement { Local: { IsRef: true } local, Initializer: { } aliased }:
                    JudgeReference(
                        context, aliased, $"bound to ref local '{local.Name}'", writable: !local.IsReadonly, storage,
                        () => ValueWrites.ThroughReference(context.Graphs, context.RootOf(node), aliased));
                    break;

                case LocalDeclarationStatement { Local: { IsRef: false } lease, Initializer: { } lent }
                    when LocalTiers.Located(lease, bound: null) && (BodyTiers.Written(lease) ?? check.Value.TierOf(lease)) == Holder.Borrowed:
                    JudgeLocationLend(context, lent, storage);
                    break;

                case ReturnStatement { IsRef: true, Value: { } value } returned:
                    JudgeReference(context, value, "returned by ref", writable: !readonlyReturns.Contains(returned), storage, static () => false);
                    break;

                case InvocationExpression { Parameters: { } parameters } call:
                    JudgeArguments(context, call.Arguments, parameters, call.Method, storage);
                    JudgeReceiver(context, call, level);
                    if(call is { Method: { Modifiers.IsStatic: false } method, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } }
                        && HasOwnedValueReceiver(context, receiver) && level(method) == ThisTier.Borrowed)
                    {
                        JudgeLocationLend(context, receiver, storage);
                    }

                    break;

                case MemberAccessExpression { IsConditional: false, Member: PropertyResult { Property.Modifiers.IsStatic: false } }:
                case ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false }:
                case IndexExpression { Indexer: not null }:
                    JudgeAccessor(context, (Expression)node, check, storage);
                    break;

                case PropertySubpattern or ListPattern or ListPatternElement when check.Value.WritablePatternReceiverOf(node) is { } patternReceiver:
                    JudgeLocationLend(context, patternReceiver, storage, node);
                    break;

                case NewExpression { Constructor: { } constructor } creation:
                    JudgeArguments(context, creation.Arguments, constructor.ParametersList, constructor, storage);
                    break;

                case LambdaExpression { IsStatic: true } lambda:
                    JudgeCaptures(
                        context, ProgramAnalysisDiagnostics.StaticLambdaCapture,
                        Captures.OwnNames(lambda.Parameters, Captures.Inside(lambda)), Captures.Inside(lambda));
                    break;

                case LocalFunctionStatement { Function.Modifiers.IsStatic: true } function:
                    JudgeCaptures(
                        context, ProgramAnalysisDiagnostics.StaticLocalFunctionCapture,
                        Captures.OwnNames(function.Parameters, Captures.Inside(function)), Captures.Inside(function));
                    break;
            }
        }

        foreach(var application in context.Model.OptionalApplications.Applications)
        {
            if(PositionDecision.Optional(application.Inner) is { } optional && context.IsInSource(application.Node))
            {
                context.Report(
                    optional, application.Node, [], DiagnosticSnapshot.Type(application.Inner));
            }
        }
    }

    private static void ReportNotAssignable(AnalysisContext context, Expression target, string value)
    {
        if(target is TupleLiteralExpression)
        {
            context.Refuse(target, ProgramAnalysisDiagnostics.NotAssignable, [target], new NameValue(value));
        }
        else
        {
            context.Report(ProgramAnalysisDiagnostics.NotAssignable, target.Node, [target], new NameValue(value));
        }
    }

    private static void JudgeExchanged(AnalysisContext context, Expression exchange, Expression written, StorageCheck storage)
    {
        var action = exchange switch
        {
            SwapExpression => "swapped",
            ReplaceExpression { IsTake: true } => "taken from",
            _ => "replaced",
        };

        if(written is LocalReferenceExpression target)
        {
            if(PositionDecision.Reassignment(target.Local, context.MemberOf(exchange), context.Model.Clones) is { } reassigned)
            {
                ReportReadonly(context, reassigned, written.Node, target, action);
            }
        }
        else if(ReadonlyLocalReceivers.WriteThrough(written) is { } localWrite)
        {
            localWrite.Report(context, action);
        }
        else if(PositionDecision.ReadonlyReference(written) is { } through)
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, written.Node, [written], new NameValue(through), new EnumValue(action));
        }
        else
        {
            HolderOf(context, written, storage)?.Report(context, action);
        }
    }

    private static ReadonlyHit? HolderOf(AnalysisContext context, Expression target, StorageCheck storage)
    {
        var location = Operands.Unwrapped(target);
        if(location is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver })
        {
            return OwnedTypes.IsValueHolder(receiver.Type) ? storage(receiver, holdsPart: true) : null;
        }

        // A readonly parameter or local is refused by the rules about its receiver, and an owned value where its accessor borrows it.
        return PositionDecision.ReceiverSet(location) is { } set && storage(set, holdsPart: true) is { At: not (LocalReferenceExpression or ThisExpression) } hit
            && (PositionDecision.IsReadonlySpanElement(hit.At) || !HasOwnedValueReceiver(context, set))
            ? hit
            : null;
    }

    private static void JudgeAccessor(AnalysisContext context, Expression access, Lazy<OwnershipResults> check, StorageCheck storage)
    {
        var (receiver, member) = access switch
        {
            MemberAccessExpression { Member: PropertyResult property } memberAccess => (memberAccess.Receiver, (object)property.Property),
            ExtensionPropertyAccessExpression extension => (extension.Receiver, extension.Property),
            IndexExpression { Indexer: { } indexer } index => (index.Receiver, indexer),
            _ => throw new InvalidOperationException(),
        };
        if(!HasOwnedValueReceiver(context, receiver))
        {
            return;
        }

        var direction = context.DirectionOf(access);
        var signatures = check.Value.Signatures;
        if((direction.HasFlag(AccessDirection.Write) && signatures.OfSetter(member).Level == ThisTier.Borrowed)
            || (direction.HasFlag(AccessDirection.Read) && signatures.OfGetter(member).Level == ThisTier.Borrowed))
        {
            JudgeLocationLend(context, receiver, storage);
        }
    }

    private static bool HasOwnedValueReceiver(AnalysisContext context, Expression receiver)
    {
        return OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) && OwnedTypes.IsOwnedType(receiver.Type, context.Model.Clones);
    }

    private static void JudgeArguments(AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, Method? callee, StorageCheck storage)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= parameters.Count)
            {
                continue;
            }

            var parameter = parameters[slot];
            if(LentValues.ReadonlyTemporary(arguments[i], parameter, callee, context.Model.Clones))
            {
                continue;
            }

            if(PositionDecision.ByReferenceArgument(parameter.Modifier) is { } position)
            {
                JudgeReference(
                    context, arguments[i], position, writable: PositionDecision.WritableArgument(parameter.Modifier) is not null, storage,
                    () => ValueWrites.ThroughParameter(context.Graphs, callee, slot));
            }
            else if(LendingConvention.LendsOriginalStorage(parameter, arguments[i].Type))
            {
                JudgeLocationLend(context, arguments[i], storage);
            }
        }
    }

    private static void JudgeReceiver(AnalysisContext context, InvocationExpression call, Func<Method, ThisTier> level)
    {
        if(call is not { Signature.ClrReceiver.Direction: ByRefDirection.Ref, Method: { } method } || Operands.ReceiverOf(call) is not { } receiver
            || OwnedTypes.IsOwnedValue(receiver.Type, context.Model.Clones))
        {
            return;
        }

        var position = $"passed as the ref receiver of '{method.Name}'";
        if(ReferenceReceivers.Refused(call, context.RootOf(call), context.MemberOf(call), context.Model.TaskDrops) is { } value)
        {
            context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, receiver.Node, [receiver], new NameValue(value), new EnumValue(position));
        }
        else if(ConstrainedReceiver(context.Graphs, receiver, context.Model.Clones) is { } constrained)
        {
            constrained.Report(context, receiver);
        }
        else if(ReadonlyLocalReceivers.MutableCall(context.Graphs, call, static _ => false, includeDirectParameters: true, context.Model.Clones) is null)
        {
            ReadonlyStorage.Of(receiver, ReadonlyStorage.MemberOf(context, receiver), context.Model.Clones, level)?.Report(context, position);
        }
    }

    private static ReadonlyParameterWrite? ConstrainedReceiver(FlowGraphs flowGraphs, Expression receiver, CloneDerivation clones)
    {
        return Operands.Selected(receiver).Where(leaf => StorageLocations.NotALocation(leaf) is null)
            .Select(leaf => ReadonlyParameterReceivers.WriteThrough(flowGraphs, leaf, clones, writableReference: true)).FirstOrDefault(write => write is { ByConstraint: true });
    }

    private static void JudgeLocationLend(AnalysisContext context, Expression source, StorageCheck storage, object? access = null)
    {
        var member = ReadonlyStorage.MemberOf(context, access ?? source);
        var clones = context.Model.Clones;
        if(Operands.Unwrapped(source) is LocalReferenceExpression { Local: var self } && ReferenceEquals(self, PositionDecision.ExtensionReceiver(member))
            && OwnedTypes.IsValue(Requirement.Unrefined(self.Type)) && OwnedTypes.IsOwnedType(self.Type, clones))
        {
            return;
        }

        var at = access switch
        {
            PropertySubpattern property => property.Node,
            ListPattern list => list.Node,
            ListPatternElement element => element.Subpattern?.Node,
            _ => null,
        };

        // C# lends an element of a ReadOnlySpan<T> as a copy, which the callee may change.
        if(storage(source, use: access) is { } hit && !PositionDecision.IsReadonlySpanElement(hit.At))
        {
            hit.Report(context, "lent by location", at);
        }
    }

    private static void JudgeReference(AnalysisContext context, Expression source, string position, bool writable, StorageCheck storage, Func<bool>? writes = null)
    {
        if(source is FlagReadExpression read)
        {
            context.Report(ProgramModelDiagnostics.FlagIsNotAVariable, read.Node, [read], new NameValue(FlagReadDecision.Spelled(read.Receiver)));
        }
        else if((StorageLocations.NotALocation(source) ?? UnknownViewPlaces.CopyAssigned(source)) is { } what)
        {
            context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, source.Node, [source], new NameValue(what), new EnumValue(position));
        }
        else if(writable)
        {
            if(ReadonlyParameterReceivers.WriteThrough(context.Graphs, source, context.Model.Clones, writableReference: true) is { } parameterWrite
                && (!parameterWrite.ByConstraint || writes?.Invoke() != false))
            {
                parameterWrite.Report(context, source);
                return;
            }

            var hit = ReadonlyLocalReceivers.WriteThrough(source)
                ?? storage(source);
            hit?.Report(context, position);
        }
    }

    private static void ReportReadonly(AnalysisContext context, MistDiagnostic descriptor, SyntaxNode at, LocalReferenceExpression target, string action)
    {
        context.Report(
            descriptor, at, [target],
            new EnumValue(PositionDecision.ReadonlyKind(target.Local, context.MemberOf(target), context.Model.Clones)!), new NameValue(target.Local.Name), new EnumValue(action));
    }

    private static void JudgeCaptures(
        AnalysisContext context, MistDiagnostic descriptor, HashSet<LocalVariable> own, IReadOnlyList<object> inside)
    {
        foreach(var node in inside)
        {
            switch(node)
            {
                case LocalReferenceExpression reference when !own.Contains(reference.Local):
                    context.Report(descriptor, reference.Node, [reference], new EnumValue("outer variable"), new NameValue(reference.Local.Name));
                    break;
                case ThisExpression self:
                    context.Report(descriptor, self.Node, [self], new EnumValue("instance member"), new NameValue("this"));
                    break;
                case FieldReferenceExpression { Field.Modifiers.IsStatic: false } field:
                    context.Report(descriptor, field.Node, [field], new EnumValue("instance field"), new NameValue(field.Field.Name));
                    break;
                case PropertyReferenceExpression { Property.Modifiers.IsStatic: false } property:
                    context.Report(descriptor, property.Node, [property], new EnumValue("instance property"), new NameValue(property.Property.Name));
                    break;
            }
        }
    }
}