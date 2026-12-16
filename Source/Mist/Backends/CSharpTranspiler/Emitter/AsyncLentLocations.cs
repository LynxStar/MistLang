using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncLentLocations
{
    private readonly HashSet<LocalVariable> lenders = [];
    private readonly HashSet<Parameter> incoming = [];

    public HashSet<LocalVariable> SuspendedPatterns { get; } = [];

    public HashSet<LocalVariable> RefusedAliases { get; } = [];

    private Block? scope;
    private Dictionary<LocalVariable, bool>? suspended;

    public bool HeldOverAwait(LocalVariable local)
    {
        return Suspensions().ContainsKey(local);
    }

    public bool CanReplayPattern(LocalVariable local)
    {
        return Suspensions().GetValueOrDefault(local);
    }

    private Dictionary<LocalVariable, bool> Suspensions()
    {
        if(suspended is not null)
        {
            return suspended;
        }

        suspended = [];
        if(scope is not null)
        {
            foreach(var (location, canReplay) in UnitHoisting.LocationsBeforeAwait(scope, includeResumableSelections: false))
            {
                foreach(var reference in BodyWalker.DescendantsAndSelf(location).OfType<LocalReferenceExpression>())
                {
                    suspended[reference.Local] = canReplay && suspended.GetValueOrDefault(reference.Local, true);
                }
            }
        }

        return suspended;
    }

    public static Method? AsyncBody(Method? method)
    {
        var declaration = method is null ? null : AsyncPromotion.Declaration(method);
        return declaration?.Body is not null && AsyncPromotion.EmitsAsync(declaration) ? declaration : null;
    }

    public static bool TakesCell(Method? method, Parameter parameter)
    {
        if(method is null || !AsyncPromotion.EmitsAsync(method))
        {
            return false;
        }

        var declaration = AsyncPromotion.Declaration(method);
        return PassesLocation(declaration, parameter)
            && (declaration.Body is not null || LendingConvention.AllowsPrivateCopy(parameter));
    }

    public static bool PassesLocation(Method method, Parameter parameter)
    {
        if(AsyncPromotion.EmitsAsync(method) && LendingConvention.AllowsPrivateCopy(parameter)
            && (LendingConvention.BorrowsTypeParameter(parameter)
                || method is Operator or CastOperator or Constructor { ChainKind: not ConstructorChainKind.None }))
        {
            return false;
        }

        return LendingConvention.PassesLocation(parameter);
    }

    public static bool NeedsLocationArgument(Method method)
    {
        var declaration = AsyncPromotion.Declaration(method);
        return AsyncStructReceiver.NeedsCell(declaration) || declaration.ParametersList.Any(parameter => TakesCell(declaration, parameter));
    }

    public static bool RefusesSlot(Method slot, Method answer, DiagnosticBag diagnostics)
    {
        var contract = AsyncBody(slot);
        var implementation = AsyncBody(answer);
        if((contract is null && implementation is null) || CellPositions(contract).SequenceEqual(CellPositions(implementation)))
        {
            return false;
        }

        var member = implementation ?? contract!;
        Refuse(member, member.DeclarationNode ?? member.Body!.Node,
            $"abstract member '{slot.Name}' and its implementation pass a parameter by location differently", diagnostics);
        return true;
    }

    private static IEnumerable<int> CellPositions(Method? asynchronous)
    {
        for(var i = 0; asynchronous is not null && i < asynchronous.ParametersList.Count; i++)
        {
            if(TakesCell(asynchronous, asynchronous.ParametersList[i]) && LendingConvention.RequiresOriginal(asynchronous.ParametersList[i]))
            {
                yield return i;
            }
        }
    }

    public static string CellType(string type)
    {
        return $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<{type}>";
    }

    public static AsyncLentLocations In(Block body, Method? method)
    {
        var locations = new AsyncLentLocations { scope = body };
        locations.RegisterParameters(method);

        var selected = new Dictionary<LocalVariable, SwitchExpression>();
        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            switch(node)
            {
                case IsPatternExpression test when BodyEmitter.LocationOperand(test.Scrutinee) is SwitchExpression choice:
                    registerSelection(choice, BodyEmitter.WholeBindings(test.Pattern));
                    break;
                case SwitchExpression test when BodyEmitter.LocationOperand(test.Scrutinee) is SwitchExpression choice:
                    registerSelection(choice, test.Arms.SelectMany(arm => BodyEmitter.WholeBindings(arm.Pattern)));
                    break;
                case InvocationExpression call:
                    locations.RegisterCall(call.Method, call.Arguments, call.Receiver is MemberAccessExpression { IsConditional: true } ? null : Operands.ReceiverOf(call));
                    break;
                case NewExpression creation:
                    locations.RegisterCall(creation.Constructor, creation.Arguments);
                    break;
                case Expression expression when expression is not CompoundAssignmentExpression && AsyncOperators.Called(expression) is { } operation && AsyncOperators.Applies(operation):
                    locations.RegisterCall(operation, AsyncOperatorEmitter.Operands(expression).Arguments);
                    break;
                case Expression expression when AsyncAccessors.IsUse(expression):
                    var target = expression is AssignmentExpression assignment ? assignment.Target : expression;
                    if(AsyncAccessorReceiver.At(target, AsyncAccessors.Called(expression)) is { HasCell: true })
                    {
                        locations.RegisterReceiver(AsyncAccessorReceiver.ExplicitReceiver(target));
                    }

                    break;
                case LocalDeclarationStatement declaration when AsyncStructReceiver.NeedsCell(DropInsertion.StructDrop(declaration.Local.Type)):
                    _ = locations.lenders.Add(declaration.Local);
                    break;
                case LocalFunctionStatement function:
                    locations.RegisterParameters(function.Function);
                    break;
            }
        }

        if(selected.Count > 0)
        {
            locations.SuspendedPatterns.UnionWith(locations.Suspensions().Keys.Where(selected.ContainsKey));
            var candidates = locations.SuspendedPatterns.Select(binding => Operands.Selected(selected[binding]).Select(Lender).ToArray())
                .Where(leaves => leaves.All(local => local is not null)).SelectMany(leaves => leaves).OfType<LocalVariable>().ToHashSet();
            locations.lenders.UnionWith(BodyWalker.DescendantsAndSelf(body).OfType<Block>()
                .SelectMany(block => block.Statements.OfType<LocalDeclarationStatement>())
                .Select(declaration => declaration.Local).Where(candidates.Contains));
        }

        locations.KeepOwners(body);
        return locations;

        void registerSelection(SwitchExpression choice, IEnumerable<LocalVariable> bindings)
        {
            foreach(var binding in bindings.Where(binding => StructLeases.PatternUsesLocation(binding, LocalTiers.Current, switchHoldsValue: false)
                && BodyEmitter.SameLocationType(choice.Type, binding.Type)))
            {
                selected[binding] = choice;
            }
        }
    }

    private void RegisterParameters(Method? method)
    {
        if(AsyncBody(method) is { } declaration)
        {
            incoming.UnionWith(declaration.ParametersList.Where(parameter => TakesCell(declaration, parameter)));
        }
    }

    private void RegisterCall(Method? target, IReadOnlyList<Expression> arguments, Expression? receiver = null)
    {
        if(target is null || !AsyncPromotion.EmitsAsync(target))
        {
            return;
        }

        var method = AsyncPromotion.Declaration(target);
        if(AsyncStructReceiver.NeedsCell(method))
        {
            RegisterReceiver(receiver);
        }

        var parameters = method.ParametersList;
        for(var i = 0; i < arguments.Count; i++)
        {
            var index = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(index < parameters.Count && Lender(arguments[i]) is { Parameter: null } local
                && TakesCell(method, parameters[index]))
            {
                _ = lenders.Add(local);
            }
        }
    }

    private void RegisterReceiver(Expression? receiver)
    {
        if(receiver is not null && AsyncReceiverStorage.Location(receiver) is LocalReferenceExpression { IsNarrowed: false, Local: { Parameter: null } owner })
        {
            _ = lenders.Add(owner);
        }
    }

    private void KeepOwners(Block body)
    {
        if(lenders.Count > 0)
        {
            // A cell must be the owner's original storage. Giving a lease local its own cell would duplicate the borrowed struct.
            lenders.IntersectWith(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Select(statement => statement.Local)
                .Where(local => lenders.Contains(local) && !local.IsRef && !LocalTiers.Current.IsLoan(local) && !RefStructs.Is(local.Type)));
        }
    }

    public bool Contains(LocalVariable local)
    {
        return local.Parameter is { } parameter ? incoming.Contains(parameter) : lenders.Contains(local);
    }

    public static void EmitArgument(Expression argument, Method method, Parameter parameter, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var asynchronous = AsyncPromotion.Declaration(method);
        var reason = EmitCell(argument, target, writer);
        if(reason is null)
        {
            return;
        }

        var slot = method.ParametersList.IndexOf(parameter);
        var declared = slot < 0 ? parameter : asynchronous.ParametersList[slot];
        if(LendingConvention.AllowsPrivateCopy(declared, argument.Type))
        {
            writer.Append($"new {CellType(TypeNameEmitter.EmitInferable(target ?? argument.Type))}(");
            EmitValue(argument, declared, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(!LendingConvention.PassesLocation(declared) || !RefusesCellType(declared))
        {
            Refuse(method, argument.Node, reason, diagnostics);
        }

        writer.Append("default!");
    }

    private static void EmitValue(Expression argument, Parameter parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
        if(LentCopies.ClonesArgument(parameter, argument, clones))
        {
            writer.Append(BodyEmitter.RenderAt(argument, BodyEmitter.PostfixPrecedence, diagnostics));
            writer.Append(".Clone()");
        }
        else
        {
            BodyEmitter.EmitExpression(argument, writer, diagnostics);
        }
    }

    public static string? EmitCell(Expression argument, IMistType? target, CSharpWriter writer)
    {
        if(argument is ThisExpression && ReceiverSpelling.CellOwner is { } self)
        {
            if(target is not null && !BodyEmitter.SameLocationType(self, target))
            {
                return "the lender and parameter require different storage types";
            }

            writer.Append(ReceiverSpelling.Carrier);
            return null;
        }

        if(NamedLocal(argument) is { Local: var alias } && LocalNames.AliasWasRefused(alias))
        {
            writer.Append("default!");
            return null;
        }

        if(Lender(argument) is { } local && LocalNames.HasCell(local))
        {
            if(target is null || BodyEmitter.SameLocationType(local.Type, target))
            {
                writer.Append(LocalNames.Identifier(local));
                return null;
            }

            return "the lender and parameter require different storage types";
        }

        return MissingCellReason(argument);
    }

    private static string MissingCellReason(Expression argument)
    {
        var reference = NamedLocal(argument);
        if(reference is { IsNarrowed: true })
        {
            return "the local reference is narrowed and cannot supply its original storage";
        }

        return reference?.Local switch
        {
            { Parameter: not null } => "the parameter has no storage cell",
            { IsRef: true } => "the local is a lease or ref alias, not its own storage",
            { } local when LocalTiers.Current.IsLoan(local) => "the local is a lease or ref alias, not its own storage",
            { } local when RefStructs.Is(local.Type) => "the local's type is restricted to the stack",
            not null => "the local is introduced outside a standalone local declaration, for example by deconstruction or a pattern",
            _ => "this expression does not name a location carried in a storage cell",
        };
    }

    internal static LocalVariable? Lender(Expression argument)
    {
        return NamedLocal(argument) is { IsNarrowed: false } reference ? reference.Local : null;
    }

    private static LocalReferenceExpression? NamedLocal(Expression argument)
    {
        return argument switch
        {
            LocalReferenceExpression reference => reference,
            CloneExpression clone when CloneDemand.IsSkipped(clone) => NamedLocal(clone.Source),
            _ when BodyEmitter.SameValueConversion(argument) is { } inner => NamedLocal(inner),
            _ => null,
        };
    }

    public static void RefuseReceiver(Method method, DiagnosticBag diagnostics)
    {
        Refuse(method, method.DeclarationNode ?? method.Body!.Node, "its implicit struct receiver is passed by reference", diagnostics);
    }

    public static void CheckCellType(Method method, Parameter parameter, DiagnosticBag diagnostics)
    {
        if(RefusesCellType(parameter))
        {
            Refuse(method, parameter.DeclarationNode ?? method.DeclarationNode ?? method.Body!.Node, "the struct is restricted to the stack", diagnostics);
        }
    }

    private static bool RefusesCellType(Parameter parameter)
    {
        return RefStructs.Is(TypeNameEmitter.Closed(parameter.Type));
    }

    internal static void Refuse(Method method, SyntaxNode at, string reason, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, at, null, new NameValue(method.Name), new EnumValue(reason));
    }
}