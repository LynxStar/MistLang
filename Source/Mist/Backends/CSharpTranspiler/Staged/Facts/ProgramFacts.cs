using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
        var plan = LocalLifetimes.Plan(body, method, method.DeclaringType as ConcreteType);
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
        return Dispatch.InheritedMethods(parent, owner);
    }

    public static ImmutableArray<SlotBinding> Bindings(MemberTable? parent, IMistType owner, IEnumerable<SlotBinding> answers)
    {
        return Dispatch.Bindings(parent, owner, answers);
    }

    public static IEnumerable<SlotBinding> Answers(IMistType owner, ConcreteType declaration, MemberTable? parent, StagedCensus? census)
    {
        return Dispatch.Answers(owner, declaration, parent, census);
    }

    public static MemberTable? Writer(MemberTable? table, Method method)
    {
        return table is null ? null : Dispatch.Writer(table, method);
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
        return Transport(BoundInput.Declared(parameter));
    }

    public static ArgumentPassing Passing(Parameter parameter, IMistType closed)
    {
        return Transport(BoundInput.Passing(parameter, closed));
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

    public static IWaitFacts Waits(ClosedProgram program)
    {
        return WaitGraph.Of(program);
    }

    public static object DeclarationOf(PropertySubpattern sub)
    {
        return FlowContent.DeclarationOf(sub);
    }

    public static IMistType? RuntimeDomain(IMistType type)
    {
        return RuntimeValues.RuntimeDomain(type);
    }

    public static bool NeedsDomain(IMistType argument, TypeParameter? slot)
    {
        return RuntimeValues.NeedsDomain(argument, slot);
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return RuntimeValues.Parameters(method, closing);
    }

    public static IMistType Domain(TypeParameter slot)
    {
        return RuntimeValues.Domain(slot);
    }

    public static IEnumerable<TypeParameter> StoredSlots(ConcreteType declaration, ConstructedType construction)
    {
        return RuntimeValues.StoredSlots(declaration, construction);
    }

    public static bool Releases(IMistType type)
    {
        return Endings.Releases(type);
    }

    public static bool OwesRelease(IMistType type)
    {
        return Endings.OwesRelease(type);
    }

    public static bool IsRelevant(IMistType type)
    {
        return Endings.IsRelevant(type);
    }

    public static bool Recurs(IMistType type)
    {
        return Endings.Recurs(type);
    }

    public static Method? DropOf(IMistType type)
    {
        return FlowContent.DropOf(TypeClasses.Unaliased(type));
    }

    public static bool IsOwned(IMistType type, CloneDerivation clones)
    {
        return Endings.IsOwned(type, clones);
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

    public static List<(ConvertKind Kind, IMistType To)>? Route(CloneDerivation clones, IMistType from, IMistType to)
    {
        return new Conversions(clones).Route(from, to);
    }

    public static ConvertKind? Conversion(CloneDerivation clones, IMistType from, IMistType to)
    {
        return new Conversions(clones).Conversion(from, to);
    }

    public static (IEnumerable<Expression> Scope, IEnumerable<Expression> Expression) Loans(
        TemporaryOwners owners, Expression root, bool repeated, bool initializer)
    {
        return LoanScopes.Of(owners, root, repeated, initializer);
    }

    public static bool IsLength(IMistType owner, TypeParameter slot)
    {
        return RuntimeValues.IsLength(owner, slot);
    }

    public static LiftedType? Literal(IMistType owner, TypeParameter slot)
    {
        return RuntimeValues.Literal(owner, slot);
    }

    public static bool? KnownTest(CloneDerivation clones, IMistType source, IMistType target, bool varies)
    {
        return new Conversions(clones).KnownTest(source, target, varies);
    }
}