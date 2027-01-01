namespace Mist.ProgramModel.Contracts;

internal enum ConversionCertainty
{
    Impossible,
    Possible,
    Proven,
}

internal enum ConversionReason
{
    NoConversion,
    BindingFailure,
    FixedArgument,
    Assignable,
    Identity,
    Numeric,
    Reference,
    Boxing,
    FlagsCombination,
    Parts,
    Nullable,
    LambdaUnion,
    Constant,
    Dynamic,
    UnknownTypeRequirement8,
    MethodOverloadingRequirement3_7,
    MethodOverloadingRequirement3_13,
    Operator,
    ForeignType,
    TypeConstraint,
    Union,
    Variance,
    Callable,
    Span,
    OutOfRange,
    MayBeAbsent,
}

internal readonly record struct ConversionEvidence(ConversionCertainty Certainty, ConversionReason Reason)
{
    public bool IsImpossible => Certainty == ConversionCertainty.Impossible;

    public bool IsProven => Certainty == ConversionCertainty.Proven;

    public static ConversionEvidence Proven(ConversionReason reason)
    {
        return new(ConversionCertainty.Proven, reason);
    }

    public static ConversionEvidence Possible(ConversionReason reason)
    {
        return new(ConversionCertainty.Possible, reason);
    }

    public static ConversionEvidence Impossible(ConversionReason reason = ConversionReason.NoConversion)
    {
        return new(ConversionCertainty.Impossible, reason);
    }

    public static ConversionEvidence PossibleIf(ConversionReason reason, bool applies)
    {
        return applies ? Possible(reason) : Impossible(reason);
    }

    public static ConversionEvidence Weakest(IEnumerable<ConversionEvidence> parts)
    {
        var result = Proven(ConversionReason.Parts);
        foreach(var part in parts)
        {
            if(part.Certainty < result.Certainty)
            {
                result = part;
            }
        }

        return result;
    }
}