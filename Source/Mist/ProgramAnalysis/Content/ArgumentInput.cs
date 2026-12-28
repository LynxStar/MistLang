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

    public bool Writable => CanWrite(Modifier);

    public static bool CanWrite(ParameterModifier modifier)
    {
        return modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out;
    }

    public bool PassesLocation => Formal is not null && LendingConvention.PassesLocation(Formal);

    public bool LendsStorage => Formal is not null && LendingConvention.LendsStorage(Formal, Source.Type);

    public bool LendsOriginal => Formal is not null && LendingConvention.LendsOriginalStorage(Formal, Source.Type);

    public bool Lends => Modifier.IsRef || Modifier.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed;

    public bool ReadsWholeCollection(CallForm? form, IMistType unwrapped)
    {
        return PackSize == 1 && (form?.TakesCollectionWhole(Index) ?? (Formal?.Type is not ITupleType && ParamsCollection.IsHandedWhole(unwrapped)));
    }

    public bool RetainsOrLeases => Modifier.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed or OwnershipKind.Frozen
        || Modifier is { IsReadonly: true, IsRef: true };

    public bool WritableReference => Modifier is { IsRef: true, IsReadonly: false };

    public bool Exposed => WrittenRef == true || PassesLocation;

    public bool SuppliesPlace => Modifier.Direction != ByRefDirection.None;

    public bool IsOutput => Modifier.Direction == ByRefDirection.Out;

    public static IEnumerable<Expression> Outputs(object call)
    {
        return Of(call).Where(input => input.IsOutput).Select(input => input.Source);
    }

    public bool MayWrite => Writable || LendsStorage;

    public static Expression Location(Expression actual, Parameter? formal)
    {
        return formal is not null && SlotBorrowArguments.IsSlotBorrow(formal) ? SlotBorrowArguments.Location(actual) : actual;
    }

    public static int Collected(int parameters, int arguments)
    {
        return arguments - (parameters - 1);
    }

    public static Parameter? IndexParameter(Indexer indexer)
    {
        return indexer.ParametersList.FirstOrDefault();
    }

    public static (Parameter Start, Parameter Length)? SliceParameters(Method method)
    {
        return method.ParametersList is [var start, var length] ? (start, length) : null;
    }

    public static Parameter? SingleIndex(IndexExpression index)
    {
        return index.Arguments.Count == 1 && index.Indexer is { ParametersList.Count: 1 } accessor ? IndexParameter(accessor) : null;
    }

    public static Expression? Sibling(IReadOnlyList<Expression> arguments, Method method, Parameter parameter)
    {
        return parameter.Modifier.Direction == ByRefDirection.Out ? null : For(arguments, method, parameter);
    }

    public T? In<T>(IReadOnlyList<T>? slots) where T : class
    {
        return slots?.ElementAtOrDefault(Ordinal);
    }

    public Parameter? DeclaredBy(Method method)
    {
        var declared = (method.SourceDeclaration ?? method).ParametersList;
        return declared.ElementAtOrDefault(Math.Min(Ordinal, declared.Count - 1));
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
            formal?.IsFlattened == true ? Collected(parameters!.Count, arguments.Count) : null);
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
        return Bind(arguments, method.ParametersList).Where(input => ReferenceEquals(input.Formal, parameter)).Select(input => input.Source).FirstOrDefault();
    }

    public static Expression? For(InvocationExpression call, int ordinal)
    {
        return Of(call).Where(input => input.Ordinal == ordinal).Select(input => input.Source).FirstOrDefault();
    }

    public static IEnumerable<(T Parameter, Expression? Value)> Activation<T>(IEnumerable<T> parameters, Expression? site)
    {
        var inputs = site is IndexExpression index ? Bind(index.Arguments, index.Indexer?.ParametersList)
            : site is InvocationExpression call ? Of(call) : [];
        return Activation(parameters, inputs);
    }

    private static IEnumerable<(T Parameter, Expression? Value)> Activation<T>(IEnumerable<T> parameters, IEnumerable<ArgumentInput> inputs)
    {
        using var rows = inputs.GetEnumerator();
        foreach(var parameter in parameters)
        {
            yield return (parameter, rows.MoveNext() ? rows.Current.Source : null);
        }
    }

    public static IEnumerable<(T Parameter, Expression Value)> Supplied<T>(IEnumerable<T> parameters, IReadOnlyList<Expression> arguments)
    {
        foreach(var (parameter, value) in Activation(parameters, Bind(arguments, null)))
        {
            if(value is not null)
            {
                yield return (parameter, value);
            }
        }
    }
}