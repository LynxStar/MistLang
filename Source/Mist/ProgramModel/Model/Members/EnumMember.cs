using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Model.Members;

internal sealed class EnumMember(
    string name, bool isDefault, Expression? value, EnumMemberNode? declarationNode = null) : IEnumMember
{
    public string Name { get; } = name;

    /// <summary>
    /// Where the variant was written, so a diagnostic about ONE variant lands on that variant. The
    /// enclosing enum's node is the fallback for members with no syntax behind them.
    /// </summary>
    internal EnumMemberNode? DeclarationNode { get; } = declarationNode;

    public bool IsDefault { get; } = isDefault;

    internal BigInteger? FlagBits { get; set; }

    /// <summary>
    /// Phase 2 parks a written initializer unbound and Phase 3 replaces it, as a field initializer is. Phase 3
    /// also synthesizes one for a variant that writes none, leaving null only where no value can be worked out.
    /// </summary>
    public Expression? Value { get; internal set; } = value;
}