using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What only a root makes (ownership-v3 design, "A member has one or more roots"). An initializer's value is a
/// Move into its field, judged against the field's declared type and never as a Replace: the first assignment
/// of a field ends no value, and the check gives the field no state (Requirement 21.1). A chain argument's
/// value belongs to the chain call, which stands at no node of the model, so the argument's root ends
/// everything under it but that value, and <see cref="Chained"/> ends it once the call has returned.
/// </summary>
internal static partial class UsesTable
{
    internal static ImmutableArray<Call> Chained(Constructor constructor, BodyView view)
    {
        return Marked(Chaining(constructor, view), view);
    }

    private static ImmutableArray<Call> Chaining(Constructor constructor, BodyView view)
    {
        var values = constructor.ChainArgumentsList;
        ImmutableArray<Call> ended =
        [
            .. values.AsEnumerable().Reverse().Select(value => (Value: value, Stands: Operand(value, view)))
                .Where(passed => passed.Stands.As is StandsAs.Temporary or StandsAs.Places)
                .SelectMany(passed => passed.Stands.Places.Where(place => !place.IsField && !IsHeldByAName(place))
                    .Select(place => Ending(place, Yields(place.Root) ?? passed.Value.Type, place.Root, view))),
        ];

        if(constructor.ChainedConstructor is not { } chained || view.Body is not { } at)
        {
            return ended;
        }

        var declared = chained.ParametersList;
        var parameters = constructor.ChainParameterTypes is { } closed && closed.Count == declared.Count
            ? [.. declared.Select((parameter, index) => new Parameter(parameter.Name, closed[index], parameter.Modifier) { IsFlattened = parameter.IsFlattened })]
            : declared;

        var arguments = Arguments(values, parameters, constructor.ChainWrittenRef, declared: declared, form: constructor.ChainForm);
        return [.. CallOf(chained, ClosedByChain(view.Signatures.Of(chained), Deriving(constructor)), null, arguments, at, view), .. ended];
    }

    private static ImmutableArray<Call> Rooted(Expression full, BodyView view)
    {
        var (stored, destination) = view.Initializes switch
        {
            Field field => (view.StoredType ?? field.Type, $"in '{field.Name}'"),
            Property property => (property.Type, $"in '{property.Name}'"),
            _ => (null, ""),
        };

        if(stored is null)
        {
            return Finished(full, view, taken: ResultIsUsed(full, view) ? Operand(full, view).Places : default);
        }

        var value = Operand(full, view);

        return
        [
            .. Shares(value, full, stored, view)
                ? [RefusedAt(Sharing(full, view.Initializes, stored, view))]
                : Running([value], new Call { Uses = MoveTo(value, full, view, "store", destination) }),
            .. Finished(full, view),
        ];
    }
}