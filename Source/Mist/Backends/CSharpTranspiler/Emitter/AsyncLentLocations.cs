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
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncLentLocations
{
    private readonly HashSet<LocalVariable> lenders = [];
    private readonly HashSet<Parameter> incoming = [];
    private readonly HashSet<Parameter> ownedParameters = [];
    private readonly HashSet<LocalVariable> boundVariables = [];
    private readonly HashSet<LocalVariable> ownedBoundVariables = [];
    private readonly Dictionary<LocalVariable, Expression> patternSources = [];
    private readonly Dictionary<LocalVariable, Expression> loanSources = [];

    public HashSet<LocalVariable> ReplayedLoans { get; } = [];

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
                var nodes = BodyWalker.DescendantsAndSelf(location).ToArray();
                var internalBindings = nodes.OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().ToHashSet();
                foreach(var reference in nodes.OfType<LocalReferenceExpression>().Where(reference => !internalBindings.Contains(reference.Local)))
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
        return (PassesLocation(declaration, parameter) || LendingConvention.BorrowsGenericUnion(parameter)
            || PreservesBorrowedStorage(declaration, parameter))
            && (declaration.Body is not null || LendingConvention.AllowsPrivateCopy(parameter));
    }

    private static bool PreservesBorrowedStorage(Method method, Parameter parameter)
    {
        return LendingConvention.AllowsPrivateCopy(parameter)
            && (method is Operator or CastOperator or Constructor { ChainKind: not ConstructorChainKind.None }
                || (LendingConvention.BorrowsTypeParameter(parameter)
                    && LendingConvention.LocatedStruct(parameter.Type)
                    && !TypeNameEmitter.IsReferenceKind(parameter.Type)));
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
        var nodes = BodyWalker.DescendantsAndSelf(body).ToArray();
        // An argument can declare the pattern that names its lender.
        foreach(var node in nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Initializer: { } initializer } declaration
                    when LendingConvention.AllowsPrivateCopy(TypeNameEmitter.Closed(declaration.Local.Type))
                        && StructLeases.Of(declaration.Local, LocalTiers.Current, addressable: true, asynchronous: false) == StructLease.Location:
                    locations.loanSources[declaration.Local] = BodyEmitter.AsyncLoanOperand(initializer);
                    break;
                case IsPatternExpression test:
                    registerPatterns(test.Scrutinee, BodyEmitter.WholeBindings(test.Pattern));
                    break;
                case SwitchExpression test:
                    registerPatterns(test.Scrutinee, test.Arms.SelectMany(arm => BodyEmitter.WholeBindings(arm.Pattern)));
                    break;
                case LambdaExpression or ForEachStatement:
                    locations.boundVariables.UnionWith(CapturedReceivers.Bindings(node).Where(variable => !variable.IsRef));
                    break;
            }
        }

        foreach(var node in nodes)
        {
            switch(node)
            {
                case InvocationExpression call:
                    locations.RegisterCall(QualifiedCall.Callee(call), call.Arguments,
                        call.Receiver is MemberAccessExpression { IsConditional: true } ? null : Operands.ReceiverOf(call), call.ParameterTypes);
                    if(AsyncSlotReceiver.RunsWritingAnswer(call))
                    {
                        locations.RegisterConstrainedReceiver(Operands.ReceiverOf(call)!);
                    }

                    break;
                case NewExpression creation:
                    locations.RegisterCall(creation.Constructor, creation.Arguments);
                    break;
                case Expression expression when expression is not CompoundAssignmentExpression && AsyncOperators.Called(expression) is { } operation && AsyncOperators.Applies(operation):
                    locations.RegisterCall(operation, AsyncOperatorEmitter.Operands(expression).Arguments);
                    break;
                case Expression expression when AsyncAccessors.IsUse(expression):
                    var target = expression switch
                    {
                        AssignmentExpression assignment => assignment.Target,
                        CompoundAssignmentExpression compound => compound.Target,
                        _ => expression,
                    };
                    if(AsyncAccessorReceiver.At(target, AsyncAccessors.Called(expression)) is { HasCell: true })
                    {
                        locations.RegisterReceiver(AsyncAccessorReceiver.ExplicitReceiver(target));
                    }

                    break;
                case IndexExpression index when BodyEmitter.ReplaysSelectedField(index):
                    locations.RegisterLenders(index.Receiver);
                    break;
                case LocalDeclarationStatement declaration when AsyncStructReceiver.NeedsCell(DropInsertion.StructDrop(declaration.Local.Type)):
                    _ = locations.lenders.Add(declaration.Local);
                    break;
                case LocalFunctionStatement function:
                    locations.RegisterParameters(function.Function);
                    break;
            }
        }

        foreach(var block in nodes.OfType<Block>())
        {
            for(var i = 0; i < block.Statements.Count; i++)
            {
                if(block.Statements[i] is LocalDeclarationStatement { Initializer: { } initializer } declaration
                    && locations.NeedsReplay(declaration)
                    && (BodyEmitter.ContainsAwait(initializer) || BodyEmitter.AwaitPrecedesRead(declaration, block.Statements.Skip(i + 1), LocalTiers.Current)))
                {
                    locations.RegisterLender(new LocalReferenceExpression(initializer.Node, declaration.Local));
                }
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

        void registerPatterns(Expression scrutinee, IEnumerable<LocalVariable> bindings)
        {
            var source = BodyEmitter.LocationOperand(scrutinee);
            foreach(var binding in bindings.Where(binding => StructLeases.PatternUsesLocation(binding, LocalTiers.Current, switchHoldsValue: false)))
            {
                if(source is SwitchExpression choice && BodyEmitter.SameLocationType(choice.Type, binding.Type))
                {
                    selected[binding] = choice;
                }

                if(source is LocalReferenceExpression or SwitchExpression or CoalesceExpression || BodyEmitter.SelectedField(source) is not null)
                {
                    locations.patternSources[binding] = source;
                }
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

    private void RegisterCall(Method? target, IReadOnlyList<Expression> arguments, Expression? receiver = null, IReadOnlyList<IMistType>? targets = null)
    {
        if(target is null)
        {
            return;
        }

        var method = AsyncPromotion.Declaration(target);
        if(AsyncStructReceiver.AcceptsStorage(method))
        {
            RegisterReceiver(receiver);
        }
        else if(receiver is not null && BodyEmitter.LendsReceiverBeforeAwait(method, receiver, arguments)
            && NeedsReplay(receiver))
        {
            RegisterLenders(receiver);
        }

        var parameters = method.ParametersList;
        for(var i = 0; i < arguments.Count; i++)
        {
            var index = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(index >= parameters.Count)
            {
                continue;
            }

            var parameter = parameters[index];
            var type = targets is not null && index < targets.Count ? targets[index] : parameter.Type;
            var operand = arguments[i];
            if(ArgumentKeywords.BorrowsByRef(parameter, method) && arguments.Skip(i + 1).Any(BodyEmitter.ContainsAwait)
                && (BodyEmitter.IsSuspendingCarrierSelection(operand, type) || NeedsReplay(operand)))
            {
                RegisterLenders(arguments[i]);
            }
            else if(TakesCell(method, parameter))
            {
                var argument = arguments[i];
                if(argument is ImplicitConversionExpression { Operator: null } conversion)
                {
                    argument = conversion.Operand;
                }

                if(BodyEmitter.LocationOperand(argument) is SwitchExpression or CoalesceExpression
                    && !LendingConvention.Located(TypeNameEmitter.Closed(argument.Type))
                    && !Operands.Selected(argument).Any(leaf => LendingConvention.Located(TypeNameEmitter.Closed(leaf.Type))))
                {
                    continue;
                }

                RegisterLenders(argument);
            }
        }
    }

    private bool NeedsReplay(LocalDeclarationStatement declaration)
    {
        var local = declaration.Local;
        if(!loanSources.TryGetValue(local, out var source) || !BodyEmitter.MaySelectLender(source))
        {
            return false;
        }

        return BorrowedCarrier.Supports(local.Type)
            || (BodyEmitter.UsesAsyncReceiverLoan(local.Type)
                && (StructLeases.ResumableLender(source, LocalTiers.Current) is null || NeedsReplay(source)));
    }

    private bool NeedsReplay(Expression operand)
    {
        return BodyEmitter.IsSuspendingPlainSelection(operand)
            || (LenderReference(Operands.Unwrapped(operand)) is { Local: var local }
                && (patternSources.ContainsKey(local) || loanSources.ContainsKey(local)));
    }

    private void RegisterLenders(Expression expression)
    {
        foreach(var leaf in Operands.Selected(expression))
        {
            if(leaf is MemberAccessExpression access && BodyEmitter.SelectedField(access) is { } field && TypeNameEmitter.IsValueKind(field.Owner))
            {
                RegisterLenders(access.Receiver);
            }
            else
            {
                RegisterLender(leaf);
            }
        }
    }

    private void RegisterLender(Expression expression)
    {
        while(LenderReference(expression) is { Local: var local } reference)
        {
            if(reference.IsNarrowed && (!LendingConvention.AllowsPrivateCopy(local.Type) || BodyEmitter.SameLocationType(local.Type, reference.Type)))
            {
                return;
            }

            if(local.Parameter is { } parameter)
            {
                if(parameter.Modifier is { Ownership: OwnershipKind.Owned, IsRef: false, Direction: ByRefDirection.None }
                    && TypeNameEmitter.Closed(parameter.Type) is var type && LendingConvention.Located(type)
                    && LendingConvention.AllowsPrivateCopy(type) && !RefStructs.Is(type))
                {
                    _ = ownedParameters.Add(parameter);
                }

                return;
            }

            if(loanSources.TryGetValue(local, out var initializer))
            {
                if(ReplayedLoans.Add(local))
                {
                    RegisterLenders(initializer);
                }

                return;
            }

            if(!patternSources.TryGetValue(local, out var source))
            {
                _ = lenders.Add(local);
                return;
            }

            if(source is SwitchExpression or CoalesceExpression || BodyEmitter.SelectedField(source) is not null)
            {
                RegisterLenders(source);
                return;
            }

            expression = source;
        }
    }

    private static LocalReferenceExpression? LenderReference(Expression expression)
    {
        return NamedLocal(expression)
            ?? (LenderStorage.Of(expression) is { RequiresSelection: false, Place.Root: LocalVariable local }
                ? new LocalReferenceExpression(expression.Node, local) : null);
    }

    private void RegisterReceiver(Expression? receiver)
    {
        if(receiver is not null)
        {
            if(BodyEmitter.IsSuspendingPlainSelection(receiver))
            {
                RegisterLenders(receiver);
            }
            else if(AsyncReceiverStorage.Location(receiver) is { } location)
            {
                RegisterLender(location);
            }
        }
    }

    private void RegisterConstrainedReceiver(Expression receiver)
    {
        if(NamedLocal(receiver) is { IsNarrowed: false, Local.Parameter: { Modifier: { IsRef: false, Direction: ByRefDirection.None, Ownership: OwnershipKind.Unrestricted } } parameter })
        {
            _ = ownedParameters.Add(parameter);
        }
        else if(Lender(receiver) is { } local && boundVariables.Contains(local))
        {
            _ = ownedBoundVariables.Add(local);
        }
        else
        {
            RegisterReceiver(receiver);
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
        return local.Parameter is { } parameter ? incoming.Contains(parameter) || OwnsCell(parameter) : lenders.Contains(local) || OwnsBoundCell(local);
    }

    public bool OwnsBoundCell(LocalVariable variable)
    {
        return ownedBoundVariables.Contains(variable) && CapturedReceivers.Box(variable) is null;
    }

    public bool OwnsCell(Parameter parameter)
    {
        return ownedParameters.Contains(parameter);
    }

    public static void EmitArgument(Expression argument, Method method, Parameter parameter, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics,
        IEnumerable<Expression>? later = null)
    {
        var asynchronous = AsyncPromotion.Declaration(method);
        var slot = method.ParametersList.IndexOf(parameter);
        var declared = slot < 0 ? parameter : asynchronous.ParametersList[slot];
        if(BodyEmitter.AsyncLoanProjection.Of(asynchronous, declared, target) is { } projection)
        {
            if(!BodyEmitter.EmitProjectedAsyncLoan(argument, projection, writer, diagnostics))
            {
                if(BodyEmitter.LendsAsyncField(argument))
                {
                    Refuse(method, argument.Node,
                        "a field cannot supply its storage cell. Move the field value into an owning local, lend that local, then put the value back", diagnostics);
                }
                else if(later?.Any(BodyEmitter.ContainsAwait) == true && BodyEmitter.LendsAsyncSelection(argument))
                {
                    BodyEmitter.RefuseSuspendedSelection(argument, diagnostics,
                        "Evaluate the selector and later arguments in their original order, then borrow the lender in the selected branch");
                }
                else
                {
                    Refuse(method, argument.Node, MissingCellReason(argument), diagnostics);
                }

                writer.Append("default!");
            }

            return;
        }

        if(BodyEmitter.EmitProjectedUnionLoan(argument, target ?? declared.Type, declared, writer, diagnostics)
            || BodyEmitter.EmitAsyncLoanArgument(argument, target, writer, diagnostics))
        {
            return;
        }

        var reason = EmitCell(argument, target, writer);
        if(reason is null)
        {
            return;
        }

        if(LendingConvention.AllowsPrivateCopy(declared, argument.Type) || LendingConvention.BorrowsGenericUnion(declared))
        {
            if(BodyEmitter.LendsAsyncField(argument))
            {
                Refuse(method, argument.Node,
                    "a field cannot supply its storage cell. Move the field value into an owning local, lend that local, then put the value back", diagnostics);
                writer.Append("default!");
                return;
            }

            if(later?.Any(BodyEmitter.ContainsAwait) == true && BodyEmitter.LendsAsyncSelection(argument))
            {
                BodyEmitter.RefuseSuspendedSelection(argument, diagnostics,
                    "Resolve the awaited argument first, then call this method in the selected branch with a standalone owning local");
                writer.Append("default!");
                return;
            }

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

    internal static LocalReferenceExpression? NamedLocal(Expression argument)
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
        Refuse(method.Name, at, reason, diagnostics);
    }

    internal static void Refuse(string member, SyntaxNode at, string reason, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, at, null, new NameValue(member), new EnumValue(reason));
    }
}