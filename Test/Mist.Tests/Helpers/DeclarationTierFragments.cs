using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class DeclarationTierFragments
{
    public DeclarationTierFragments()
    {
        Int32 = new StructType("Int32", "Standard", new Scope(null), null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
        };
        Void = new StructType("Void", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        Engine = Declared("Engine", new MemberModifiers { IsOwned = true });
        _ = Hold(Engine, "Rpm", Int32);
        Token = Declared("Token", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        _ = Hold(Token, "Id", Int32);
        Counter = Declared("Counter", default);
        _ = Hold(Counter, "Count", Int32);
        Reader = new AbstractType("IReader", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        Unconstrained = DeclarationFragments.Parameter(Counter, Counter.Scope, "T");
        Constrained = DeclarationFragments.Parameter(Engine, Engine.Scope, "U");
        Constrained.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        LinearConstrained = DeclarationFragments.Parameter(Token, Token.Scope, "V");
        LinearConstrained.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        Function = Model.Interner.GetOrCreateFunctionType([Engine], Int32, false);
        Array = Model.Interner.GetOrCreateConstructedType(Model.Type("Array<,>"), [Int32, Model.Interner.GetOrCreateUnknownValue(Int32)]);
    }

    public HandBuiltModel Model { get; } = new();

    public StructType Int32 { get; }

    public StructType Void { get; }

    public ClassType Engine { get; }

    public ClassType Token { get; }

    public ClassType Counter { get; }

    public AbstractType Reader { get; }

    public TypeParameter Unconstrained { get; }

    public TypeParameter Constrained { get; }

    public TypeParameter LinearConstrained { get; }

    public IMistType Function { get; }

    public IMistType Array { get; }

    public CloneDerivation Clones => new([Engine, Token, Counter]);

    public IMistType Of(string shape)
    {
        return shape switch
        {
            "engine" => Engine,
            "token" => Token,
            "int" => Int32,
            "class" => Counter,
            "interface" => Reader,
            "func" => Function,
            "array" => Array,
            "owned-parameter" => Constrained,
            "linear-parameter" => LinearConstrained,
            _ => Unconstrained,
        };
    }

    public static ClassType Declared(string name, MemberModifiers modifiers)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    public static Field Hold(ConcreteType holder, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }

    public static DeclarationSite Site(SiteKind kind, IMistType type, Tier tier, bool isAsync = false, bool storageRefused = false)
    {
        var keyword = tier is Tier.Owned or Tier.Borrowed or Tier.SlotBorrow or Tier.Frozen or Tier.RefWithSpecifier;
        return new DeclarationSite(kind, "x", type, new WrittenTier(tier, keyword), HandBuiltModel.Node(37), isAsync, storageRefused, "M");
    }

    public static Parameter Parameter(string name, IMistType type, bool isReadonly, bool isRef, OwnershipKind ownership, bool refFirst = false)
    {
        return new Parameter(name, type, new ParameterModifier(isReadonly, isRef, ownership))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
            RefPrecedesOwnership = refFirst,
        };
    }
}