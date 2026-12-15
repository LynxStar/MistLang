using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PositionAnalyzer : IProgramAnalyzer
{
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
            switch(node)
            {
                case AssignmentExpression assignment when ReadonlyLocalReceivers.WriteOf(assignment) is { } localWrite:
                    localWrite.Report(context, "assigned to");
                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is null && StorageLocations.NotAssignable(assignment.Target) is { } value:
                    context.Report(ProgramAnalysisDiagnostics.NotAssignable, assignment.Target.Node, [assignment.Target], new NameValue(value));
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

                case AssignmentExpression { Target: var target } when HolderOf(context, target, level) is { } held:
                    held.Report(context, "assigned to");
                    break;

                case CompoundAssignmentExpression compound when ReadonlyLocalReceivers.WriteOf(compound) is { } localWrite:
                    localWrite.Report(context, "assigned to");
                    break;

                case CompoundAssignmentExpression compound when StorageLocations.NotAssignable(compound.Target) is { } value:
                    context.Report(ProgramAnalysisDiagnostics.NotAssignable, compound.Target.Node, [compound.Target], new NameValue(value));
                    break;

                case CompoundAssignmentExpression { Target: LocalReferenceExpression target } compound
                    when PositionDecision.Reassignment(target.Local, context.MemberOf(target), context.Model.Clones) is { } reassigned:
                    ReportReadonly(context, reassigned, compound.Node, target, "reassigned");
                    break;

                case CompoundAssignmentExpression { Target: not LocalReferenceExpression and var target } compound
                    when PositionDecision.ReadonlyReference(target) is { } through:
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, compound.Node, [target], new NameValue(through), new EnumValue("assigned to"));
                    break;

                case CompoundAssignmentExpression { Target: var target } when HolderOf(context, target, level) is { } held:
                    held.Report(context, "assigned to");
                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var written in Exchanges.Written(node))
                    {
                        JudgeExchanged(context, (Expression)node, written, level);
                    }

                    break;

                case RefRebindStatement rebind when rebind.Local is { } rebound:
                    JudgeReference(context, rebind.Source, $"bound to ref local '{rebound.Name}'", writable: !rebound.IsReadonly, level);
                    break;

                case RefRebindStatement rebind when !context.HasFailure(rebind.Target):
                    context.Report(ProgramAnalysisDiagnostics.RefRebindRequiresLocal, rebind.Target.Node, [rebind.Target]);
                    break;

                case LocalDeclarationStatement { Local: { IsRef: true } local, Initializer: { } aliased }:
                    JudgeReference(context, aliased, $"bound to ref local '{local.Name}'", writable: !local.IsReadonly, level);
                    break;

                case LocalDeclarationStatement { Local: { IsRef: false } lease, Initializer: { } lent }
                    when LocalTiers.Located(lease, bound: null) && (BodyTiers.Written(lease) ?? check.Value.TierOf(lease)) == Holder.Borrowed:
                    JudgeLocationLend(context, lent, level);
                    break;

                case ReturnStatement { IsRef: true, Value: { } value } returned:
                    JudgeReference(context, value, "returned by ref", writable: !readonlyReturns.Contains(returned), level);
                    break;

                case InvocationExpression { Parameters: { } parameters } call:
                    JudgeArguments(context, call.Arguments, parameters, call.Method, level);
                    JudgeReceiver(context, call, level);
                    break;

                case NewExpression { Constructor: { } constructor } creation:
                    JudgeArguments(context, creation.Arguments, constructor.ParametersList, constructor, level);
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

    private static void JudgeExchanged(AnalysisContext context, Expression exchange, Expression written, Func<Method, ThisTier> level)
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
            HolderOf(context, written, level)?.Report(context, action);
        }
    }

    private static ReadonlyHit? HolderOf(AnalysisContext context, Expression target, Func<Method, ThisTier> level)
    {
        return Operands.Unwrapped(target) is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
            && OwnedTypes.IsValueHolder(receiver.Type)
            ? ReadonlyStorage.Of(receiver, ReadonlyStorage.MemberOf(context, target), context.Model.Clones, level, holdsPart: true)
            : null;
    }

    private static void JudgeReceiver(AnalysisContext context, InvocationExpression call, Func<Method, ThisTier> level)
    {
        if(call is { Method: { Modifiers.IsStatic: false } method, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } }
            && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) && OwnedTypes.IsOwnedType(receiver.Type, context.Model.Clones)
            && level(method) == ThisTier.Borrowed)
        {
            JudgeLocationLend(context, receiver, level);
        }
    }

    private static void JudgeArguments(AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, Method? callee, Func<Method, ThisTier> level)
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
                JudgeReference(context, arguments[i], position, writable: PositionDecision.WritableArgument(parameter.Modifier) is not null, level);
            }
            else if(LendingConvention.LendsStorage(parameter, arguments[i].Type)
                && !LendingConvention.AllowsPrivateCopy(parameter, arguments[i].Type))
            {
                JudgeLocationLend(context, arguments[i], level);
            }
        }
    }

    private static void JudgeLocationLend(AnalysisContext context, Expression source, Func<Method, ThisTier> level)
    {
        var member = ReadonlyStorage.MemberOf(context, source);
        var clones = context.Model.Clones;
        if(Operands.Unwrapped(source) is LocalReferenceExpression { Local: var self } && ReferenceEquals(self, PositionDecision.ExtensionReceiver(member))
            && OwnedTypes.IsValue(Requirement.Unrefined(self.Type)) && OwnedTypes.IsOwnedType(self.Type, clones))
        {
            return;
        }

        ReadonlyStorage.Of(source, member, clones, level)?.Report(context, "lent by location");
    }

    private static void JudgeReference(AnalysisContext context, Expression source, string position, bool writable, Func<Method, ThisTier> level)
    {
        if(StorageLocations.NotALocation(source) is { } what)
        {
            context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, source.Node, [source], new NameValue(what), new EnumValue(position));
        }
        else if(writable)
        {
            if(ReadonlyParameterReceivers.WriteThrough(source, writableReference: true) is { } parameterWrite)
            {
                parameterWrite.Report(context, source);
                return;
            }

            var hit = ReadonlyLocalReceivers.WriteThrough(source)
                ?? ReadonlyStorage.Of(source, ReadonlyStorage.MemberOf(context, source), context.Model.Clones, level);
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