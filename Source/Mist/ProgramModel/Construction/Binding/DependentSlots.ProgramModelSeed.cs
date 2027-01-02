using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ISlotCandidate
{
}

internal interface ISlotFacts
{
    IEqualityComparer<ISlotCandidate> CandidateIdentity { get; }
    ITypeWalkAdapter Walk { get; }
    IMistType Top { get; }
    bool IsUnknownValue(IMistType subject);
    bool IsDependent(ITypeParameter slot);
    bool IsPack(ITypeParameter slot);
    IReadOnlyList<ITypeParameter>? SlotsOf(IMistType definition);
    IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Function(IReadOnlyList<IMistType> inputs, IMistType result, bool isPure);
}

internal interface ISlotArgument
{
    SyntaxNode Node { get; }
    IMistType Held { get; }
    IMistType? Contract(ITypeParameter slot);
    IReadOnlyList<IConstructedType>? PathTo(IMistType held, IMemberType ancestor);
    string Text(SyntaxNode node);
    ITrialCapture? Capture(TypeResult read, IMistType contract, ITypeParameter parameter, string writtenName);
}

internal sealed class SlotRefusal
{
    public ITypeParameter Parameter { get; }
    public IMistType Shown { get; }

    public SlotRefusal(ITypeParameter parameter, IMistType shown)
    {
        Parameter = parameter;
        Shown = shown;
    }
}

internal sealed class DependentSlots
{
    private readonly ISlotFacts facts;
    private readonly IReadOnlyList<SyntaxNode> written;
    private readonly Dictionary<ISlotCandidate, List<ITrialCapture>> captures;
    private readonly Dictionary<ISlotCandidate, SlotRefusal> refused;

    public DependentSlots(ISlotFacts facts, IReadOnlyList<SyntaxNode> written)
    {
        this.facts = facts;
        this.written = written;
        captures = new Dictionary<ISlotCandidate, List<ITrialCapture>>(facts.CandidateIdentity);
        refused = new Dictionary<ISlotCandidate, SlotRefusal>(facts.CandidateIdentity);
    }

    public ITrialCapture? Capture(ISlotCandidate candidate, ITypeParameter parameter, ISlotArgument argument, IConstructedType closing, int ordinal)
    {
        if(Readable(closing, ordinal) is ITypeParameter slot && argument.Contract(slot) is IMistType contract)
        {
            var read = new TypeResult(slot, Path(argument, closing));
            var name = $"{argument.Text(Spanning(argument))}.{slot.Name}";
            if(argument.Capture(read, contract, parameter, name) is ITrialCapture capture)
            {
                if(!captures.ContainsKey(candidate))
                {
                    captures[candidate] = new List<ITrialCapture>();
                }

                captures[candidate].Add(capture);
                return capture;
            }
        }

        return null;
    }

    public void Nested(ISlotCandidate candidate, ITypeParameter parameter, IMistType argument)
    {
        _ = refused.TryAdd(candidate, new SlotRefusal(parameter, SlotCarriers.Shown(argument, facts)));
    }

    public IReadOnlyList<ITrialCapture> CapturesOf(ISlotCandidate candidate)
    {
        if(captures.ContainsKey(candidate))
        {
            return captures[candidate];
        }

        return new List<ITrialCapture>();
    }

    public SlotRefusal? RefusedFor(ISlotCandidate candidate)
    {
        if(refused.ContainsKey(candidate))
        {
            return refused[candidate];
        }

        return null;
    }

    public SlotRefusal? Refuse(ISlotUse? selected, IReadOnlyList<ISlotCandidate> uninferred)
    {
        if(selected is ISlotUse use)
        {
            return SlotCarriers.FirstUncarried(use, false, facts);
        }

        if(uninferred.Count > 0)
        {
            return RefusedFor(uninferred[0]);
        }

        return null;
    }

    private ITypeParameter? Readable(IConstructedType closing, int ordinal)
    {
        if(facts.SlotsOf(closing.Definition) is IReadOnlyList<ITypeParameter> slots)
        {
            foreach(var slot in slots)
            {
                if(slot.Ordinal == ordinal)
                {
                    if(facts.IsDependent(slot) && ordinal < closing.TypeArguments.Count)
                    {
                        return slot;
                    }

                    return null;
                }
            }
        }

        return null;
    }

    private static IReadOnlyList<IConstructedType>? Path(ISlotArgument argument, IConstructedType closing)
    {
        var held = argument.Held;
        if(held is IConstructedType constructed)
        {
            held = constructed.Definition;
        }

        if(closing.Definition is IMemberType ancestor && !ReferenceEquals(held, ancestor))
        {
            return argument.PathTo(held, ancestor);
        }

        return null;
    }

    private SyntaxNode Spanning(ISlotArgument argument)
    {
        var node = argument.Node;
        for(var i = 0; i < written.Count; i++)
        {
            var candidate = written[i];
            if(candidate.Span.Start <= node.Span.Start && node.Span.End <= candidate.Span.End)
            {
                return candidate;
            }
        }

        return node;
    }
}