using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// How a call's arguments meet one candidate's substituted parameters where more than one way is
/// possible. A homogeneous <c>params</c> collection takes them in its NORMAL form, one argument that
/// already is the collection, or EXPANDED, each argument an element; and native defaults fill trailing
/// parameters the call leaves out.
/// <para>
/// <see cref="Prefer"/> orders two candidates whose parameter types the arguments cannot separate by
/// the rules C# applies to the emitted call, so the overload bound is the one that runs. Negative
/// means the left candidate wins.
/// </para>
/// </summary>
internal readonly record struct CallForm(
    bool Expanded, int Collected, int Omitted, IMistType? Collection,
    IReadOnlyList<Parameter> Parameters, IReadOnlyList<ArgumentMatch> Arguments, bool HasValuePack = false, bool UncheckedElement = false)
{
    public static CallForm Empty => new(false, 0, 0, null, [], []);

    public bool? TakesCollectionWhole(int index)
    {
        if(Collection is null || index >= Arguments.Count || Arguments[index] is not { Parameter.IsFlattened: true } match)
        {
            return null;
        }

        // A ranking target that differs from the conversion target does not settle the supplied value's destination.
        return ReferenceEquals(match.Target, match.ConversionTarget) ? !Expanded : null;
    }

    public static CallForm Of(IReadOnlyList<Parameter> parameters, IReadOnlyList<Expression> arguments)
    {
        return Create(parameters, parameters, arguments.Count, (i, collection) => IsElement(arguments[i], collection), arguments);
    }

    public static CallForm Close(
        IReadOnlyList<Parameter> declared, TypeSubstitution substitution, IReadOnlyList<Expression> arguments, TypeInterner interner,
        Func<Expression, IMistType, bool>? isAlsoWhole = null)
    {
        var parameters = ValuePack.Expand(declared, substitution, interner);
        return Create(declared, parameters, arguments.Count,
            (i, collection) => IsElement(arguments[i], collection) && isAlsoWhole?.Invoke(arguments[i], collection) != true,
            arguments, interner);
    }

    public static CallForm ForBinding(
        IReadOnlyList<Parameter> declared, TypeSubstitution substitution, IReadOnlyList<ExpressionNode> written, TypeInterner interner)
    {
        var parameters = ValuePack.Expand(declared, substitution, interner);
        return ValuePack.AcceptsCount(parameters, written.Count)
            ? Create(declared, parameters, written.Count, (i, _) => written[i] is LambdaFormExpressionNode
                || ArgumentBinder.PrimaryOf(ArgumentBinder.Unparenthesized(written[i])) is TupleLiteralExpressionPrimaryNode)
            : Empty;
    }

    private static CallForm Create(
        IReadOnlyList<Parameter> declared, IReadOnlyList<Parameter> parameters, int count, Func<int, IMistType, bool> takesElement,
        IReadOnlyList<Expression>? arguments = null, TypeInterner? interner = null)
    {
        var flattened = ValuePack.FlattenedSlot(parameters) ?? -1;
        var element = flattened < 0 ? null : ValuePack.ElementOf(parameters[flattened]);
        var collection = element is null ? null : parameters[flattened].Type;
        var either = collection is not null && count == parameters.Count;
        var expanded = collection is not null && (!either || takesElement(flattened, collection));
        var collected = collection is null ? 0 : Math.Max(0, count - (parameters.Count - 1));
        var matches = new List<ArgumentMatch>(count);

        for(var i = 0; i < count; i++)
        {
            var position = ValuePack.SlotOf(parameters, count, i);
            if(position >= parameters.Count)
            {
                break;
            }

            var parameter = parameters[position];
            var original = ValuePack.SlotOf(declared, count, i);
            var target = expanded && position == flattened ? element! : parameter.Type;
            var alternative = either && position == flattened ? (expanded ? collection : element) : null;
            if(interner is not null)
            {
                target = ClrInboundLifting.Parameter(parameter, target, arguments![i].Type, interner);
            }

            var conversion = alternative is not null && interner is not null
                ? ConversionTarget(arguments![i], target, alternative, expanded, interner)
                : target;
            matches.Add(new ArgumentMatch(original, declared[original], parameter, target, alternative, conversion));
        }

        return new CallForm(expanded, collected, ValuePack.OmittedDefaults(parameters, count), collection, parameters, matches,
            HasValuePack: collection is null && ValuePack.FlattenedSlot(declared) is not null);
    }

    // Inserting an operator or constructing a Result can turn an existing refusal into a successful call.
    private static IMistType ConversionTarget(Expression value, IMistType target, IMistType alternative, bool expanded, TypeInterner interner)
    {
        if(ConversionRelation.IsIdentity(value.Type, target) || value is UnboundContextualExpression or MethodGroupExpression or UnboundLambdaExpression)
        {
            return target;
        }

        return ParamsCollection.IsHandedWhole(value.Type) == expanded && (materializes(target) || materializes(alternative))
            ? alternative
            : target;

        bool materializes(IMistType type)
        {
            return ResultTypes.Of(type) is not null || CastOperatorSelection.Implicit(value, type, interner).Count > 0;
        }
    }

    public CallForm ForLoneCandidate(IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        if(!Expanded || Collected != 1)
        {
            return this;
        }

        for(var i = 0; i < Arguments.Count; i++)
        {
            var match = Arguments[i];
            if(match.Alternative is { } whole && arguments[i] is ArrayLiteralExpression literal
                && (!ArrayLiteralConversion.IsNeeded(literal, whole, interner) || ArrayLiteralConversion.Fits(literal, whole, interner)))
            {
                var matches = Arguments.ToArray();
                matches[i] = match with { Target = whole, Alternative = match.Target, ConversionTarget = whole };
                return this with { Expanded = false, Arguments = matches };
            }
        }

        return this with { UncheckedElement = true };
    }

    public static int Prefer(CallForm left, CallForm right)
    {
        if(left.Expanded != right.Expanded)
        {
            return left.Expanded ? 1 : -1;
        }

        if(left.Expanded)
        {
            if(left.Collected != right.Collected)
            {
                return left.Collected < right.Collected ? -1 : 1;
            }

            if(ParamsCollection.Compare(left.Collection!, right.Collection!) is var collection and not 0)
            {
                return collection;
            }
        }

        var leftSuppliesAll = left.Omitted == 0;
        var rightSuppliesAll = right.Omitted == 0;

        return leftSuppliesAll == rightSuppliesAll ? 0 : leftSuppliesAll ? -1 : 1;
    }

    private static bool IsElement(Expression argument, IMistType collection)
    {
        return argument switch
        {
            UnboundLambdaExpression => true,
            MethodGroupExpression or UnboundContextualExpression => false,
            _ => !ConversionRelation.IsImplicit(argument.Type, collection) && !ConstantConversion.Fits(argument, collection),
        };
    }
}

internal readonly record struct ArgumentMatch(
    int OriginalSlot, Parameter Declared, Parameter Parameter, IMistType Target, IMistType? Alternative, IMistType ConversionTarget)
{
    public bool RequiresStorageIdentity => Parameter.Modifier.RequiresStorageIdentity;
}