using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

// The source part of a step input exists before closing. A spread can project to several BoundInputs or none.
internal readonly record struct ArgumentInput(
    Expression Source, int Index, Parameter? Formal, int Ordinal, bool? WrittenRef, int? PackSize)
{
    public ParameterModifier Modifier => Formal?.Modifier ?? default;

    public bool Writable => Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out;

    public bool PassesLocation => Formal is not null && LendingConvention.PassesLocation(Formal);

    public bool LendsStorage => Formal is not null && LendingConvention.LendsStorage(Formal, Source.Type);

    public bool LendsOriginal => Formal is not null && LendingConvention.LendsOriginalStorage(Formal, Source.Type);

    public bool Lends => Modifier.IsRef || Modifier.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed;

    public bool ReadsWholeCollection(IMistType unwrapped)
    {
        return PackSize == 1 && Formal?.Type is not ITupleType && ParamsCollection.IsHandedWhole(unwrapped);
    }

    public bool RetainsOrLeases => Modifier.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed or OwnershipKind.Frozen
        || Modifier is { IsReadonly: true, IsRef: true };

    public bool WritableReference => Modifier is { IsRef: true, IsReadonly: false };

    public bool Exposed => WrittenRef == true || PassesLocation;

    public bool SuppliesPlace => Modifier.Direction != ByRefDirection.None;

    public bool IsOutput => Modifier.Direction == ByRefDirection.Out;

    public bool MayWrite => Writable || LendsStorage;

    public static Parameter? SingleIndex(IndexExpression index)
    {
        return index.Indexer?.ParametersList is [var formal] ? formal : null;
    }

    public static Expression? Sibling(IReadOnlyList<Expression> arguments, Method method, Parameter parameter)
    {
        return parameter.Modifier.Direction == ByRefDirection.Out ? null : For(arguments, method, parameter);
    }

    public T? In<T>(IReadOnlyList<T>? slots) where T : class
    {
        return slots?.ElementAtOrDefault(Ordinal);
    }

    public static int Slot(IReadOnlyList<Parameter>? parameters, int count, int index)
    {
        return parameters is null ? index : ValuePack.SlotOf(parameters, count, index);
    }

    public static ArgumentInput At(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, int index,
        IReadOnlyList<bool>? markers = null)
    {
        var ordinal = Slot(parameters, arguments.Count, index);
        var formal = parameters?.ElementAtOrDefault(ordinal);
        return new ArgumentInput(arguments[index], index, formal, ordinal, markers?.Count > index ? markers[index] : null,
            formal?.IsFlattened == true ? arguments.Count - parameters!.Count + 1 : null);
    }

    public static IEnumerable<ArgumentInput> Bind(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<bool>? markers = null)
    {
        for(var index = 0; index < arguments.Count; index++)
        {
            yield return At(arguments, parameters, index, markers);
        }
    }

    public static IEnumerable<ArgumentInput> Of(object node)
    {
        return node switch
        {
            InvocationExpression call => Bind(call.Arguments, call.Parameters, call.WrittenRef),
            NewExpression creation => Bind(creation.Arguments, creation.Constructor?.ParametersList, creation.WrittenRef),
            Constructor chain => Bind(chain.ChainArgumentsList, chain.ChainedConstructor?.ParametersList, chain.ChainWrittenRef),
            _ => [],
        };
    }

    public static Expression? For(IReadOnlyList<Expression> arguments, Method method, Parameter parameter)
    {
        return Bind(arguments, method.ParametersList).FirstOrDefault(input => ReferenceEquals(input.Formal, parameter)).Source;
    }

    public BoundInput Project(int position, IMistType? target, int projection)
    {
        var mode = (Formal, target) switch
        {
            (_, null) => InputMode.Open,
            (null, _) => InputMode.Value,
            _ => Flow.FlowContent.Passing(Formal, target),
        };
        if(mode == InputMode.Value && WrittenRef == true)
        {
            mode = InputMode.Writable;
        }
        else if(mode == InputMode.Value && Source is CloneExpression)
        {
            mode = InputMode.Clone;
        }

        return new BoundInput(InputRole.Argument, Index, Source, Formal, Ordinal, PackSize is null ? null : position - Ordinal,
            target, WrittenRef, mode)
        { Projection = Source is SpreadExpression && target is not null ? projection : null };
    }
}