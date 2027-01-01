using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ConformanceInitAccessorTests
{
    private readonly DeclarationFragments fragment = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("plain", false, Accessibility.Public, true, new[] { "set" })]
    [InlineData("qualified", true, Accessibility.Public, true, new[] { "set" })]
    [InlineData("qualified", true, Accessibility.Private, true, new[] { "set" })]
    [InlineData("plain", false, Accessibility.Public, false, new string[0])]
    [InlineData("qualified", true, Accessibility.Public, false, new string[0])]
    public void AnInitAccessorDoesNotAnswerASetSlot(string member, bool forwarded, Accessibility access, bool init, string[] missing)
    {
        Assert.True(missing.SequenceEqual(ConformanceAnalyzer.MissingAccessors(
            new PropertyAccessor(), new PropertyAccessor(),
            new PropertyAccessor(), new PropertyAccessor { IsInit = init, Accessibility = access }, _ => forwarded, () => false)), member);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AnInitSlotAndAGetOnlySlotTakeEitherSetter(bool slotInitialises, bool init)
    {
        var slotSetter = slotInitialises ? new PropertyAccessor { IsInit = true } : null;

        Assert.Empty(ConformanceAnalyzer.MissingAccessors(
            new PropertyAccessor(), slotSetter, new PropertyAccessor(), new PropertyAccessor { IsInit = init }, _ => false, () => false));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASetSuppliedElsewhereLeavesNothingMissing()
    {
        Assert.Empty(ConformanceAnalyzer.MissingAccessors(
            new PropertyAccessor(), new PropertyAccessor(), new PropertyAccessor(), new PropertyAccessor { IsInit = true }, _ => false, () => true));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("class", "nothing", false)]
    [InlineData("class", "a base mapping", true)]
    [InlineData("class", "another mapping of its own", true)]
    [InlineData("class", "a native base", true)]
    [InlineData("class", "this mapping", false)]
    [InlineData("class", "this mapping of an inherited property", false)]
    [InlineData("class", "a base's qualified member", true)]
    [InlineData("class", "its own qualified member", false)]
    [InlineData("struct", "a base mapping", false)]
    [InlineData("struct", "another mapping of its own", true)]
    [InlineData("struct", "this mapping", false)]
    [InlineData("struct", "this mapping of an inherited property", true)]
    [InlineData("readonly struct", "this mapping of an inherited property", false)]
    public void ASetIsSuppliedElsewhereOnlyWhereTheEmittedTypeStillHasOne(string kind, string supplier, bool expected)
    {
        var contract = fragment.Abstract("IContract");
        var slot = Property(contract, "Label", init: false);
        var parent = Type(kind, "Base", supplier == "a native base");
        var thing = Type(kind, "Thing", native: false);
        thing.BaseType = parent;
        var inherited = supplier is "this mapping of an inherited property" or "a base's qualified member";
        var answer = Property(inherited ? parent : thing, "Label", init: true, supplier.Contains("qualified") ? contract : null);
        var own = new ConformanceDeclaration(thing, contract, "Refusal", [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40));

        switch(supplier)
        {
            case "a native base":
                parent.BaseAbstractTypes.Add(contract);
                break;
            case "a base mapping":
                Map(parent, contract, slot);
                break;
            case "another mapping of its own":
                Map(thing, contract, slot);
                break;
            default:
                break;
        }

        Assert.Equal(expected, ConformanceAnswers.SetsElsewhere(thing, contract, new(slot), answer, supplier.StartsWith("this mapping") ? own : null));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("class", "plain", "the slot", true)]
    [InlineData("struct", "plain", "the slot", true)]
    [InlineData("class", "plain", "nothing", false)]
    [InlineData("class", "plain", "a derived interface", true)]
    [InlineData("class", "plain", "a derived interface of another conformance", true)]
    [InlineData("class", "plain", "a derived interface of the base", true)]
    [InlineData("class", "plain", "a derived interface not reached", false)]
    [InlineData("class", "plain", "the slot, withdrawn", false)]
    [InlineData("class", "plain", "two derived interfaces", false)]
    [InlineData("class", "qualified", "the slot", false)]
    [InlineData("class", "mapped", "the slot", false)]
    public void AnInterfacesDefaultSetSuppliesOnlyAPlainProperty(string kind, string member, string supplier, bool expected)
    {
        var contract = fragment.Abstract("IContract");
        var slot = Property(contract, "Label", init: false, body: supplier.StartsWith("the slot"));
        var parent = Type(kind, "Base", native: false);
        var thing = Type(kind, "Thing", native: false);
        thing.BaseType = parent;
        thing.BaseAbstractTypes.Add(contract);
        var answer = Property(thing, "Label", init: true, member == "qualified" ? contract : null);
        var own = new ConformanceDeclaration(thing, contract, "Refusal", [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40));

        switch(supplier)
        {
            case "a derived interface":
                thing.BaseAbstractTypes.Add(Restating("IDerived", contract, slot, withdrawn: false));
                break;
            case "a derived interface of another conformance":
                thing.ConformancesList.Add(new ConformanceDeclaration(
                    thing, Restating("IDerived", contract, slot, withdrawn: false), "Refusal", [], [], HandBuiltModel.Node(41)));
                break;
            case "a derived interface of the base":
                parent.BaseAbstractTypes.Add(Restating("IDerived", contract, slot, withdrawn: false));
                break;
            case "a derived interface not reached":
                _ = Restating("IDerived", contract, slot, withdrawn: false);
                break;
            case "the slot, withdrawn":
                thing.BaseAbstractTypes.Add(Restating("IDerived", contract, slot, withdrawn: true));
                break;
            case "two derived interfaces":
                thing.BaseAbstractTypes.Add(Restating("ILeft", contract, slot, withdrawn: false));
                thing.BaseAbstractTypes.Add(Restating("IRight", contract, slot, withdrawn: false));
                break;
            default:
                break;
        }

        Assert.Equal(expected, ConformanceAnswers.SetsElsewhere(thing, contract, new(slot), answer, member == "mapped" ? own : null));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AMissingAccessorIsReportedAtTheMemberThatLacksIt(bool indexer)
    {
        var contract = fragment.Abstract("IContract");
        var thing = fragment.Class("Thing");
        thing.BaseAbstractTypes.Add(contract);
        var at = HandBuiltModel.Node(70, "member.mist");
        if(indexer)
        {
            contract.IndexersList.Add(Indexer(contract, new PropertyAccessor(), at: null));
            thing.IndexersList.Add(Indexer(thing, setter: null, at));
        }
        else
        {
            _ = Property(contract, "Label", init: false);
            _ = Property(thing, "Label", init: true, at: at);
        }

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0188", finding.Number.Value);
        Assert.Equal("member.mist", finding.Location.Path);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("readonly struct", false, "set", true, true)]
    [InlineData("readonly struct", true, "set", true, true)]
    [InlineData("readonly struct", false, "set", false, false)]
    [InlineData("readonly struct", true, "set", false, false)]
    [InlineData("readonly struct", false, "get", true, false)]
    [InlineData("readonly struct", true, "get", true, false)]
    [InlineData("struct", false, "set", true, false)]
    [InlineData("struct", true, "set", true, false)]
    [InlineData("class", false, "set", true, false)]
    public void AReadonlyStructsAutomaticSetterDoesNotAnswerASetSlot(string kind, bool isInherited, string required, bool isAuto, bool refused)
    {
        var contract = fragment.Abstract("IContract");
        contract.PropertiesList.Add(Automatic(contract, required == "set" ? new PropertyAccessor { IsAuto = true } : null));
        var thing = Type(kind, "Thing", native: false);
        var declaring = isInherited ? fragment.Struct("Base") : thing;
        declaring.BaseAbstractTypes.Add(contract);
        thing.BaseType = isInherited ? declaring : null;
        declaring.PropertiesList.Add(Automatic(declaring, new PropertyAccessor { IsAuto = isAuto, Body = isAuto ? null : HandBuiltModel.Block() }));

        Assert.Equal(refused ? ["MIST0188"] : [], fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("readonly struct", false, "assigns", true)]
    [InlineData("readonly struct", false, "compounds", true)]
    [InlineData("readonly struct", false, "set-only", true)]
    [InlineData("readonly struct", false, "reads", false)]
    [InlineData("readonly struct", true, "assigns", false)]
    [InlineData("readonly struct", true, "set-only", false)]
    [InlineData("struct", false, "assigns", false)]
    [InlineData("struct", false, "set-only", false)]
    public void AReadonlyStructsOwnSetterThatStoresTheValueDoesNotAnswerASetSlot(string kind, bool isInherited, string setter, bool refused)
    {
        var text = fragment.Built.Type("String");
        var contract = fragment.Abstract("IContract");
        contract.PropertiesList.Add(new Property("Label", text, DeclarationFragments.Public) { DeclaringType = contract, Setter = new PropertyAccessor { IsAuto = true } });
        var thing = Type(kind, "Thing", native: false);
        var declaring = isInherited ? fragment.Struct("Base") : thing;
        declaring.BaseAbstractTypes.Add(contract);
        thing.BaseType = isInherited ? declaring : null;
        var body = HandBuiltModel.Block();
        var property = new Property("Label", text, DeclarationFragments.Public)
        {
            DeclaringType = declaring,
            Getter = setter == "set-only" ? null : new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = setter == "set-only", Body = setter == "set-only" ? null : body },
        };
        var stored = new BackingFieldReferenceExpression(HandBuiltModel.Node(), property);
        var value = HandBuiltModel.Literal(text);
        body.Statements = [new ExpressionStatement(setter switch
        {
            "assigns" => new AssignmentExpression(HandBuiltModel.Node(), stored, value, text),
            "compounds" => new CompoundAssignmentExpression(HandBuiltModel.Node(), stored, BinaryOperatorKind.Add, value, text, null, IncrementForm.None),
            _ => stored,
        })];
        declaring.PropertiesList.Add(property);

        Assert.Equal(refused ? ["MIST0188"] : [], fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value));
    }

    private Property Automatic(MemberType owner, PropertyAccessor? setter)
    {
        return new Property("Label", fragment.Built.Type("String"), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        };
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("nothing", 1)]
    [InlineData("a native base", 0)]
    [InlineData("a native base below the indexer's", 0)]
    [InlineData("the slot", 0)]
    [InlineData("a derived interface", 0)]
    [InlineData("a derived interface, withdrawn", 1)]
    public void AnInheritedInitIndexerLeavesASetSlotToWhateverElseSuppliesIt(string supplier, int refusals)
    {
        var contract = fragment.Abstract("IContract");
        var slot = Indexer(contract, new PropertyAccessor { HasNativeBody = supplier == "the slot" }, at: null);
        contract.IndexersList.Add(slot);
        var root = Type("class", "Root", native: true);
        var parent = Type("class", "Base", native: true);
        parent.BaseType = root;
        var thing = fragment.Class("Thing");
        thing.BaseType = parent;
        thing.BaseAbstractTypes.Add(contract);
        var holder = supplier == "a native base below the indexer's" ? root : parent;
        holder.IndexersList.Add(Indexer(holder, new PropertyAccessor { IsInit = true }, at: null));

        if(supplier.StartsWith("a native base"))
        {
            parent.BaseAbstractTypes.Add(contract);
        }
        else if(supplier.StartsWith("a derived interface"))
        {
            var derived = fragment.Abstract("IDerived");
            derived.BaseAbstractTypes.Add(contract);
            derived.NativeIndexerSetterOverridesList.Add((contract, slot, supplier.EndsWith("withdrawn")));
            thing.BaseAbstractTypes.Add(derived);
        }

        var findings = fragment.Run(new ConformanceAnalyzer()).Where(finding => finding.Number.Value == "MIST0188");

        Assert.Equal(refusals, findings.Count());
    }

    private ConcreteType Type(string kind, string name, bool native)
    {
        ConcreteType type = kind == "class" ? fragment.Class(name) : fragment.Struct(name);
        type.Modifiers = type.Modifiers with { IsReadonly = kind == "readonly struct" };
        if(native)
        {
            type.Assembly = new MistAssembly("Native", MistAssemblyKind.Ambient);
        }

        return type;
    }

    private void Map(ConcreteType owner, AbstractType contract, Property slot)
    {
        var source = Property(owner, "Held", init: false);
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, contract, "Refusal", [new PropertyMapping(source, slot, contract)], [], HandBuiltModel.Node(40)));
    }

    private AbstractType Restating(string name, AbstractType contract, Property slot, bool withdrawn)
    {
        var derived = fragment.Abstract(name);
        derived.BaseAbstractTypes.Add(contract);
        derived.NativeSetterOverridesList.Add((contract, slot, withdrawn));
        return derived;
    }

    private Property Property(
        MemberType owner, string name, bool init, AbstractType? closing = null, Storm.Runtime.SyntaxNode? at = null, bool body = false)
    {
        var property = new Property(name, fragment.Built.Type("String"), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            DeclarationNode = at,
            ImplementedClosing = closing,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor { IsInit = init, HasNativeBody = body },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private Indexer Indexer(MemberType owner, PropertyAccessor? setter, Storm.Runtime.SyntaxNode? at)
    {
        return new Indexer(fragment.Built.Type("String"), [new Parameter("at", fragment.Built.Type("String"))], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            DeclarationNode = at,
            Getter = new PropertyAccessor(),
            Setter = setter,
        };
    }
}