using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// How a call's arguments meet one candidate's substituted parameters. A homogeneous <c>params</c>
/// collection takes them in its NORMAL form, one argument that already is the collection, or EXPANDED,
/// each argument an element; and native defaults fill trailing parameters the call leaves out.
/// <para>
/// <see cref="Prefer"/> orders two candidates whose parameter types the arguments cannot separate by
/// the rules C# applies to the emitted call, so the overload bound is the one that runs. Negative
/// means the left candidate wins.
/// </para>
/// </summary>
internal readonly record struct CallForm(
    bool Expanded, int Collected, int Omitted, IMistType? Collection,
    IReadOnlyList<ArgumentMatch> Arguments, bool HasValuePack = false, bool UncheckedElement = false)
{
    public static CallForm Empty => new(false, 0, 0, null, []);

    private CallShape Shape => new(Expanded, Collected, Omitted, Collection, HasValuePack);

    public bool? TakesCollectionWhole(int index)
    {
        return CallPairing.TakesCollectionWhole(Shape, Collection is not null && index < Arguments.Count ? Arguments[index].Parameter : null, ValuePack.Facts);
    }

    public static CallForm Of(IReadOnlyList<Parameter> parameters, IReadOnlyList<Expression> arguments)
    {
        return Create(parameters, parameters, new CallArguments(arguments.Count, arguments));
    }

    public static CallForm Close(
        IReadOnlyList<Parameter> declared, TypeSubstitution substitution, IReadOnlyList<Expression> arguments, TypeInterner interner,
        Func<Expression, IMistType, bool>? isAlsoWhole = null)
    {
        var parameters = ValuePack.Expand(declared, substitution, interner);
        return Create(declared, parameters, new CallArguments(arguments.Count, arguments, interner, isAlsoWhole));
    }

    public static CallForm ForBinding(
        IReadOnlyList<Parameter> declared, TypeSubstitution substitution, IReadOnlyList<ExpressionNode> written, TypeInterner interner)
    {
        var parameters = ValuePack.Expand(declared, substitution, interner);
        return ValuePack.AcceptsCount(parameters, written.Count)
            ? Create(declared, parameters, new CallArguments(written.Count, written: written))
            : Empty;
    }

    private static CallForm Create(IReadOnlyList<Parameter> declared, IReadOnlyList<Parameter> parameters, CallArguments site)
    {
        var shape = CallPairing.Create(declared, parameters, site.Count, site, ValuePack.Facts, ParamsCollection.Facts);
        return new CallForm(shape.Expanded, shape.Collected, shape.Omitted, shape.Collection, site.Matches, shape.HasValuePack);
    }

    public CallForm ForLoneCandidate(IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        if(CallPairing.LoneCollection(Shape) is not { } whole)
        {
            return this;
        }

        var site = new LoneCandidate(this, arguments, interner);
        CallPairing.ForLoneCandidate(whole, site, ValuePack.Facts);
        return site.Form;
    }

    public static int Prefer(CallForm left, CallForm right)
    {
        return CallPairing.Prefer(left.Shape, right.Shape, ParamsCollection.Facts);
    }

    private sealed class CallArguments(
        int count, IReadOnlyList<Expression>? arguments = null, TypeInterner? interner = null,
        Func<Expression, IMistType, bool>? isAlsoWhole = null, IReadOnlyList<ExpressionNode>? written = null) : ICallArguments
    {
        public int Count { get; } = count;
        public List<ArgumentMatch> Matches { get; } = new(count);
        public bool Written => written is not null;
        public bool LiftInbound => interner is not null;

        public bool Lambda(int index)
        {
            return written is null ? arguments![index] is UnboundLambdaExpression : written[index] is LambdaFormExpressionNode;
        }

        public bool TupleLiteral(int index)
        {
            return ArgumentBinder.PrimaryOf(ArgumentBinder.Unparenthesized(written![index])) is TupleLiteralExpressionPrimaryNode;
        }

        public bool MethodGroup(int index)
        {
            return arguments![index] is MethodGroupExpression;
        }

        public bool Contextual(int index)
        {
            return arguments![index] is UnboundContextualExpression;
        }

        public IMistType ArgumentType(int index)
        {
            return arguments![index].Type;
        }

        public bool ConstantFits(int index, IMistType target)
        {
            return ConstantConversion.Fits(arguments![index], target);
        }

        public bool AlsoWhole(int index, IMistType target)
        {
            return isAlsoWhole?.Invoke(arguments![index], target) == true;
        }

        public IMistType Lift(int index, IParameter parameter, IMistType target)
        {
            return ClrInboundLifting.Parameter((Parameter)parameter, target, arguments![index].Type, interner!);
        }

        public void Match(int original, IParameter declared, IParameter parameter, IMistType target)
        {
            Matches.Add(new ArgumentMatch(original, (Parameter)declared, (Parameter)parameter, target));
        }
    }

    private sealed class LoneCandidate(CallForm form, IReadOnlyList<Expression> arguments, TypeInterner interner) : ILoneCandidate
    {
        public CallForm Form { get; private set; } = form;
        public int Count => Form.Arguments.Count;

        public IParameter ParameterAt(int index)
        {
            return Form.Arguments[index].Parameter;
        }

        public bool ArrayLiteral(int index)
        {
            return arguments[index] is ArrayLiteralExpression;
        }

        public bool NeedsConversion(int index, IMistType target)
        {
            return ArrayLiteralConversion.IsNeeded((ArrayLiteralExpression)arguments[index], target, interner);
        }

        public bool Fits(int index, IMistType target)
        {
            return ArrayLiteralConversion.Fits((ArrayLiteralExpression)arguments[index], target, interner);
        }

        public void Retarget(int index, IMistType target)
        {
            var matches = Form.Arguments.ToArray();
            matches[index] = matches[index] with { Target = target };
            Form = Form with { Expanded = false, Arguments = matches };
        }

        public void MarkUnchecked()
        {
            Form = Form with { UncheckedElement = true };
        }
    }
}

internal readonly record struct ArgumentMatch(
    int OriginalSlot, Parameter Declared, Parameter Parameter, IMistType Target)
{
    public bool RequiresStorageIdentity => Parameter.Modifier.RequiresStorageIdentity;
}