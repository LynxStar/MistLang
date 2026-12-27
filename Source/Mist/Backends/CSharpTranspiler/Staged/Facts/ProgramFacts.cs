using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ProgramFacts(Model model)
{
    public IEnumerable<Method> Overrides(ConcreteType type)
    {
        return NativeSlotFills.Of(type, model.TypeInterner).Select(fill => fill.Filler.Member).OfType<Method>();
    }

    public IReleaseDuties Duties(Method method, Block body, TypeSubstitution closing, object? owner, TemporaryOwners temporaries, BodyContent content)
    {
        using var scope = FlowGraphs.Enter(model);
        var plan = LocalLifetimes.Plan(body, method, method.DeclaringType as ConcreteType, exits: new LifetimeExits());
        return new ReleaseDuties(method, body, closing, plan, model.Clones, owner, temporaries,
            Scoped<IMistType>(DropSynthesis.Droppable), Scoped<ConcreteType>(Synthesizes), content);
    }

    public static object? Receiver(Method method)
    {
        return OwnedReceivers.Of(method)?.Owner;
    }

    public TemporaryOwners Temporaries()
    {
        return new TemporaryOwners(Bind(FreshReceivers.Within), Bind(LentValues.Within), Bind(LentValues.Initializing), Bind(LentValues.InitializerReceivers));
    }

    public static (bool Supported, Method? Method) Entry(MistAssembly project)
    {
        return EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => (true, project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class)),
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

    private static bool Synthesizes(ConcreteType type)
    {
        return FlowGraphs.Shared.SynthesizesDrop(type);
    }

    private Func<T, bool> Scoped<T>(Func<T, bool> query)
    {
        return subject =>
        {
            using var scope = FlowGraphs.Enter(model);
            return query(subject);
        };
    }

    private Func<Expression, IEnumerable<Expression>> Bind(Func<Expression, IEnumerable<Expression>> query)
    {
        return expression =>
        {
            using var scope = FlowGraphs.Enter(model);
            return query(expression).ToArray();
        };
    }

    public static IEnumerable<MethodKey> InheritedMethods(MemberTable? parent, IMistType owner)
    {
        return InheritedMembers.InheritedMethods(parent, owner);
    }

    public static ImmutableArray<SlotBinding> Bindings(MemberTable? parent, IMistType owner, IEnumerable<SlotBinding> answers)
    {
        return InheritedMembers.Bindings(parent, owner, answers);
    }

    public static IEnumerable<SlotBinding> Answers(IMistType owner, MemberTable? parent, StagedCensus? census)
    {
        return InheritedMembers.Answers(owner, parent, census);
    }

    public static MemberTable? Writer(MemberTable? table, Method method)
    {
        return table is null ? null : InheritedMembers.Writer(table, method);
    }

    public static MethodKey Resolve(MethodKey selected, MemberTable? writer)
    {
        Method? binding()
        {
            var slot = selected with { Owner = selected.Declaration.DeclaringType! };
            return writer!.Bindings.FirstOrDefault(item => item.Slot == slot)?.Target.Declaration;
        }

        var (method, owner) = FlowContent.Select(selected.Declaration, selected.Owner, writer is null ? null : binding)
            ?? throw new UnsupportedConstructException($"unresolved slot {selected.Declaration.Name}");
        return new MethodKey(method, owner, selected.Arguments);
    }

    public BodyContent Content(Block body, TypeSubstitution closing)
    {
        using var scope = FlowGraphs.Enter(model);
        return new BodyContent(new FlowContent(FlowGraphs.Shared.GraphOf(body), closing));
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
        using var scope = FlowGraphs.Enter(model);
        return new WaitFacts(program);
    }

    public static object DeclarationOf(PropertySubpattern sub)
    {
        return FlowContent.DeclarationOf(sub);
    }

    public static IMistType? RuntimeDomain(IMistType type, TypeParameter? slot = null)
    {
        return RuntimeValues.RuntimeDomain(type, slot);
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return RuntimeValues.Parameters(method, closing);
    }

    public static IMistType Domain(TypeParameter slot)
    {
        return RuntimeValues.Domain(slot) ?? throw new UnsupportedConstructException($"value domain of {slot.Name}");
    }

    public static IEnumerable<TypeParameter> StoredSlots(ConcreteType declaration, ConstructedType construction)
    {
        return RuntimeValues.StoredSlots(declaration, construction);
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

    public static bool Runs(Property property)
    {
        return FlowContent.HasGetter(property);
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