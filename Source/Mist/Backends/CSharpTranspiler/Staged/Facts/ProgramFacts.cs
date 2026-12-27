using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ProgramFacts(Model model)
{
    public IEnumerable<Method> Overrides(ConcreteType type)
    {
        return NativeSlotFills.Of(type, model.TypeInterner).Select(fill => fill.Filler.Member).OfType<Method>();
    }

    public IReleaseDuties Duties(Method method, Block body, TypeSubstitution closing, object? owner, TemporaryOwners temporaries)
    {
        using var scope = FlowGraphs.Enter(model);
        var plan = LocalLifetimes.Plan(body, method, method.DeclaringType as ConcreteType);
        return new ReleaseDuties(method, body, closing, plan, model.Clones, owner, temporaries,
            Scoped<IMistType>(DropSynthesis.Droppable), Scoped<ConcreteType>(Synthesizes));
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
        return Dispatch.Resolve(selected, writer);
    }

    public static ArgumentPassing Written(Parameter parameter)
    {
        return Passings.Written(parameter);
    }

    public static ArgumentPassing Passing(Parameter parameter, IMistType closed)
    {
        return Passings.Of(parameter, closed);
    }

    public static ArgumentPassing Passed(Parameter parameter, Operand operand)
    {
        return Passings.Passed(parameter, operand);
    }

    public static ArgumentPassing ReceiverPassing(TypeClass kind)
    {
        return Passings.Receiver(kind);
    }

    public static ReadAnswer Read(Operand operand)
    {
        return Reads.Of(operand);
    }

    public static ReadAnswer Read(LoweredLocal local)
    {
        return Reads.Of(local);
    }

    public static Operand Settle(Operand operand, Func<LocalValue, Operand> copy)
    {
        return Reads.Settle(operand, copy);
    }

    public static IWaitFacts Waits(ClosedProgram program)
    {
        return WaitGraph.Of(program);
    }
}