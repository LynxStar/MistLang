using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal enum OperandUse
{
    Read,
    Format,
    Text,
    Allocate,
    StoreElement,
}

// Each occurrence requires normal completion of the whole prefix, including its conversion or store.
internal sealed record OperandAction(OperandUse Use, object Source, IMistType? Target = null, int? Position = null);

internal enum GuardResult
{
    True,
    False,
    Read,
    Payload,
    Format,
    AbsentText,
    Access,
    Absent,
    Skip,
}

internal sealed record GuardedValue(Expression Guard, GuardResult Positive, GuardResult Negative, Expression? Alternative = null, bool AlwaysPresent = false);