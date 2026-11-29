using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The call-site rules of a slot borrow (ownership-v3 Requirement 7.3, 7.4 and 7.6): the argument is written <c>ref</c>
/// (<see cref="ProgramAnalysisDiagnostics.SlotBorrowWithoutRef"/>), its location is declared with exactly the parameter's type
/// (<see cref="ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers"/>), and it is an Owning_Slot
/// (<see cref="ProgramAnalysisDiagnostics.NotAnOwningSlot"/>). Whether the slot is Live when it is lent is the flow's. It also
/// reports where the C# backend cannot lend a location, a slot borrow's or a <c>linear</c> struct's object borrow
/// (<see cref="LentLocationDecision"/>).
/// </summary>
internal sealed class SlotBorrowAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();

        foreach(var site in SlotBorrowArguments.All(context))
        {
            var argument = site.Argument;
            var location = SlotBorrowArguments.Location(argument);

            if(SlotBorrowArguments.NeedsRef(site.WrittenRef, site.Parameter.Modifier))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.SlotBorrowWithoutRef, argument.Node, [argument],
                    new NameValue(site.Parameter.Name), new NameValue(OwnershipFlow.Spelled(location) ?? "the argument"));
            }

            if(site.ParameterType is { } parameterType && StorageLocations.NotALocation(location) is null
                && SlotBorrowArguments.DeclaredType(location) is var declared && Judged(declared) && Judged(parameterType)
                && SlotBorrowArguments.TypeDiffers(declared, parameterType))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers, argument.Node, [argument],
                    new NameValue(OwnershipFlow.Spelled(location) ?? "the argument"), DiagnosticSnapshot.Type(declared),
                    new NameValue(site.Parameter.Name), DiagnosticSnapshot.Type(parameterType));
            }

            var root = context.RootOf(argument);
            var slot = SlotRoot.Of(location, LocalOwnership.For(root ?? argument), tiers, context.MemberOf(argument), root);

            if(OwningSlots.Why(slot) is { } reason)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.NotAnOwningSlot, argument.Node, [argument],
                    new EnumValue("lend the slot of"), new NameValue(slot.Location), new EnumValue(reason));
            }
        }

        JudgeLends(context, JudgeDeclarations(context, tiers), tiers);
    }

    private static HashSet<LocalVariable> JudgeDeclarations(AnalysisContext context, ThisTiers tiers)
    {
        var members = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null }).ToList();
        var callables = members.SelectMany(type => type.EnumerateDelegates()).Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function));

        foreach(var callable in callables)
        {
            foreach(var parameter in callable.ParametersList)
            {
                ReportDeclared(context, parameter, LentLocationDecision.Declared(parameter, callable));
                if(parameter.DeclarationNode is { } declared && LentLocationDecision.Asynchronous(parameter, callable, context.Model.Clones) is { } byReference)
                {
                    context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, declared, [], new NameValue(parameter.Name), new EnumValue(byReference));
                }
            }

            if(callable is { DeclarationNode: { } at } && LentLocationDecision.Receiver(callable, tiers, context.Model.Clones, context.Types, context.Model.TypeInterner) is { } reason)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationInAsync, at, [], new NameValue(callable.DeclaringBlock?.Receiver?.Name ?? "this"), new EnumValue(reason));
            }
        }

        foreach(var indexer in members.SelectMany(type => type.IndexersList))
        {
            foreach(var parameter in indexer.ParametersList)
            {
                ReportDeclared(context, parameter, LentLocationDecision.Declared(parameter, indexer));
            }
        }

        var asynchronous = context.Bodies.Where(root => root.Member is Method { Modifiers.IsAsync: true }).Select(root => (root.Root, Body: root.Root))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Where(local => local.Function.Modifiers.IsAsync)
                .Select(local => (Root: context.RootOf(local) ?? local.Body, Body: (object)local.Body)));
        foreach(var (root, body) in asynchronous)
        {
            var ownership = LocalOwnership.For(root);
            var nested = BodyWalker.DescendantsAndSelf(body).OfType<LocalFunctionStatement>().Where(local => !ReferenceEquals(local.Body, body))
                .SelectMany(local => BodyWalker.DescendantsAndSelf(local.Body)).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach(var declaration in BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Where(declaration => !nested.Contains(declaration)
                && StructLeases.Locates(declaration, ownership)))
            {
                ReportLease(context, ProgramAnalysisDiagnostics.LentLocationInAsync, declaration, "an async member cannot hold a lease local by location");
            }
        }

        var refused = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var copies = ReceiverSites.PatternCopies(context.Nodes);
        foreach(var declaration in context.Nodes.OfType<LocalDeclarationStatement>().Where(declaration => StructLeases.IsDeclaredLease(declaration.Local)
            && (declaration.Initializer is not { } initializer || !FreshLeaves.All(initializer))))
        {
            if(LocalOwnership.For(context.RootOf(declaration) ?? declaration) is var ownership && StructLeases.DeclaredCapped(declaration, ownership)
                && !(ownership.IsCaptured(declaration.Local) && EscapeAnalyzer.Refused(declaration.Local, every: false)))
            {
                ReportLease(context, ProgramAnalysisDiagnostics.LentLocationUnsupported, declaration, "the backend cannot hold the lender's location in this lease");
                _ = refused.Add(declaration.Local);
            }
            else if(declaration.Initializer is { } lender && ReceiverSites.Copied(lender is CloneExpression { IsPending: true } clone ? clone.Source : lender, copies) is { } copied)
            {
                ReportLease(context, ProgramAnalysisDiagnostics.LentLocationUnsupported, declaration, copied);
                _ = refused.Add(declaration.Local);
            }
        }

        return refused;
    }

    private static void ReportLease(AnalysisContext context, MistDiagnostic descriptor, LocalDeclarationStatement declaration, string reason)
    {
        if((declaration.Local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
        {
            context.Report(descriptor, at, [], new NameValue(declaration.Local.Name), new EnumValue(reason));
        }
    }

    private static void ReportDeclared(AnalysisContext context, Parameter parameter, string? unsupported)
    {
        if(parameter.DeclarationNode is { } at && unsupported is not null)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationUnsupported, at, [], new NameValue(parameter.Name), new EnumValue(unsupported));
        }
    }

    private static void JudgeLends(AnalysisContext context, HashSet<LocalVariable> refused, ThisTiers tiers)
    {
        var narrowed = ReceiverSites.PatternCopies(context.Nodes);
        var cells = new HeldCellLends(context, tiers);

        foreach(var node in context.Nodes)
        {
            if(node is InvocationExpression celled)
            {
                cells.Judge(celled);
            }

            if(node is InvocationExpression { Method: { } callee } changing && StructReceivers.Changed(changing, tiers) is { } receiver)
            {
                JudgeReceiver(context, receiver, callee, narrowed);
            }
            else if(node is InvocationExpression { Method: { } slot, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var generic } }
                && SlotFillers.ChangesInPlace(slot, generic.Type, tiers, context.Model.Clones))
            {
                JudgeReceiver(context, generic, slot, narrowed);
            }
            else if(node is InvocationExpression { Method: { } conditional } invocation && StructReceivers.ChangedCopy(invocation, tiers) is { } copied)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationUnsupported, copied.Node, [copied], new NameValue(OwnershipFlow.Spelled(copied) ?? "the receiver"),
                    new EnumValue($"a conditional access calls '{conditional.Name}' on a copy of the value"));
            }

            if(ReceiverSites.Closure(node, context.MemberOf(node)) is var (subject, reason, asynchronous)
                && (node is LocalFunctionStatement local ? local.Function.DeclarationNode : (node as Expression)?.Node) is { } at)
            {
                context.Report(
                    asynchronous ? ProgramAnalysisDiagnostics.LentLocationInAsync : ProgramAnalysisDiagnostics.LentLocationUnsupported, at, [],
                    new NameValue(subject), new EnumValue(reason));
            }

            if(node is FunctionReferenceExpression { Method: { } referenced } reference && reference.Node is { } named
                && LentLocationDecision.CelledValue(referenced, tiers, context.Model.Clones) is { } celledValue)
            {
                context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, named, [reference], new NameValue(referenced.Name), new EnumValue(celledValue));
            }

            if(node is AsyncExpression { IsLift: true } or AsyncBlockExpression)
            {
                foreach(var use in LiftOperands.Uncapturable(context, (Expression)node, tiers))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.AsyncLocationUncapturable, use.At.Node, [use.At], new NameValue(use.Subject), new NameValue(LiftOperands.Described(node)),
                        new EnumValue(use.Reason));
                }
            }

            switch(node)
            {
                case LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } bound } when ReceiverSites.Replaces(bound, context.MemberOf(bound)):
                    context.Report(
                        ProgramAnalysisDiagnostics.ReceiverReplaced, bound.Node, [bound], new EnumValue("bind a writable ref to"), new NameValue(MemberName(context.MemberOf(bound))));
                    break;
                case InvocationExpression { Parameters: { } parameters } invocation:
                    JudgeArguments(context, invocation.Arguments, parameters, invocation.ParameterTypes, chained: false, narrowed);
                    break;
                case NewExpression { Constructor: { } constructor } creation:
                    JudgeArguments(context, creation.Arguments, constructor.ParametersList, creation.ParameterTypes, chained: false, narrowed);
                    break;
                case ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry:
                    JudgeArguments(context, [entry.Value], add.ParametersList, parameterTypes: null, chained: true, narrowed);
                    break;
                case AssignmentExpression assignment:
                    foreach(var (target, value) in Deconstructions.Pairs(assignment))
                    {
                        ReportAssigned(context, target, value, refused);
                        JudgeWritten(context, target, "assign to", narrowed);
                    }

                    break;
                case CompoundAssignmentExpression compound:
                    ReportAssigned(context, compound.Target, value: null, refused);
                    JudgeWritten(context, compound.Target, "update", narrowed);
                    break;
                case SwapExpression or ReplaceExpression:
                    foreach(var written in Exchanges.Written(node))
                    {
                        JudgeWritten(context, written, "exchange", narrowed);
                    }

                    break;
            }
        }

        foreach(var constructor in context.Bodies.Select(root => root.Member).OfType<Constructor>().Distinct())
        {
            if(constructor.ChainedConstructor is { } chained)
            {
                JudgeArguments(context, constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainParameterTypes, chained: true, narrowed);
            }
        }
    }

    private static void JudgeArguments(
        AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? parameterTypes, bool chained,
        IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        for(var i = 0; i < arguments.Count && i < parameters.Count; i++)
        {
            var closed = parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : parameters[i].Type;
            if(LentLocationDecision.Argument(arguments[i], parameters[i], closed, chained, narrowed) is { } unsupported)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationUnsupported, arguments[i].Node, [arguments[i]],
                    new NameValue(OwnershipFlow.Spelled(SlotBorrowArguments.Location(arguments[i])) ?? "the argument"), new EnumValue(unsupported));
            }
            else if(parameters[i].Modifier is { IsRef: true, IsReadonly: false } && ReceiverSites.Copied(arguments[i], narrowed) is { } copied)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationUnsupported, arguments[i].Node, [arguments[i]],
                    new NameValue(OwnershipFlow.Spelled(SlotBorrowArguments.Location(arguments[i])) ?? "the argument"), new EnumValue(copied));
            }
            else if(LentLocationDecision.Awaited(arguments, parameters, i) is { } awaited)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationInAsync, arguments[i].Node, [arguments[i]],
                    new NameValue(OwnershipFlow.Spelled(arguments[i]) ?? "the argument"), new EnumValue(awaited));
            }
        }
    }

    private static void JudgeReceiver(AnalysisContext context, Expression receiver, Method callee, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        if(OwnershipAnalyzer.Refused(context, receiver))
        {
            return;
        }

        if(ReceiverSites.Unsupported(receiver, callee, narrowed) is { } unsupported)
        {
            context.Report(
                ProgramAnalysisDiagnostics.LentLocationUnsupported, receiver.Node, [receiver],
                new NameValue(OwnershipFlow.Spelled(receiver) ?? "the receiver"), new EnumValue(unsupported));
        }
        else if(!FreshLeaves.All(receiver) && ReceiverSites.Readonly(receiver, context.MemberOf(receiver)) is { } hit)
        {
            hit.Report(context, $"changed by '{callee.Name}'");
        }
    }

    private static void JudgeWritten(AnalysisContext context, Expression target, string action, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        var member = context.MemberOf(target);
        if(action != "exchange" && ReceiverSites.Replaces(target, member))
        {
            context.Report(ProgramAnalysisDiagnostics.ReceiverReplaced, target.Node, [target], new EnumValue(action), new NameValue(MemberName(member)));
        }
        else if(target is not LocalReferenceExpression && ReceiverSites.Copied(target, narrowed) is { } copied)
        {
            context.Report(
                ProgramAnalysisDiagnostics.LentLocationUnsupported, target.Node, [target],
                new NameValue(OwnershipFlow.Spelled(target) ?? "the target"), new EnumValue(copied));
        }
    }

    private static string MemberName(object? member)
    {
        return member switch
        {
            Method method => method.Name,
            Property property => property.Name,
            Indexer => "this[]",
            _ => "this",
        };
    }

    private static void ReportAssigned(AnalysisContext context, Expression target, Expression? value, HashSet<LocalVariable> refused)
    {
        if(LentLocationDecision.Assigned(target, value) is { } reason && target is LocalReferenceExpression reference && !refused.Contains(reference.Local))
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationUnsupported, target.Node, [target], new NameValue(reference.Local.Name), new EnumValue(reason));
        }
    }

    private static bool Judged(IMistType type)
    {
        return type is not ErrorType;
    }
}