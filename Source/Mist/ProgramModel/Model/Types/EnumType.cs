using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class EnumType(
    string name,
    string namespaceName,
    Scope? parentScope,
    MistType? declaringType,
    EnumDeclarationNode? declarationNode)
    : DeclaredType(name, namespaceName, parentScope, declaringType), IEnumType, IHasAttributes, IHasTypeParameters
{
    internal EnumDeclarationNode? DeclarationNode { get; } = declarationNode;

    public List<TypeParameter> TypeParametersList { get; } = [];

    IReadOnlyList<ITypeParameter> IGenericDeclaration.TypeParameters => TypeParametersList;

    public MemberModifiers Modifiers { get; internal set; }

    internal EnumType? PackedSource { get; set; }

    internal IMistType? PackedSourceType { get; set; }

    internal NewtypeDeclarationNode? NewtypeDeclaration { get; set; }

    public IMistType? UnderlyingType { get; internal set; }

    public bool IsFlags { get; internal set; }

    internal Storm.Runtime.SyntaxNode? FlagLimitError { get; set; }

    internal Storm.Runtime.SyntaxNode? FlagAllocationError { get; set; }

    internal FlagLimit FlagLimit { get; set; } = FlagLimit.Compiler;

    internal PackedRegion? Packing { get; set; }

    internal BigInteger FlagWidth { get; set; }

    internal BigInteger OwnedFlags { get; set; }

    internal BigInteger SkippedFlags { get; set; }

    internal bool HasFlagBacking { get; set; }

    /// <summary>
    /// Why the target cannot hold this enum as an enum of its own, or null where it can. Only the ambient provider
    /// knows, so it supplies the answer. It is asked anew each time because the members' values bind after it is supplied.
    /// </summary>
    internal Func<string?>? WhyNotAmbient { get; set; }

    internal Action<EnumType>? OfferAmbient { get; set; }

    internal Func<IMistType?>? AmbientBase { get; set; }

    public List<EnumMember> MembersList { get; } = [];

    public List<AttributeData> AttributesList { get; } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    IMistType? IEnumType.UnderlyingType => UnderlyingType;

    IReadOnlyList<IEnumMember> IEnumType.Members => MembersList;

    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;
}