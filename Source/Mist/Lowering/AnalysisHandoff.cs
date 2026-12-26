using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Lowering;

public sealed class UnsupportedConstructException : NotSupportedException
{
    public UnsupportedConstructException()
    {
    }

    public UnsupportedConstructException(string message) : base(message)
    {
    }

    public UnsupportedConstructException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal sealed record BodyRequest(
    Method Method,
    Block Body,
    TypeSubstitution Closing,
    LifetimePlan Plan,
    CloneDerivation Clones,
    IMistType Truth,
    IMistType Integer,
    SlotRefinements Refinements,
    object? OwnedReceiver = null,
    TemporaryOwners? Temporaries = null,
    Func<IMistType, bool>? Droppable = null,
    IMistType? Unit = null,
    IMistType? Receiver = null,
    MemberTable? Writer = null,
    Func<ConcreteType, bool>? Synthesizes = null)
{
    public ValueClosings Values { get; init; } = new();

    public ReleaseDuties Duties { get; } = new(Method, Body, Closing, Plan, Clones, OwnedReceiver, Temporaries, Droppable, Synthesizes);
}

internal sealed class AnalysisHandoff(Model model, SlotRefinements refinements)
{
    public IEnumerable<Method> Overrides(ConcreteType type)
    {
        return NativeSlotFills.Of(type, model.TypeInterner).Select(fill => fill.Filler.Member).OfType<Method>();
    }

    public BodyRequest Request(Method method, TypeSubstitution closing)
    {
        var body = method.Body ?? throw new UnsupportedConstructException($"bodyless member {method.Name}");
        using var scope = FlowGraphs.Enter(model);
        var plan = LocalLifetimes.Plan(body, method, method.DeclaringType as ConcreteType);
        return new BodyRequest(method, body, closing, plan, model.Clones,
            Required(WellKnownTypes.Boolean), Required(WellKnownTypes.Int32), refinements, OwnedReceivers.Of(method)?.Owner,
            new TemporaryOwners(Bind(FreshReceivers.Within), Bind(LentValues.Within), Bind(LentValues.Initializing), Bind(LentValues.InitializerReceivers)),
            Scoped<IMistType>(DropSynthesis.Droppable), Required(WellKnownTypes.Void),
            Synthesizes: Scoped<ConcreteType>(Synthesizes));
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

    private IMistType Required(WellKnownType type)
    {
        return model.FindType(type.Namespace, type.Name) ?? throw new UnsupportedConstructException($"missing {type.Name}");
    }
}