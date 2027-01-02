using System.Text;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ConstructorWitness(
    IMistType typeArgument, IReadOnlyList<IMistType> signature, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType> bounds,
    SyntaxNode node, IReadOnlyList<ITypeParameter> parameters)
{
    public IMistType TypeArgument { get; } = typeArgument;

    public IReadOnlyList<IMistType> Signature { get; } = signature;

    public IReadOnlyList<IMistType> Closed { get; } = closed;

    public IReadOnlyList<IMistType> Bounds { get; } = bounds;

    public SyntaxNode Node { get; } = node;

    public IReadOnlyList<ITypeParameter> Parameters { get; } = parameters;

    public string SignatureKey()
    {
        var text = new StringBuilder();
        Append(text, Signature);
        _ = text.Append('|');
        Append(text, Closed);
        return text.ToString();
    }

    private static void Append(StringBuilder text, IReadOnlyList<IMistType> types)
    {
        for(var i = 0; i < types.Count; i++)
        {
            if(i > 0)
            {
                _ = text.Append(',');
            }

            _ = text.Append(types[i].FullyQualifiedName);
        }
    }
}

internal sealed class ApplicationWitnesses(
    IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> arguments, IClosingSubstitution closing, SyntaxNode node,
    ISlotFilling? filling, IApplicationReading reading)
{
    private IReadOnlyList<IReadOnlyList<IMistType>>? signatures;
    private int position = -1;
    private int signature;

    public ConstructorWitness? Next()
    {
        while(true)
        {
            if(signatures is { } available && signature < available.Count)
            {
                return Witness(available[signature++]);
            }

            signatures = null;
            position++;
            if(position >= parameters.Count || position >= arguments.Count)
            {
                position = parameters.Count;
                return null;
            }

            var argument = arguments[position];
            if(argument is not ITypeParameter && !reading.IsError(argument))
            {
                signatures = Parameterized(parameters[position]);
                signature = 0;
            }
        }
    }

    public static IReadOnlyList<IReadOnlyList<IMistType>> Parameterized(ITypeParameter parameter)
    {
        var signatures = new List<IReadOnlyList<IMistType>>();
        foreach(var constraint in parameter.Constraints)
        {
            if(constraint is IConstructorConstraint { ParameterTypes.Count: > 0 } constructor)
            {
                signatures.Add(constructor.ParameterTypes);
            }
        }

        return signatures;
    }

    private ConstructorWitness Witness(IReadOnlyList<IMistType> written)
    {
        var closed = new List<IMistType>();
        foreach(var part in written)
        {
            closed.Add(Close(part));
        }

        var bounds = new List<IMistType>();
        foreach(var part in written)
        {
            bounds.Add(reading.Apply(closing, SlotResolution.Bound(part, reading.Slots) ?? part));
        }

        return new ConstructorWitness(arguments[position], written, closed, bounds, node, [parameters[position]]);
    }

    private IMistType Close(IMistType part)
    {
        var closed = reading.Apply(closing, part);
        return filling is not null && SlotResolution.IsApplied(part) ? reading.Applied(closed, filling.Closing, filling.Conformer) : closed;
    }
}

internal sealed class WitnessWalk
{
    private readonly SyntaxNode node;
    private readonly IApplicationReading reading;
    private readonly Stack<IMistType> pending = [];
    private ApplicationWitnesses? current;

    public WitnessWalk(IMistType subject, SyntaxNode node, IApplicationReading reading)
    {
        this.node = node;
        this.reading = reading;
        pending.Push(subject);
    }

    public ConstructorWitness? Next()
    {
        while(true)
        {
            if(current is not null)
            {
                if(current.Next() is { } witness)
                {
                    return witness;
                }

                current = null;
            }

            if(pending.Count == 0)
            {
                return null;
            }

            Visit(pending.Pop());
        }
    }

    private void Visit(IMistType subject)
    {
        if(subject is IConstructedType constructed)
        {
            if(reading.ParametersOf(constructed.Definition) is { } parameters)
            {
                if(constructed.Enclosing is { } enclosing)
                {
                    pending.Push(enclosing);
                }

                Await(constructed.TypeArguments);
                current = new ApplicationWitnesses(parameters, constructed.TypeArguments, reading.ForReceiver(constructed), node, null, reading);
            }
        }
        else if(subject is ITupleType tuple)
        {
            Await(tuple.ElementTypes);
        }
        else if(subject is IUnionType union)
        {
            Await(union.Constituents);
        }
        else if(subject is IFunctionType function)
        {
            pending.Push(function.ReturnType);
            Await(function.ParameterTypes);
        }
        else if(subject is IRefinedType refined)
        {
            pending.Push(refined.BaseType);
        }
    }

    private void Await(IReadOnlyList<IMistType> parts)
    {
        for(var i = parts.Count - 1; i >= 0; i--)
        {
            pending.Push(parts[i]);
        }
    }
}

internal sealed class WitnessGroup(ConstructorWitness first, string signatureKey)
{
    private readonly List<ITypeParameter> parameters = [];

    public string SignatureKey { get; } = signatureKey;

    public ConstructorWitness First => first;

    public IReadOnlyList<ITypeParameter> Parameters => parameters;

    public void Join(IReadOnlyList<ITypeParameter> joined)
    {
        parameters.AddRange(joined);
    }

    public void Merge(IReadOnlyList<ITypeParameter> merged)
    {
        foreach(var parameter in merged)
        {
            if(!parameters.Contains(parameter))
            {
                parameters.Add(parameter);
            }
        }
    }

    public ConstructorWitness Witness()
    {
        return new ConstructorWitness(first.TypeArgument, first.Signature, first.Closed, first.Bounds, first.Node, parameters);
    }
}

internal sealed class WitnessTable
{
    private readonly Dictionary<(IMistType, string), WitnessGroup> byKey = [];
    private readonly List<WitnessGroup> groups = [];

    public void Record(ConstructorWitness witness)
    {
        GroupOf(witness, witness.SignatureKey()).Merge(witness.Parameters);
    }

    public void Join(ConstructorWitness witness)
    {
        GroupOf(witness, witness.SignatureKey()).Join(witness.Parameters);
    }

    public void Absorb(WitnessTable attempted)
    {
        foreach(var group in attempted.groups)
        {
            GroupOf(group.First, group.SignatureKey).Merge(group.Parameters);
        }
    }

    public IReadOnlyList<ConstructorWitness> Witnesses()
    {
        var witnesses = new List<ConstructorWitness>();
        foreach(var group in groups)
        {
            witnesses.Add(group.Witness());
        }

        return witnesses;
    }

    private WitnessGroup GroupOf(ConstructorWitness witness, string signatureKey)
    {
        var key = (witness.TypeArgument, signatureKey);
        if(!byKey.TryGetValue(key, out var group))
        {
            group = new WitnessGroup(witness, signatureKey);
            byKey.Add(key, group);
            groups.Add(group);
        }

        return group;
    }
}