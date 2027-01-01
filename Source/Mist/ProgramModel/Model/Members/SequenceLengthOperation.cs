using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Model.Members;

internal enum SequenceLengthOperation
{
    None,
    Preserved,
    Slice,
}

internal static class SequenceLengthBinding
{
    public static SequenceOperation.Length? Bind(this SequenceLengthOperation operation, Method method, Expression? receiver, IReadOnlyList<Expression> arguments)
    {
        return (operation, arguments) switch
        {
            (SequenceLengthOperation.Preserved, [var source]) when method is { Modifiers.IsStatic: true, ParametersList: [_] }
                => new SequenceOperation.Length(Unconverted(source)),
            (SequenceLengthOperation.Preserved, []) when receiver is not null => new SequenceOperation.Length(receiver),
            (SequenceLengthOperation.Slice, [var start]) when receiver is not null => new SequenceOperation.Length(receiver, start),
            (SequenceLengthOperation.Slice, [var start, var count]) when receiver is not null => new SequenceOperation.Length(receiver, start, count),
            _ => null,
        };
    }

    private static Expression Unconverted(Expression argument)
    {
        return argument is ImplicitConversionExpression { Operator: null } conversion ? Unconverted(conversion.Operand) : argument;
    }
}