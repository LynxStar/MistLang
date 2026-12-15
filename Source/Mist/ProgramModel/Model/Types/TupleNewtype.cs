using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class TupleNewtype(string name, string namespaceName, Scope? parent, MistType? declaringType)
    : StructType(name, namespaceName, parent, declaringType, declarationNode: null)
{
    public ITupleType? Shape { get; set; }
}