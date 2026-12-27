using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed record TemporaryOwners(
    Func<Expression, IEnumerable<Expression>> Fresh,
    Func<Expression, IEnumerable<Expression>> Lent,
    Func<Expression, IEnumerable<Expression>> Initializing,
    Func<Expression, IEnumerable<Expression>> InitializerReceivers);