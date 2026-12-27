using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal sealed record EnumVariant(EnumMember Member, Int128? Number);

internal sealed record EnumDefinition(bool NativeAllowed, IMistType Payload, EnumMember? Default, ImmutableArray<EnumVariant> Variants);

internal enum EnumComparison
{
    Values,
    Underlying,
    Numbers,
    Contains,
}

internal sealed record EnumLookup(IMistType Parameter, ImmutableArray<EnumMember> Candidates, bool Flags, object? AllowedBits, object? RetainedBits);