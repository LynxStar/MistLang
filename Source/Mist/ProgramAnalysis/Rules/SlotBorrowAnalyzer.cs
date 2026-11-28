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

        JudgeDeclarations(context);
        JudgeLends(context);
    }

    private static void JudgeDeclarations(AnalysisContext context)
    {
        var members = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null }).ToList();
        var callables = members.SelectMany(type => type.EnumerateDelegates()).Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function));

        foreach(var callable in callables)
        {
            foreach(var parameter in callable.ParametersList)
            {
                ReportDeclared(context, parameter, LentLocationDecision.Declared(parameter, callable), callable.Modifiers.IsAsync);
            }
        }

        foreach(var indexer in members.SelectMany(type => type.IndexersList))
        {
            foreach(var parameter in indexer.ParametersList)
            {
                ReportDeclared(context, parameter, LentLocationDecision.Declared(parameter, indexer), asynchronous: false);
            }
        }

        foreach(var root in context.Bodies.Where(root => root.Member is Method { Modifiers.IsAsync: true }))
        {
            var ownership = LocalOwnership.For(root.Root);
            foreach(var declaration in BodyWalker.DescendantsAndSelf(root.Root).OfType<LocalDeclarationStatement>().Where(declaration => StructLeases.Locates(declaration.Local, ownership)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationInAsync, declaration.Local.DeclarationNode ?? declaration.Initializer!.Node, [],
                    new NameValue(declaration.Local.Name), new EnumValue("an async member cannot hold a lease local by location"));
            }
        }
    }

    private static void ReportDeclared(AnalysisContext context, Parameter parameter, string? unsupported, bool asynchronous)
    {
        if(parameter.DeclarationNode is not { } at)
        {
            return;
        }

        if(unsupported is not null)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationUnsupported, at, [], new NameValue(parameter.Name), new EnumValue(unsupported));
        }
        else if(asynchronous && LentLocationDecision.Asynchronous(parameter) is { } reason)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, at, [], new NameValue(parameter.Name), new EnumValue(reason));
        }
    }

    private static void JudgeLends(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case InvocationExpression { Parameters: { } parameters } invocation:
                    JudgeArguments(context, invocation.Arguments, parameters, invocation.ParameterTypes, chained: false);
                    break;
                case NewExpression { Constructor: { } constructor } creation:
                    JudgeArguments(context, creation.Arguments, constructor.ParametersList, creation.ParameterTypes, chained: false);
                    break;
                case ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry:
                    JudgeArguments(context, [entry.Value], add.ParametersList, parameterTypes: null, chained: true);
                    break;
                case AssignmentExpression assignment:
                    foreach(var (target, value) in Deconstructions.Pairs(assignment))
                    {
                        ReportAssigned(context, target, value);
                    }

                    break;
                case CompoundAssignmentExpression compound:
                    ReportAssigned(context, compound.Target, value: null);
                    break;
            }
        }

        foreach(var constructor in context.Bodies.Select(root => root.Member).OfType<Constructor>().Distinct())
        {
            if(constructor.ChainedConstructor is { } chained)
            {
                JudgeArguments(context, constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainParameterTypes, chained: true);
            }
        }
    }

    private static void JudgeArguments(
        AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? parameterTypes, bool chained)
    {
        for(var i = 0; i < arguments.Count && i < parameters.Count; i++)
        {
            var closed = parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : parameters[i].Type;
            if(LentLocationDecision.Argument(arguments[i], parameters[i], closed, chained) is { } unsupported)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationUnsupported, arguments[i].Node, [arguments[i]],
                    new NameValue(OwnershipFlow.Spelled(SlotBorrowArguments.Location(arguments[i])) ?? "the argument"), new EnumValue(unsupported));
            }
            else if(LentLocationDecision.Awaited(arguments, parameters, i) is { } awaited)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentLocationInAsync, arguments[i].Node, [arguments[i]],
                    new NameValue(OwnershipFlow.Spelled(arguments[i]) ?? "the argument"), new EnumValue(awaited));
            }
        }
    }

    private static void ReportAssigned(AnalysisContext context, Expression target, Expression? value)
    {
        if(LentLocationDecision.Assigned(target, value) is { } reason && target is LocalReferenceExpression reference)
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationUnsupported, target.Node, [target], new NameValue(reference.Local.Name), new EnumValue(reason));
        }
    }

    private static bool Judged(IMistType type)
    {
        return type is not ErrorType;
    }
}