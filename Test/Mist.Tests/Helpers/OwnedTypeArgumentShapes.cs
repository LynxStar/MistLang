using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class OwnedTypeArgumentShapes
{
    public OwnedTypeArgumentShapes()
    {
        Int32 = Intrinsic(new StructType("Int32", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
        Text = Intrinsic(new ClassType("String", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
        Void = new StructType("Void", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        List = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        _ = Parameter(List, "T");
        Engine = Class("Engine", new MemberModifiers { IsOwned = true });
        Hold(Engine, "Rpm", Int32);
        Token = Class("Token", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        Hold(Token, "Id", Int32);
        Counter = Class("Counter", default);
        Hold(Counter, "Count", Int32);
        Shelf = Class("Shelf<>", new MemberModifiers { IsOwned = true });
        ShelfParameter = Parameter(Shelf, "T");
        var valueTask = Intrinsic(new ClassType("ValueTask<>", "Standard", new Scope(null), null, null), owned: false, readOnly: false);
        valueTask.Modifiers = valueTask.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        ValueTaskParameter = Parameter(valueTask, "TResult");
        Array = Intrinsic(new ClassType("Array<,>", "Standard", new Scope(null), null, null), owned: false, readOnly: false);
        _ = Parameter(Array, "T");
        Clones = new CloneDerivation([Engine, Token, Counter, Shelf]);
    }

    public CloneDerivation Clones { get; }

    public StructType Int32 { get; }

    public ClassType Text { get; }

    public StructType Void { get; }

    public ClassType List { get; }

    public ClassType Engine { get; }

    public ClassType Token { get; }

    public ClassType Counter { get; }

    public ClassType Shelf { get; }

    public TypeParameter ShelfParameter { get; }

    public TypeParameter ValueTaskParameter { get; }

    public ClassType Array { get; }

    public IMistType ListOf(IMistType element)
    {
        return new ConstructedType(List, [element]);
    }

    public IMistType ArrayOf(IMistType element)
    {
        return new ConstructedType(Array, [element, new LiftedType(Int32, 3L)]);
    }

    public IMistType Of(string shape)
    {
        return shape switch
        {
            "int" => Int32,
            "string" => Text,
            "void" => Void,
            "engine" => Engine,
            "token" => Token,
            "affine" => Holding(Class("Lease", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine })),
            "affine-or-relevant" => new UnionType([Holding(Class("Lease", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine })), Of("relevant-class")]),
            "ordinary-class" => Counter,
            "relevant-class" => Class("Guard", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant }),
            "unmodified-subclass" => Class("Turbo", default, Engine),
            "optional-int" => new UnionType([Int32, Void]),
            "optional-engine" => new UnionType([Engine, Void]),
            "optional-token" => new UnionType([Token, Void]),
            "optional-list" => new UnionType([ListOf(Int32), Void]),
            "engine-tuple" => new TupleType([Int32, Engine]),
            "engine-and-list" => new TupleType([Engine, ListOf(Int32)]),
            "int-and-list" => new TupleType([Int32, ListOf(Int32)]),
            "optional-engine-or-list" => new UnionType([Engine, ListOf(Int32)]),
            "list" => ListOf(Int32),
            "function" => new FunctionType([Int32], Int32),
            "newtype-of-engine" => new Newtype("Motor", "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = Engine },
            "unconstrained-parameter" => Parameter(GenericMethod(), "U"),
            "owned-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Owned),
            "linear-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Linear),
            "relevant-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Relevant),
            "shelf-parameter" => ShelfParameter,
            "newtype-placeholder" => ListNewtype().TypeParametersList[0],
            "unknown" => UnknownType.Instance,
            "int-and-token" => new TupleType([Int32, Token]),
            "int-and-relevant" => new TupleType([Int32, Of("relevant-class")]),
            "optional-int-and-token" => new UnionType([new TupleType([Int32, Token]), Void]),
            "alias-placeholder" => BagAlias().TypeParametersList[0],
            "error" => ErrorType.Instance,
            "array" => ArrayOf(Int32),
            "spread-of-engine" => new SpreadType(Engine),
            "spread-of-list" => new SpreadType(ListOf(Int32)),
            "optional-pending" => new UnionType([new ConstructedType(ValueTaskParameter.DeclaringType!, [ShelfParameter]), Void]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private TypeAlias BagAlias()
    {
        var alias = new TypeAlias("bag", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        alias.AliasedType = ListOf(Parameter(alias, "T"));
        return alias;
    }

    private Newtype ListNewtype()
    {
        var newtype = new Newtype("list", "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        newtype.SourceType = ListOf(Parameter(newtype, "T"));
        return newtype;
    }

    private static Method GenericMethod()
    {
        var host = new ClassType("Host", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        return DeclarationFragments.Method(host, "Make", host);
    }

    private static TypeParameter Parameter(IHasTypeParameters owner, string name, TypeParameterConstraintKind? constraint = null)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, new Scope(null), owner as MistType)
        {
            DeclaringMethod = owner as Method,
        };
        owner.TypeParametersList.Add(parameter);

        if(constraint is { } kind)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return parameter;
    }

    private static T Intrinsic<T>(T type, bool owned, bool readOnly) where T : ConcreteType
    {
        type.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = owned, IsReadonly = readOnly };
        return type;
    }

    private static ClassType Class(string name, MemberModifiers modifiers, MistType? baseType = null)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
            BaseType = baseType,
        };
    }

    private ClassType Holding(ClassType type)
    {
        Hold(type, "Id", Int32);
        return type;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
    }
}