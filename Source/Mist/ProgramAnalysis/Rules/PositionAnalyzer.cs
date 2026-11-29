using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PositionAnalyzer : IProgramAnalyzer
{
    public string Id => "operator-and-positional-checks";

    public void Analyze(AnalysisContext context)
    {
        var statementLevel = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var node in context.Nodes)
        {
            if(node is ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: true } assignment })
            {
                _ = statementLevel.Add(assignment);
            }
        }

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case AssignmentExpression assignment when StorageLocations.NotAssignable(assignment.Target) is { } value:
                    context.Report(ProgramAnalysisDiagnostics.NotAssignable, assignment.Target.Node, [assignment.Target], new NameValue(value));
                    break;

                case AssignmentExpression { IsCoalescing: true } coalescing when PositionDecision.Coalescing(statementLevel.Contains(coalescing)) is { } positional:
                    context.Report(positional, coalescing.Node, [coalescing.Target]);
                    break;

                case AssignmentExpression { Target: LocalReferenceExpression target } assignment
                    when PositionDecision.Reassignment(target.Local, context.MemberOf(assignment)) is { } reassigned:
                    ReportReadonly(context, reassigned, assignment.Node, target, "reassigned");
                    break;

                case AssignmentExpression { Target: not LocalReferenceExpression and var target } assignment
                    when PositionDecision.ReadonlyReference(target) is { } through:
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, assignment.Node, [target], new NameValue(through), new EnumValue("assigned to"));
                    break;

                case CompoundAssignmentExpression compound when StorageLocations.NotAssignable(compound.Target) is { } value:
                    context.Report(ProgramAnalysisDiagnostics.NotAssignable, compound.Target.Node, [compound.Target], new NameValue(value));
                    break;

                case CompoundAssignmentExpression { Target: LocalReferenceExpression target } compound
                    when PositionDecision.Reassignment(target.Local, context.MemberOf(compound)) is { } reassigned:
                    ReportReadonly(context, reassigned, compound.Node, target, "reassigned");
                    break;

                case CompoundAssignmentExpression { Target: not LocalReferenceExpression and var target } compound
                    when PositionDecision.ReadonlyReference(target) is { } through:
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, compound.Node, [target], new NameValue(through), new EnumValue("assigned to"));
                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var written in Exchanges.Written(node))
                    {
                        JudgeExchanged(context, (Expression)node, written);
                    }

                    break;

                case LocalDeclarationStatement { Local: { IsRef: true } local, Initializer: { } aliased }:
                    JudgeReference(context, aliased, $"bound to ref local '{local.Name}'", writable: !local.IsReadonly);
                    break;

                case ReturnStatement { IsRef: true, Value: { } returned }:
                    JudgeReference(context, returned, "returned by ref", writable: true);
                    break;

                case InvocationExpression { Parameters: { } parameters } call:
                    JudgeArguments(context, call.Arguments, parameters, call.Signature, call.Method, call.WrittenRef);
                    break;

                case NewExpression { Constructor: { } constructor } creation:
                    JudgeArguments(context, creation.Arguments, constructor.ParametersList, constructor, constructor, creation.WrittenRef);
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

    private static void JudgeExchanged(AnalysisContext context, Expression exchange, Expression written)
    {
        var action = exchange switch
        {
            SwapExpression => "swapped",
            ReplaceExpression { IsTake: true } => "taken from",
            _ => "replaced",
        };

        if(written is LocalReferenceExpression target)
        {
            if(PositionDecision.Reassignment(target.Local, context.MemberOf(exchange)) is { } reassigned)
            {
                ReportReadonly(context, reassigned, written.Node, target, action);
            }
        }
        else if(PositionDecision.ReadonlyReference(written) is { } through)
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, written.Node, [written], new NameValue(through), new EnumValue(action));
        }
    }

    private static void JudgeArguments(
        AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, Method? callee, Method? called, IReadOnlyList<bool> writtenRef)
    {
        for(var i = 0; i < arguments.Count && i < parameters.Count; i++)
        {
            if(ForeignMembers.Taken(parameters[i], called, arguments[i], context.Model.Clones, i < writtenRef.Count && writtenRef[i]) is { IsRef: false } && parameters[i].Modifier.IsRef)
            {
                JudgeMovedIn(context, arguments[i]);
                continue;
            }

            if(PositionDecision.ByReferenceArgument(parameters[i].Modifier) is { } position)
            {
                JudgeReference(
                    context, arguments[i], position, writable: PositionDecision.WritableArgument(parameters[i].Modifier) is not null,
                    leaseRoots: SlotBorrowArguments.IsSlotBorrow(parameters[i], callee));
            }
            else if(LendingConvention.ByLocation(parameters[i]) && StorageLocations.NotALocation(arguments[i]) is null && arguments[i] is not ThisExpression
                && !(OwnershipAnalyzer.Unwrapped(arguments[i]) is LocalReferenceExpression { Local: var self } && ReferenceEquals(self, ThisTiers.ValueReceiver(context.MemberOf(arguments[i]))))
                && ReadonlyStorage.Of(arguments[i], context.MemberOf(arguments[i]), leaseRoots: true) is { } hit)
            {
                hit.Report(context, "lent by location");
            }
        }
    }

    /// <summary>
    /// An owned value a .NET <c>in</c> parameter takes is moved into the call (ownership-v3 Requirement 11.1), and the backend
    /// passes the location it moves from; a copy Mist makes for the call has none, so it is refused as a value that is not one.
    /// </summary>
    private static void JudgeMovedIn(AnalysisContext context, Expression argument)
    {
        var moved = OwnershipAnalyzer.Unwrapped(argument) is CloneExpression clone && LocalOwnership.IsElided(clone) ? clone.Source : argument;
        if(StorageLocations.NotALocation(moved) is not { } what)
        {
            return;
        }

        var target = OwnershipAnalyzer.Unwrapped(argument) is CloneExpression { Source: var copied } && StorageLocations.NotALocation(copied) is null
            ? $"the copy of '{OwnershipFlow.Spelled(copied) ?? "the argument"}' that the .NET member takes"
            : what;
        context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, argument.Node, [argument], new NameValue(target), new EnumValue("passed by reference to an in parameter"));
    }

    private static void JudgeReference(AnalysisContext context, Expression source, string position, bool writable, bool leaseRoots = false)
    {
        if(StorageLocations.NotALocation(source) is { } what)
        {
            context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, source.Node, [source], new NameValue(what), new EnumValue(position));
        }
        else if(writable && ReadonlyStorage.Of(source, context.MemberOf(source), leaseRoots) is { } hit)
        {
            hit.Report(context, position);
        }
    }

    private static void ReportReadonly(AnalysisContext context, MistDiagnostic descriptor, SyntaxNode at, LocalReferenceExpression target, string action)
    {
        context.Report(
            descriptor, at, [target],
            new EnumValue(PositionDecision.ReadonlyKind(target.Local, context.MemberOf(target))!), new NameValue(target.Local.Name), new EnumValue(action));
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