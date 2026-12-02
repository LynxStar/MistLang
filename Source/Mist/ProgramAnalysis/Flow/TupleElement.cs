using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record TupleElement(TuplePattern Tuple, int Index);