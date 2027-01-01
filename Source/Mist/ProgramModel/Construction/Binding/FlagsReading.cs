namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Carried to every context of one body, so that a choice of overload made without flags literals makes them
/// arrays in the lambdas and blocks it tries too, and learns whether one of those could have been a flags value.
/// </summary>
internal sealed class FlagsReading
{
    public bool IsWithheld { get; private set; }

    public bool WasWanted { get; set; }

    public bool IsSecondChoice { get; private set; }

    internal FlagsReading Fork()
    {
        return new FlagsReading { IsWithheld = IsWithheld, IsSecondChoice = IsSecondChoice };
    }

    public (T Result, bool Wanted) Withhold<T>(Func<T> attempt)
    {
        var (withheld, wanted, second) = (IsWithheld, WasWanted, IsSecondChoice);
        IsWithheld = true;
        WasWanted = false;
        IsSecondChoice = false;

        try
        {
            var result = attempt();
            return (result, WasWanted);
        }
        finally
        {
            IsWithheld = withheld;
            WasWanted = wanted;
            IsSecondChoice = second;
        }
    }

    /// <summary>
    /// For a place that takes a flags value whichever overload is chosen around it, so a literal there is no
    /// part of that choice.
    /// </summary>
    public T Settle<T>(Func<T> attempt)
    {
        var (withheld, second) = (IsWithheld, IsSecondChoice);
        IsWithheld = false;
        IsSecondChoice = false;

        try
        {
            return attempt();
        }
        finally
        {
            IsWithheld = withheld;
            IsSecondChoice = second;
        }
    }

    public T ChooseAgain<T>(Func<T> attempt)
    {
        var second = IsSecondChoice;
        IsSecondChoice = true;

        try
        {
            return attempt();
        }
        finally
        {
            IsSecondChoice = second;
        }
    }
}