using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record EnumBoundRefusal(IMistType Argument, IMistType Bound, TypeParameter Parameter, string Reason);