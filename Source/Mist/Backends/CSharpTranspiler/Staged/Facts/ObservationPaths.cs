using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed record ObservationPaths(
    IEnumerable<IGrouping<object, PropertySubpattern>> Members,
    IEnumerable<IEnumerable<Pattern>> Parts);