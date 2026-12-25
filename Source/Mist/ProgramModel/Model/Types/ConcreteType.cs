using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Base of classes and structs.
/// </summary>
internal abstract class ConcreteType : MemberType, IConcreteType
{
    protected ConcreteType(
        string name,
        string namespaceName,
        Scope? parentScope,
        MistType? declaringType,
        TypeDeclarationNode? declarationNode)
        : base(name, namespaceName, parentScope, declaringType, declarationNode)
    {
        InstanceInitializers = new InitializerScope(Scope);
        StaticInitializers = new InitializerScope(Scope);
        DefaultInitializers = new InitializerScope(Scope);
    }

    internal InitializerScope InstanceInitializers { get; }

    internal InitializerScope StaticInitializers { get; }

    internal InitializerScope DefaultInitializers { get; }

    public bool IsSealed => Modifiers.IsSealed;

    public MistType? BaseType { get; internal set; }

    /// <summary>
    /// Recorded because <see cref="BaseType"/> is null both when no base was written and when the one
    /// written failed to resolve, and only the second can hide inherited members no rule can see.
    /// </summary>
    public bool BaseUnresolved { get; internal set; }

    public bool IsIntrinsic => Modifiers.IsIntrinsic;

    /// <summary>
    /// Whether the target stores values of this Mist-bodied type in a runtime type of its own. Only a backend and its
    /// type provider may read it: every language rule judges the declaration and its bodies as written.
    /// </summary>
    public virtual bool IsTargetStored => DeclaringType is ConcreteType { IsTargetStored: true };

    public override bool IsSupplied => IsIntrinsic || IsTargetStored;

    internal bool HasRequiredMembers
    {
        get
        {
            Settle(MemberParts.Requirements);
            return field;
        }
        set;
    }

    /// <summary>
    /// Set only on a projected type that is or inherits IDisposable. A <c>Drop()</c> written in Mist is
    /// found among <see cref="MemberType.MethodsList"/> instead.
    /// </summary>
    public bool HasDrop { get; internal set; }

    /// <summary>
    /// Drop comes from IDisposable, so the emitter calls .Dispose() rather than .Drop().
    /// </summary>
    public bool IsDisposableDrop
    {
        get
        {
            Settle(MemberParts.DropKind);
            return field;
        }
        internal set;
    }

    public bool IsOwned => Modifiers.IsOwned;

    public SubstructuralDiscipline Discipline => Modifiers.Discipline;

    public List<Field> FieldsList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    public StorageLayout? ImportedStorage
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
        internal set;
    }

    public List<Constructor> ConstructorsList
    {
        get
        {
            Settle(MemberParts.Declarations);
            return field;
        }
    } = [];

    /// <summary>
    /// The public constructors of the runtime type an intrinsic stands for. Standard may declare none of them, so a
    /// construction's arguments are judged against these; they are never this type's own, and nothing selects one.
    /// </summary>
    internal Lazy<IReadOnlyList<Constructor>>? RuntimeConstructors { get; set; }

    public DefaultBlock? DefaultBlock { get; internal set; }

    /// <summary>
    /// Deliberately NOT folded into <see cref="MemberType.BaseAbstractTypes"/>: that would let member
    /// lookup resolve a slot answered only by an explicit interface implementation, which C# does not
    /// admit on a concrete-typed receiver.
    /// </summary>
    public List<ConformanceDeclaration> ConformancesList { get; } = [];

    /// <summary>
    /// Set on a newtype's renamed clone (newtypes spec Requirement 3.2): the class or struct whose
    /// declaration this type was bound from, which is never this type's base -- a clone has no nominal
    /// relationship to its source.
    /// </summary>
    public ConcreteType? CloneSource { get; internal set; }

    public IMistType? CloneSourceType { get; internal set; }

    public UnheldCopy? UnheldCopy { get; internal set; }

    public Method? DerivedClone { get; internal set; }

    public IMistType? DerivedCloneConformance { get; internal set; }

    public Method? SynthesizedDrop { get; internal set; }

    public bool DropsInSubclass { get; internal set; }

    public NewtypeDeclarationNode? NewtypeDeclaration { get; internal set; }

    internal override IEnumerable<Method> EnumerateDelegates()
    {
        foreach(var inherited in base.EnumerateDelegates())
        {
            yield return inherited;
        }

        foreach(var constructor in ConstructorsList)
        {
            yield return constructor;
        }

        foreach(var castOperator in CastOperatorsList)
        {
            yield return castOperator;
        }
    }

    IMistType? IConcreteType.BaseType => BaseType;

    IReadOnlyList<IField> IConcreteType.Fields => FieldsList;

    IReadOnlyList<IConstructor> IConcreteType.Constructors => ConstructorsList;

    IReadOnlyList<ICastOperator> IConcreteType.CastOperators => CastOperatorsList;
}