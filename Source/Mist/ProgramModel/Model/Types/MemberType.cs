using System.Diagnostics.CodeAnalysis;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Base of the types that inherit and declare members: classes, structs and abstracts.
/// </summary>
internal abstract class MemberType : DeclaredType, IMemberType, IHasTypeParameters, IMethodHost, IHasAttributes, IStorageWriteMember
{
    public List<PackedRegion> PackedRegions { get; } = [];

    private PendingMembers? pending;

    protected MemberType(
        string name,
        string namespaceName,
        Scope? parentScope,
        MistType? declaringType,
        TypeDeclarationNode? declarationNode)
        : base(name, namespaceName, parentScope, declaringType)
    {
        DeclarationNode = declarationNode;
    }

    /// <summary>
    /// Kept from Phase 1 so Phase 2 reaches member declarations without re-walking. Null for an
    /// assembly-projected type.
    /// </summary>
    internal TypeDeclarationNode? DeclarationNode { get; }

    public List<TypeParameter> TypeParametersList { get; } = [];

    public MemberModifiers Modifiers { get; internal set; }

    public virtual bool IsSupplied => Modifiers.IsIntrinsic;

    public bool IsReadonly => Modifiers.IsReadonly;

    public List<AttributeData> AttributesList
    {
        get
        {
            Settle(MemberParts.Attributes);
            return field;
        }
    } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    public List<MistType> BaseAbstractTypes { get; } = [];

    /// <summary>
    /// What the CLR type behind a built-in derives from and implements, which its Mist declaration leaves out and Mist does
    /// not convert it to. A base over parameters the declaration does not share is held as its bare definition.
    /// </summary>
    internal Lazy<IReadOnlyList<IMistType>>? ClrBases { get; set; }

    public List<Method> MethodsList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    public List<Property> PropertiesList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    public List<Indexer> IndexersList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    // This slot is language-visible, but has no CLR accessor to emit, override, or implement.
    public Indexer? ProjectedRangeIndexer { get; set; }

    // CLR declarations can reserve names even when their members cannot be projected into Mist.
    public HashSet<string> UnprojectedMemberNames
    {
        get
        {
            Settle(MemberParts.Names);
            return field;
        }
    } = new(StringComparer.Ordinal);

    public List<WithholdingFrame> WithheldMembers
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    public List<Operator> OperatorsList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    public List<CastOperator> CastOperatorsList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    internal bool OwesDeclarations => Owes(MemberParts.Declarations);

    internal void Owe(MemberSupply source, MemberParts parts)
    {
        pending ??= new PendingMembers(this);
        pending.Source = source;
        Owe(parts);
    }

    internal void Owe(MemberParts parts)
    {
        pending ??= new PendingMembers(this);
        pending.Pending = MemberSettlement.Add(pending.Pending, (int)parts);
    }

    /// <summary>
    /// A part stops being owed before it is supplied, so a supply that reads what it is filling sees it as far as
    /// it has got.
    /// </summary>
    internal void Settle(MemberParts parts)
    {
        if(Owes(parts))
        {
            MemberSettlement.Settle(pending, (int)parts);
        }
    }

    [MemberNotNullWhen(true, nameof(pending))]
    private bool Owes(MemberParts parts)
    {
        return pending is not null && MemberSettlement.Owes(pending.Pending, (int)parts);
    }

    /// <summary>
    /// Constructors, operators and cast operators derive from <see cref="Method"/> but are kept in
    /// separate lists because type kinds admit different subsets of them; this walk restores the single
    /// view the grammar's <c>Delegate</c> trait describes. Includes bodiless delegates.
    /// </summary>
    internal IEnumerable<Method> EnumerateDelegates()
    {
        for(var group = DelegateTraversal.First(); group != DelegateGroup.None; group = DelegateTraversal.After(group, this))
        {
            switch(group)
            {
                case DelegateGroup.Methods:
                    foreach(var method in MethodsList)
                    {
                        yield return method;
                    }

                    break;

                case DelegateGroup.Operators:
                    foreach(var op in OperatorsList)
                    {
                        yield return op;
                    }

                    break;

                case DelegateGroup.Constructors:
                    foreach(var constructor in ((ConcreteType)this).ConstructorsList)
                    {
                        yield return constructor;
                    }

                    break;

                case DelegateGroup.CastOperators:
                    foreach(var castOperator in CastOperatorsList)
                    {
                        yield return castOperator;
                    }

                    break;

                default:
                    throw new InvalidOperationException($"ICE: no delegates are kept as '{group}'.");
            }
        }
    }

    IReadOnlyList<ITypeParameter> IGenericDeclaration.TypeParameters => TypeParametersList;

    IReadOnlyList<IMistType> IMemberType.BaseAbstractTypes => BaseAbstractTypes;

    IReadOnlyList<IMethod> IMemberType.Methods => MethodsList;

    IReadOnlyList<IProperty> IMemberType.Properties => PropertiesList;

    IReadOnlyList<IIndexer> IMemberType.Indexers => ProjectedRangeIndexer is { } range
        ? [.. IndexersList, range]
        : IndexersList;

    IReadOnlyList<IOperator> IMemberType.Operators => OperatorsList;

    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;

    bool IMethodHost.IsAbstract => this is AbstractType;

    bool IMethodHost.IsIntrinsic => this is ConcreteType concrete && concrete.IsIntrinsic;

    // Held by the type rather than implemented on it, so a reader of the finished model cannot cast its way to this state.
    private sealed class PendingMembers(MemberType owner) : IPendingMembers
    {
        public MemberSupply? Source { get; set; }

        public int Pending { get; set; }

        public void Supply(int part)
        {
            Source!.Supply(owner, (MemberParts)part);
        }
    }
}