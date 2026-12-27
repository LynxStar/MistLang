using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ProgramFacts(Model model, FlowGraphs flowGraphs, SlotRefinements refinements)
{
    // Queries made while lowering the finished facts have no inferred ownership scope.
    private readonly FlowGraphs declarations = new();

    public static (string Start, string End) FullMatch => (LiteralBinder.Quoted(RegexSyntax.Start), LiteralBinder.Quoted(RegexSyntax.End));

    public RefRebindStatement? EscapingRebind()
    {
        return SourceBodies.Of(model).Select(body => RefLocalScopes.EscapingRebind(body.Root, flowGraphs)).FirstOrDefault(rebind => rebind is not null);
    }

    public IEnumerable<(object Filler, object Slot)> Overrides(ConcreteType type)
    {
        return NativeSlotFills.Of(type, model.TypeInterner).Select(fill => (fill.Filler.Member, fill.Slot.Member));
    }

    public (BodyContent Content, ReleaseDuties Duties) Read(Method method, Block body, TypeSubstitution closing, object? owner, IReadOnlyList<int>? retained = null)
    {
        var sources = new LoanSources(
            expression => FreshReceivers.Within(flowGraphs, expression).ToArray(),
            expression => LentValues.Within(flowGraphs, expression).ToArray(),
            expression => LentValues.Initializing(flowGraphs, expression).ToArray(),
            expression => LentValues.InitializerReceivers(flowGraphs, expression).ToArray());
        var content = new FlowContent(flowGraphs.Clones, flowGraphs.GraphOf(body), closing, slotClones: CloneDerivation.Empty)
        {
            Arithmetic = model.FindType("Standard", "ResultArithmetic") as MemberType,
        };
        var plan = LocalLifetimes.Plan(flowGraphs, body, method, method.DeclaringType as ConcreteType, exits: new LifetimeExits());
        if(method is MemberBody { SetterFor: Property property, SetterValue: { } value })
        {
            SetterStorage(plan, body, property, value, method.ParametersList[^1], closing);
        }

        var duties = new ReleaseDuties(declarations, method, body, closing, plan, model.Clones, owner, sources,
            type => DropSynthesis.Droppable(flowGraphs.Clones, type), flowGraphs.SynthesizesDrop, content, retained);
        return (new BodyContent(content, flowGraphs.Compounds, refinements), duties);
    }

    internal static void SetterStorage(LifetimePlan plan, Block body, Property property, LocalVariable value, Parameter parameter, TypeSubstitution closing)
    {
        if(!ValueEndings.OwesRelease(closing.Apply(property.Type, null)))
        {
            return;
        }

        foreach(var assignment in BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>())
        {
            if(assignment.Target is not BackingFieldReferenceExpression backing || backing.Property != property || assignment.IsCoalescing)
            {
                continue;
            }

            plan.Replace(assignment, null, Holding.Owned);
            plan.RecordConstruction(assignment, ConstructionFact.Constructed);
            if(assignment.Value is LocalReferenceExpression local && local.Local == value)
            {
                plan.Cover(parameter);
                plan.Follow(parameter);
                plan.Owe(parameter);
                plan.Mark(local, parameter, owned: false);
            }
        }
    }

    public static bool SameContext(IMistType left, IMistType right)
    {
        return ContextKeys.Same(left, right);
    }

    public static IFunctionType? Function(IMistType type)
    {
        return DelegateShape.UsesReferences(type) ? null : DelegateShape.Of(type);
    }

    public static IMistType StorageType(IMistType owner, object member)
    {
        var type = member is Field field ? field.Type : ((Property)member).Type;
        return TypeSubstitution.ForReceiver(TypeClasses.Unaliased(owner) as ConstructedType).Apply(type, interner: null);
    }

    public static Parameter? ImplicitReceiver(Method method)
    {
        return CloneConversions.Receiver(method);
    }

    public static Field? Backing(IMistType type)
    {
        return CloneConversions.Backing(type);
    }

    public static MethodKey? Wrap(IMistType result)
    {
        return CloneConversions.Wrap(result) is { } wrap ? new MethodKey(wrap, result, []) : null;
    }

    public static MethodKey? ToSource(IMistType from, IMistType to)
    {
        return CloneConversions.ToSource(from, to) is { } copy ? new MethodKey(copy, from, []) : null;
    }

    public static bool Shares(IMistType type, CloneDerivation clones)
    {
        return CloneConversions.Shares(type, clones);
    }

    public static MethodKey CopyMember(IMistType type)
    {
        return PurityJudge.CloneOf(type) is { } copy ? Resolve(new MethodKey(copy, TypeClasses.Unaliased(type), []), null)
            : throw new UnsupportedConstructException("clone: field without a selected copy");
    }

    public static bool NeedsDispatch(IMistType type, CloneDerivation clones)
    {
        return CloneConversions.NeedsDispatch(type, clones);
    }

    public static IReadOnlyList<(object From, object To, IMistType Type, IMistType Destination)> CopyFields(IMistType from, IMistType to)
    {
        return CloneConversions.Fields(from, to) ?? throw new UnsupportedConstructException("conversion: storage copy without matching fields");
    }

    public static TypeParameter? ExtensionSlot(Method method, TypeParameter parameter)
    {
        return ExtensionReceivers.Slot(method, parameter);
    }

    public static LocalVariable? ExtensionReceiver(Method method)
    {
        return ExtensionReceivers.Input(method);
    }

    public object? Receiver(Method method)
    {
        return OwnedReceivers.Of(declarations, method)?.Owner;
    }

    public static (bool Supported, Method? Method) Entry(MistAssembly project)
    {
        return EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => (true, project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class)),
            EntryPointSelection.TopLevelStatements top => (true, project.CompilationUnits.Single(unit => unit.SourcePath == top.File).TopLevelMethod),
            EntryPointSelection.None => (true, null),
            _ => (false, null),
        };
    }

    public static IEnumerable<object> Children(object node)
    {
        return BodyWalker.ChildrenOf(node);
    }

    public static int StatementCount(Block bound)
    {
        return BodyWalker.DescendantsAndSelf(bound).Count(node => node is Statement and not Block);
    }

    public static SubstructuralDiscipline Discipline(IMistType type)
    {
        return OwnedTypes.DisciplineOf(type);
    }

    public static bool OwnedValue(IMistType type, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(type, clones);
    }

    public static MemberTable? Writer(MemberTable? table, Method method)
    {
        return table is null ? null : InheritedMembers.Writer(table, method);
    }

    public static (int Position, int Width)? TuplePack(MethodKey key)
    {
        return ValuePack.FlattenedSlot(key.Declaration.ParametersList) is { } index && key.Close().Parameters[index] is ITupleType tuple
            ? (index, tuple.ElementTypes.Count) : null;
    }

    public static Accessibility DeclaredAccess(DeclaredType type)
    {
        return ProgramAnalysis.Declarations.ModifiersOf(type)?.Accessibility ?? Accessibility.Public;
    }

    public Func<Method, bool> ReadonlyReceivers()
    {
        var inference = new ReadonlyInference(flowGraphs);
        return method => method switch
        {
            MemberBody { Origin: Property property } => inference.IsReadonlyGetter(property),
            MemberBody { Origin: Indexer indexer } => inference.IsReadonlyGetter(indexer),
            MemberBody => false,
            _ => inference.IsReadonly(method),
        };
    }

    public static Accessibility TypeAccess(IMistType type)
    {
        return ProgramAnalysis.Declarations.Effective(type) == Accessibility.Public ? Accessibility.Public : Accessibility.Internal;
    }

    public static IMistType? DeclaringReceiver(IMistType receiver, MemberType? declaring)
    {
        return declaring is AbstractType contract && TypeClasses.Declaration(receiver) is AbstractType
            ? MemberInheritance.ContractOf(receiver, contract, null)
            : MemberInheritance.DeclaringReceiver(TypeClasses.Unaliased(receiver), declaring);
    }

    public static IMistType? StaticReceiver(IMistType receiver, MemberType declaring)
    {
        return MemberInheritance.StaticReceiver(TypeClasses.Unaliased(receiver), declaring);
    }

    public static IMistType? SelectedClosing(AbstractType contract, InvocationExpression invocation, Method callee, MemberRun plan, TypeSubstitution caller)
    {
        return MemberInheritance.SelectedClosing(contract, invocation.DefaultClosing, callee, plan.Closing, caller);
    }

    public static object? Constant(Expression expression)
    {
        return expression is LiteralExpression { Value: string text } ? text : ProgramModel.DefaultConstant.Evaluate(expression);
    }

    public static object Accessor(object member, Expression? receiver, IMistType owner)
    {
        return receiver is { Type: TypeParameter } && TypeClasses.Declaration(owner) is ConcreteType
            ? MemberInheritance.Accessor(CloneDerivation.Empty, owner, member) ?? throw new UnsupportedConstructException($"unresolved constraint accessor on {owner.Name}")
            : member;
    }

    public static DefaultValue? ImplicitDefault(MemberRun plan, IMistType type)
    {
        return DefaultValues.Implicit(plan, TypeClasses.Unaliased(type));
    }

    public static DefaultValue Default(IMistType type, bool stamp = false)
    {
        return DefaultValues.Of(TypeClasses.Unaliased(type), stamp);
    }

    public static IMistType ContractResult(Method method)
    {
        return method.ReturnType is TypeSlot slot && method.DeclaringType is { } owner && TypeClasses.NativeContract(owner)
            ? TypeSlots.BoundConstraint(slot)?.ConstraintType ?? method.ReturnType : method.ReturnType;
    }

    public static MethodKey Invocation(MethodKey selected, MemberRun plan, MemberTable? writer)
    {
        if(selected.Declaration.DeclaringType is AbstractType && plan.ReceiverExpression is { Type: TypeParameter }
            && TypeClasses.Declaration(selected.Owner) is ConcreteType)
        {
            var implementation = plan.Implementation
                ?? throw new UnsupportedConstructException($"unresolved constraint member {selected.Declaration.Name}");
            selected = selected with { Declaration = implementation };
        }

        return Resolve(selected, writer);
    }

    public static MethodKey Resolve(MethodKey selected, MemberTable? writer, TypeSubstitution? context = null)
    {
        var contract = selected.Declaration.DeclaringType as AbstractType;
        var closing = contract is null ? null : MemberInheritance.ContractOf(selected.Owner, contract, selected.Contract ?? context?.EnclosingInstantiation(contract, null));
        if(closing is not null && TypeClasses.NativeContract(closing))
        {
            return selected with { Owner = closing, Contract = null };
        }

        if(writer is null && closing is not null && TypeClasses.Declaration(selected.Owner) is ConcreteType)
        {
            var origin = selected.Declaration is MemberBody body ? body.SetterFor ?? body.Origin : selected.Declaration;
            if(QualifiedAnswers.At(CloneDerivation.Empty, selected.Owner, closing, origin) is { Qualified: true } answer)
            {
                var target = answer.Member is Method implementation ? new MethodKey(implementation, selected.Owner, selected.Arguments)
                    : selected.Declaration is MemberBody { SetterFor: not null }
                        ? MemberBody.Setter(answer.Member, selected.Owner, selected.Declaration.ReturnType)
                        : MemberBody.Getter((Property)answer.Member, selected.Owner);
                return Resolve(target with { Retained = selected.Retained }, null);
            }
        }

        Method? binding()
        {
            var slot = new MethodKey(selected.Declaration, closing ?? contract!, []);
            return writer!.Bindings.FirstOrDefault(item => item.Slot == slot)?.Target.Declaration;
        }

        var (method, owner) = FlowContent.Select(selected.Declaration, selected.Owner, writer is null ? null : binding)
            ?? throw new UnsupportedConstructException($"unresolved slot {selected.Declaration.Name}");
        if(method.DeclaringType is ClassType)
        {
            owner = DeclaringReceiver(owner, method.DeclaringType) ?? owner;
        }
        else if(method.DeclaringType is AbstractType && TypeClasses.Declaration(owner) is AbstractType)
        {
            owner = closing ?? owner;
        }

        return selected with
        {
            Declaration = method,
            Owner = owner,
            Contract = method.DeclaringType is AbstractType && TypeClasses.Declaration(owner) is ConcreteType ? closing as ConstructedType : null,
        };
    }

    public static ArgumentPassing Transport(InputMode mode)
    {
        return mode switch
        {
            InputMode.Readonly => ArgumentPassing.ReadonlyReference,
            InputMode.Output => ArgumentPassing.Output,
            InputMode.Writable or InputMode.Lent => ArgumentPassing.Reference,
            _ => ArgumentPassing.Value,
        };
    }

    public static ArgumentPassing Written(Parameter parameter)
    {
        return Transport(FlowContent.Declared(parameter));
    }

    public static IReadOnlyList<IMistType> LentParts(Parameter? parameter, IMistType type)
    {
        return FlowContent.LentParts(parameter, TypeClasses.Unaliased(type));
    }

    public static ArgumentPassing Passing(Parameter parameter, IMistType closed)
    {
        return Transport(FlowContent.Passing(parameter, closed));
    }

    public static ArgumentPassing ReceiverPassing(IMistType type)
    {
        return FlowContent.ReceiverByValue(type) ? ArgumentPassing.Value : ArgumentPassing.Reference;
    }

    public static ReadAnswer Read(Operand operand)
    {
        return LoweredReads.Of(operand);
    }

    public static ReadAnswer Read(LoweredLocal local)
    {
        return LoweredReads.Of(local);
    }

    public static Operand Settle(Operand operand, Func<LocalValue, Operand> copy)
    {
        return LoweredReads.Settle(operand, copy);
    }

    public IWaitFacts Waits(ClosedProgram program)
    {
        return new WaitFacts(flowGraphs, program);
    }

    public static object DeclarationOf(PropertySubpattern sub)
    {
        return FlowContent.DeclarationOf(sub);
    }

    public static bool NamesType(Expression expression)
    {
        return RuntimeValues.NamesType(expression);
    }

    public ValueClosings Closings()
    {
        var declarations = model.Clones.Concretes;
        var contracts = declarations.SelectMany(MemberInheritance.Contracts).OfType<ConstructedType>()
            .Where(type => type.Definition is AbstractType).ToLookup(type => type.Definition);
        var shared = RuntimeValues.ForwardedContracts(declarations).ToHashSet();
        var owners = declarations.Where(owner => MemberInheritance.Contracts(owner).Any(type =>
            TypeClasses.Declaration(type) is AbstractType contract && shared.Contains(contract)));
        ConstructedType? resolve(ConstructedType target)
        {
            return RuntimeValues.FixedContract(target, contracts[target.Definition], refinements);
        }

        return new ValueClosings([.. shared, .. owners], resolve, captured => RuntimeValues.FixedArgument(captured, resolve));
    }

    public static int? OperatorCarrier(MethodKey method, TypeParameter slot)
    {
        return RuntimeValues.OperatorCarrier(method.Declaration, method.Owner, slot);
    }

    public static IMistType CallArgument(Method method, IReadOnlyList<IMistType> written, TypeParameter slot)
    {
        return RuntimeValues.CallArgument(method, written, slot);
    }

    public static IMistType? ClosingArgument(IMistType? written, TypeParameter slot)
    {
        return RuntimeValues.ClosingArgument(written, slot);
    }

    public static IMistType? RuntimeDomain(IMistType type, TypeParameter? slot = null)
    {
        return RuntimeValues.RuntimeDomain(type, slot);
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return RuntimeValues.Parameters(method, closing);
    }

    public static IEnumerable<TypeParameter> ValueParameters(Method method, TypeSubstitution closing)
    {
        return UniqueSlots(Parameters(method, closing).Concat(RuntimeValues.OwnerParameters(method, closing)));
    }

    private static IEnumerable<TypeParameter> UniqueSlots(IEnumerable<TypeParameter> slots)
    {
        var seen = new HashSet<TypeParameter>();
        foreach(var slot in slots)
        {
            if(!seen.Add(slot))
            {
                throw new UnsupportedConstructException("multiple independent witnesses for one dependent slot");
            }

            yield return slot;
        }
    }

    public static Constructor ImplicitBase(ClassType owner, ValueClosings values)
    {
        return ImplicitChains.Of(owner) switch
        {
            Constructor { ParametersList.Count: 0 } called => called,
            ConcreteType parent => values.Implicit(parent),
            _ => throw new UnsupportedConstructException("implicit delegation with dependent arguments"),
        };
    }

    public static IMistType Argument(ConcreteType owner, TypeParameter slot)
    {
        return RuntimeValues.Argument(owner, slot);
    }

    public static IMistType Domain(TypeParameter slot)
    {
        return RuntimeValues.Domain(slot) ?? throw new UnsupportedConstructException($"value domain of {slot.Name}");
    }

    public static IEnumerable<TypeParameter> StoredSlots(MemberType declaration, ConstructedType construction)
    {
        return UniqueSlots(RuntimeValues.StoredSlots(declaration, construction));
    }

    public static bool OwesRelease(IMistType type)
    {
        return ValueEndings.OwesRelease(type);
    }

    public static bool IsOwned(IMistType type, CloneDerivation clones)
    {
        return ValueEndings.IsOwned(type, clones);
    }

    public static List<LoweredLocal> Captured(LoweredBlock block, IReadOnlyList<LoweredLocal> parameters)
    {
        return StepEffects.Captured(block, parameters);
    }

    public static bool MayThrow(Operation operation)
    {
        return StepEffects.MayThrow(operation);
    }

    public static bool MayThrow(Store store)
    {
        return StepEffects.MayThrow(store);
    }

    public static bool Stored(object member)
    {
        return FlowContent.Stored(member);
    }

    public static IEnumerable<Property> BackingSlots(ConcreteType type)
    {
        return FlowContent.BackingSlots(type);
    }

    public static bool AnonymousEquality(BinaryExpression comparison)
    {
        return ElementComparisons.IsAnonymous(comparison);
    }

    public static bool RuntimeMember(IMistType subject, PropertySubpattern sub)
    {
        return FlowContent.RuntimeMember(subject, sub);
    }

    public static bool Runs(Property property)
    {
        return FlowContent.HasGetter(property);
    }

    public static ConstructedType? BoxedClosing(IMistType subject, IMistType target)
    {
        return RuntimeValues.BoxedClosing(subject, target);
    }

    public static bool CanHold(IMistType candidate, IMistType target)
    {
        return RuntimeValues.CanHold(candidate, target);
    }

    public static (bool Length, LiftedType? Literal) Carrier(IMistType owner, TypeParameter slot)
    {
        return RuntimeValues.Carrier(owner, slot);
    }

    public static TypeParameter? CarrierSlot(SlotCapture capture)
    {
        return FlowContent.CarrierSlot(capture);
    }
}