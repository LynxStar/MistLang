using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SharedBodiesTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("never-closed", true)]
    [InlineData("a-plain-type", true)]
    [InlineData("an-optional-of-a-plain-type", true)]
    [InlineData("a-type-closed-over-a-union", true)]
    [InlineData("a-union", false)]
    [InlineData("a-union-or-nothing", false)]
    [InlineData("a-parameter-closed-with-a-union", false)]
    [InlineData("a-stand-in-for-a-parameter-closed-with-a-union", false)]
    [InlineData("a-parameter-closed-with-a-plain-type", true)]
    [InlineData("an-associated-type", false)]
    [InlineData("a-union-written-over-it", false)]
    [InlineData("a-union-written-over-its-stand-in", false)]
    [InlineData("a-union-written-over-its-neighbour", false)]
    [InlineData("an-optional-written-over-it", false)]
    [InlineData("a-copied-declaration-closed-over-it", false)]
    public void AParameterIsShared_WhereNoClosingTurnsItsTestsIntoGuards(string closing, bool isShared)
    {
        var parameter = Parameter("T");
        var neighbour = Parameter("U", parameter.DeclaringMethod);
        var caller = Parameter("V");
        var union = new UnionType([h.Int, h.String]);
        var box = new ConstructedType(HandBuiltModel.Class("Box"), [union]);
        var optional = new UnionType([h.Int, h.Built.Type("Void")]);

        (TypeParameter, IMistType)[] fills = closing switch
        {
            "a-plain-type" => [(parameter, h.Int)],
            "an-optional-of-a-plain-type" => [(parameter, optional)],
            "a-type-closed-over-a-union" => [(parameter, box)],
            "a-union" => [(parameter, h.Int), (parameter, union)],
            "a-union-or-nothing" => [(parameter, new UnionType([h.Int, h.String, h.Built.Type("Void")]))],
            "a-parameter-closed-with-a-union" => [(parameter, caller), (caller, union)],
            "a-stand-in-for-a-parameter-closed-with-a-union" => [(parameter, caller.Settled), (caller, union)],
            "a-parameter-closed-with-a-plain-type" => [(parameter, caller), (caller, h.Int)],
            "an-associated-type" => [(parameter, new AssociatedType(caller, Contract(hasSlot: true, isInherited: false).TypeSlotsList[0], h.Int, []))],
            "a-copied-declaration-closed-over-it" => [(caller, parameter)],
            _ => [],
        };

        UnionType[] unions = closing switch
        {
            "a-union-written-over-it" => [new UnionType([parameter, h.String])],
            "a-union-written-over-its-stand-in" => [new UnionType([parameter.Settled, h.String])],
            "a-union-written-over-its-neighbour" => [new UnionType([neighbour, h.String])],
            "an-optional-written-over-it" => [new UnionType([parameter, h.Built.Type("Void")])],
            "a-copied-declaration-closed-over-it" => [new UnionType([caller, h.String])],
            _ => [union, optional],
        };

        var shared = new SharedBodies(new SharedBodies.Uses(fills, unions));

        Assert.Equal(isShared, shared.Holds(parameter));
        Assert.Equal(isShared, shared.Holds(parameter.Settled));
    }

    [Theory]
    [InlineData("plain", false)]
    [InlineData("abstract-bound", false)]
    [InlineData("unread", false)]
    [InlineData("conditional-method", true)]
    [InlineData("unread-conditional-method", false)]
    [InlineData("projected-owned", true)]
    [InlineData("projected-unrestricted", true)]
    [InlineData("undisciplined-projection", true)]
    [InlineData("linear", true)]
    [InlineData("pack", true)]
    [InlineData("associated-type-bound", true)]
    [InlineData("inherited-associated-type-bound", true)]
    public void ATypeIsCopied_WhereItsDeclarationAloneCanAskForIt(string shape, bool isCopied)
    {
        var type = new ClassType("Box<>", "Probe", new Scope(null), null, null) { IsUndisciplinedProjection = shape == "undisciplined-projection" };
        var parameter = new TypeParameter("T", 0, type.Scope, type) { PackKind = shape == "pack" ? TypePackKind.Unbracketed : TypePackKind.None };
        type.TypeParametersList.Add(parameter);
        parameter.ProjectedOwnership = shape switch
        {
            "projected-owned" => OwnershipKind.Owned,
            "projected-unrestricted" => OwnershipKind.Unrestricted,
            _ => null,
        };

        if(shape == "linear")
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        }

        if(shape.EndsWith("-bound", StringComparison.Ordinal))
        {
            parameter.ConstraintsList.Add(new TypeConstraint(Contract(hasSlot: shape != "abstract-bound", isInherited: shape.StartsWith("inherited", StringComparison.Ordinal))));
        }

        if(shape.EndsWith("conditional-method", StringComparison.Ordinal))
        {
            var method = DeclarationFragments.Method(type, "Only", h.Int);
            method.EnclosingConditions.Add(new TypeParameter("T", 0, type.Scope, type) { EnclosingParameter = parameter });
        }

        if(shape.StartsWith("unread", StringComparison.Ordinal))
        {
            type.Owe(MemberParts.Declarations);
        }

        Assert.Equal(isCopied, SharedBodies.IsCopied(type));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnOperatorIsCopied_WhereItDeclaresATypeParameter(bool isGeneric, bool isCopied)
    {
        var plus = new Operator(OperatorKind.Plus, h.Int, [], new MemberModifiers { IsStatic = true });

        if(isGeneric)
        {
            _ = DeclarationFragments.Parameter(plus, new Scope(null), "T");
        }

        Assert.Equal(isCopied, SharedBodies.IsCopied(plus));
    }

    [Theory]
    [InlineData("closed-over-it", false)]
    [InlineData("closed-over-its-associated-type", false)]
    [InlineData("closed-over-its-method's-associated-type", false)]
    [InlineData("closed-over-a-type-nested-in-its-type", false)]
    [InlineData("nested-in-a-closing-over-it", false)]
    [InlineData("declared-around-it", false)]
    [InlineData("closed-over-its-extension-block", false)]
    [InlineData("closed-over-something-else", true)]
    public void AParameterIsNotShared_WhereItsDeclarationNamesOrSitsInACopiedOne(string naming, bool isShared)
    {
        var copied = HandBuiltModel.Class("Copied<>");
        var item = new TypeParameter("U", 0, copied.Scope, copied);
        copied.TypeParametersList.Add(item);

        var owner = new ClassType("Owner<>", "Probe", new Scope(null), naming == "declared-around-it" ? copied : null, null);
        var block = new ExtensionBlock("self", "Probe", new ExtensionScope(null), declarationNode: null);
        var parameter = naming == "closed-over-its-extension-block" ? new TypeParameter("T", 0, block.Scope, null) : new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);

        if(naming == "closed-over-its-method's-associated-type")
        {
            parameter = Parameter("T");
        }

        var nested = new ClassType("Nested<>", "Probe", new Scope(null), owner, null);
        var contract = Contract(hasSlot: true, isInherited: false);

        var uses = naming switch
        {
            "closed-over-it" or "closed-over-its-extension-block" => Fills((item, parameter)),
            "closed-over-its-associated-type" or "closed-over-its-method's-associated-type" => Fills((item, new AssociatedType(parameter, contract.TypeSlotsList[0], contract, []))),
            "closed-over-a-type-nested-in-its-type" => Fills((item, new ConstructedType(nested, [h.Int]))),
            "nested-in-a-closing-over-it" => Fills() with { Names = [(copied, new ConstructedType(copied, [h.Int], new ConstructedType(owner, [parameter])))] },
            _ => Fills((item, h.Int)),
        };

        Assert.Equal(isShared, new SharedBodies(uses with { Copied = [copied] }).Holds(parameter));
    }

    [Theory]
    [InlineData("a-base-closed-with-unknown", false)]
    [InlineData("a-base-closed-with-a-parameter-closed-with-unknown", false)]
    [InlineData("a-base-closed-with-a-plain-type", true)]
    [InlineData("no-base-closed-with-unknown", true)]
    public void ABaseClosedWithUnknown_IsNotShared(string closing, bool isShared)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var held = new TypeParameter("T", 0, holder.Scope, holder);
        var passed = Parameter("U");
        var list = HandBuiltModel.Class("List<>");

        var uses = closing switch
        {
            "a-base-closed-with-a-plain-type" => Fills((held, new ConstructedType(list, [h.Int]))),
            "a-base-closed-with-a-parameter-closed-with-unknown" => Fills((held, new ConstructedType(list, [passed])), (passed, UnknownType.Instance)),
            _ => Fills((held, new ConstructedType(list, [UnknownType.Instance]))),
        };

        var bases = closing.StartsWith("no-base", StringComparison.Ordinal) ? new HashSet<object>() : [holder];

        Assert.Equal(isShared, new SharedBodies(uses with { Bases = bases }).Holds(held));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AReadOfACopiedBlocksProperty_PassesOnThatTheReaderIsCopied(bool isRead, bool isShared)
    {
        var block = new ExtensionBlock("self", "Probe", new ExtensionScope(null), declarationNode: null);
        var item = new TypeParameter("U", 0, block.Scope, null);
        block.TypeParametersList.Add(item);
        var property = new Property("Wide", h.Built.Interner.GetOrCreateUnionType([item, h.String]), new MemberModifiers()) { DeclaringBlock = block, Getter = new PropertyAccessor() };
        var reader = Parameter("T");
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("rows", reader));

        if(isRead)
        {
            h.Built.Model.GenericCalls.Record(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, "Extensions", property.Type)
            {
                Block = block,
                BlockClosing = TypeSubstitution.ForParameters([item], [reader]),
            });
        }

        Assert.Equal(isShared, SharedBodies.Of(h.Built.Model).Holds(reader));
    }

    private static SharedBodies.Uses Fills(params (TypeParameter, IMistType)[] fills)
    {
        return new SharedBodies.Uses(fills, []);
    }

    private static AbstractType Contract(bool hasSlot, bool isInherited)
    {
        var contract = new AbstractType("ISource", "Probe", new Scope(null), null, null);

        if(hasSlot)
        {
            contract.TypeSlotsList.Add(new TypeSlot("Item", 0, contract.Scope, contract));
        }

        var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.Add(contract);
        return isInherited ? derived : contract;
    }

    private TypeParameter Parameter(string name, Method? method = null)
    {
        return new TypeParameter(name, 0, new Scope(null), null)
        {
            DeclaringMethod = method ?? new Method("Of" + name, h.Built.Type("Void"), [], new MemberModifiers()),
        };
    }
}