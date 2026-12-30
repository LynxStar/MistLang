using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Carried to every context of one body. A choice between overloads takes an enum value as its underlying value only
/// where nothing takes it as the enum it is, and that has to hold for the whole choice: another form of an array
/// literal, a less specific extension or another parameter type of a lambda around the call comes first. So an inner
/// call that finds nothing says what it wanted, and the outermost choice alone is made again.
/// </summary>
internal sealed class EnumReading
{
    public bool IsWithheld { get; private set; }

    public bool WasWanted { get; set; }

    internal EnumReading Fork()
    {
        return new EnumReading { IsWithheld = IsWithheld };
    }

    public (T Result, bool Wanted) Withhold<T>(Func<T> attempt)
    {
        var (withheld, wanted) = (IsWithheld, WasWanted);
        (IsWithheld, WasWanted) = (true, false);

        try
        {
            var result = attempt();
            return (result, WasWanted);
        }
        finally
        {
            (IsWithheld, WasWanted) = (withheld, wanted || (withheld && WasWanted));
        }
    }

    public TChoice Choose<T, TChoice>(
        IReadOnlyList<Expression> arguments, BuilderContext context, Func<TChoice> choose, Func<TChoice, OverloadChoice<T>> made)
        where T : class, IOverload
    {
        TChoice first = default!;
        var wanted = false;
        var reported = context.Diagnostics.Withhold(() => (first, wanted) = Withhold(choose));

        if(made(first) is { Ambiguous.Count: > 0 } || (made(first).Selected is not null && !(wanted && LacksAType(made(first))))
            || !(wanted || arguments.Any(argument => OverloadResolution.EnumNumber(argument.Type, context.ProgramModel.TypeInterner) is not null)))
        {
            reported.Commit();
            return first;
        }

        if(IsWithheld)
        {
            WasWanted = true;
            reported.Commit();
            return first;
        }

        reported.Discard();
        return choose();
    }

    private static bool LacksAType<T>(OverloadChoice<T> choice)
        where T : class, IOverload
    {
        return choice.Selected!.TypeParametersList.Exists(parameter => choice.Substitution.Apply(parameter, interner: null) is ErrorType);
    }
}