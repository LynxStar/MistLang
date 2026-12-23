using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConformanceSlotDecisionTests
{
    private readonly DeclarationFragments fragment = new();

    [Fact]
    public void EveryUnfilledSlotIsReportedWithItsOwnSignature()
    {
        var contract = Contract();
        _ = DeclarationFragments.Method(contract, "Describe", Text);
        _ = DeclarationFragments.Method(contract, "Count", Integer, Integer);
        contract.PropertiesList.Add(new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() });
        contract.IndexersList.Add(new Indexer(Integer, [new Parameter("key", Integer)], DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() });
        Conformer().BaseAbstractTypes.Add(contract);

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.All(findings, finding => Assert.Equal("MIST0183", finding.Number.Value));
        Assert.Equal(
        [
            "'Thing' does not fill slot 'int Count(int)' of 'IContract': it declares no public member named 'Count'.",
            "'Thing' does not fill slot 'int this[int]' of 'IContract': it declares no public member named 'this[]'.",
            "'Thing' does not fill slot 'string Describe()' of 'IContract': it declares no public member named 'Describe'.",
            "'Thing' does not fill slot 'string Label' of 'IContract': it declares no public member named 'Label'.",
        ], findings.Select(finding => finding.Message).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true, "MIST0184", "its 'Label' has a different signature.")]
    [InlineData(false, "MIST0183", "it declares no public member named 'Label'.")]
    public void APropertyOfAnotherTypeIsReportedAsASignatureMismatchWhenPublic(bool isPublic, string code, string reason)
    {
        var contract = Contract();
        contract.PropertiesList.Add(new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() });
        var concrete = Conformer();
        concrete.BaseAbstractTypes.Add(contract);
        var modifiers = DeclarationFragments.Public with { Accessibility = isPublic ? Accessibility.Public : Accessibility.Private };
        concrete.PropertiesList.Add(new Property("Label", Integer, modifiers)
        {
            DeclaringType = concrete,
            Getter = new PropertyAccessor { IsAuto = true },
        });

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal(code, finding.Number.Value);
        Assert.Equal($"'Thing' does not fill slot 'string Label' of 'IContract': {reason}", finding.Message);
    }

    [Fact]
    public void ASecondWithBlockForOneAbstractIsRedundantAndItsSlotsAreNotJudgedAgain()
    {
        var contract = Contract();
        var describe = DeclarationFragments.Method(contract, "Describe", Text);
        var concrete = Conformer();
        var answer = DeclarationFragments.Method(concrete, "Text", Text);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [new MethodMapping(answer, describe, contract)], [], HandBuiltModel.Node(40)));
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [], [], HandBuiltModel.Node(50)));

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0190", finding.Number.Value);
        Assert.Equal(51, finding.Position().Start.Column);
        Assert.StartsWith("'Thing' already conforms to 'IContract', so this with block is redundant.", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Int32", "MIST0190")]
    [InlineData("String", "")]
    public void AWithBlockIsRedundantOnlyForTheClosingTheBaseListAlreadyNames(string closedBy, string expected)
    {
        var box = Contract("IBox");
        var element = DeclarationFragments.Parameter(box, box.Scope, "T");
        var get = DeclarationFragments.Method(box, "Get", element);
        var concrete = Conformer();
        concrete.BaseAbstractTypes.Add(fragment.Built.Interner.GetOrCreateConstructedType(box, [Integer]));
        _ = DeclarationFragments.Method(concrete, "Get", Integer);
        var read = DeclarationFragments.Method(concrete, "ReadText", Text);
        var closing = fragment.Built.Interner.GetOrCreateConstructedType(box, [fragment.Built.Type(closedBy)]);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, closing, "Refusal",
            closedBy == "String" ? [new MethodMapping(read, get, closing)] : [], [], HandBuiltModel.Node(40)));

        Assert.Equal(expected, string.Join(", ", fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value)));
    }

    [Fact]
    public void APropertySlotWhoseMappingTheBinderRefusedOwesNoUnansweredSlot()
    {
        var contract = Contract();
        contract.PropertiesList.Add(new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() });
        var concrete = Conformer();
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [], ["Label"], HandBuiltModel.Node(40)));

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void AStaticMemberOfAnAbstractIsNoSlot()
    {
        var contract = Contract();
        contract.MethodsList.Add(new Method("Make", Text, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = contract });
        contract.PropertiesList.Add(new Property("Count", Integer, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = contract, Getter = new PropertyAccessor() });
        Conformer().BaseAbstractTypes.Add(contract);

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void AStaticMemberOfTheConformerFillsNoInstanceSlot()
    {
        var contract = Contract();
        _ = DeclarationFragments.Method(contract, "Describe", Text);
        var concrete = Conformer();
        concrete.BaseAbstractTypes.Add(contract);
        concrete.MethodsList.Add(new Method("Describe", Text, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = concrete });

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Contains("'Thing' does not fill slot 'string Describe()' of 'IContract'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWithBlockLeavingASlotToAMemberOfAnotherSignatureReportsTheBlockNotTheMember()
    {
        var contract = Contract();
        _ = DeclarationFragments.Method(contract, "Describe", Text);
        var concrete = Conformer();
        _ = DeclarationFragments.Method(concrete, "Describe", Text, Integer);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [], [], HandBuiltModel.Node(40)));

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0189", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
        Assert.Contains("'Thing : IContract' leaves slot 'string Describe()' unanswered", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get", false)]
    [InlineData("set", false)]
    [InlineData("get", true)]
    [InlineData("set", true)]
    public void APropertyMissingAnAccessorNamesTheAnsweringMemberAndRequiredAccessor(string missing, bool mapped)
    {
        var contract = Contract();
        var slot = new Property("Label", Text, DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        contract.PropertiesList.Add(slot);
        var concrete = Conformer();
        var answer = new Property(mapped ? "Caption" : "Label", Text, DeclarationFragments.Public)
        {
            DeclaringType = concrete,
            Getter = missing == "get" ? null : new PropertyAccessor { IsAuto = true },
            Setter = missing == "set" ? null : new PropertyAccessor { IsAuto = true },
        };
        concrete.PropertiesList.Add(answer);
        if(mapped)
        {
            concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40)));
        }
        else
        {
            concrete.BaseAbstractTypes.Add(contract);
        }

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0188", finding.Number.Value);
        Assert.Equal($"'Thing.{answer.Name}' does not implement the '{missing}' accessor required by abstract type 'IContract'.", finding.Message);
    }

    [Theory]
    [InlineData("own", "MIST0188")]
    [InlineData("inherited", "MIST0188")]
    [InlineData("mapped", "")]
    [InlineData("mapped from a base", "MIST0188")]
    [InlineData("beside a mapping", "MIST0188")]
    public void APrivateSetterFillsASetSlotOnlyThroughAMappingOfTheConformersOwnProperty(string answered, string expected)
    {
        var contract = Contract();
        var slot = new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        var concrete = Conformer();
        var declarer = concrete;
        if(answered is "inherited" or "mapped from a base")
        {
            declarer = fragment.Class("Base");
            concrete.BaseType = declarer;
        }

        var answer = new Property("Label", Text, DeclarationFragments.Public)
        {
            DeclaringType = declarer,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Private },
        };
        declarer.PropertiesList.Add(answer);
        if(answered is "own" or "inherited")
        {
            concrete.BaseAbstractTypes.Add(contract);
        }
        else
        {
            concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal",
                answered == "beside a mapping" ? [] : [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40)));
        }

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(expected, string.Join(", ", findings.Select(finding => finding.Number.Value)));
        Assert.All(findings, finding => Assert.Equal("'Thing.Label' does not implement the 'set' accessor required by abstract type 'IContract'.", finding.Message));
    }

    [Theory]
    [InlineData(false, Accessibility.Protected, Accessibility.Public, "")]
    [InlineData(false, Accessibility.Public, Accessibility.Protected, "")]
    [InlineData(false, Accessibility.Public, Accessibility.Internal, "")]
    [InlineData(false, Accessibility.Public, Accessibility.Private, "MIST0188")]
    [InlineData(false, Accessibility.Private, Accessibility.Public, "MIST0188")]
    [InlineData(true, Accessibility.Public, Accessibility.Protected, "")]
    [InlineData(true, Accessibility.Public, Accessibility.Private, "MIST0188")]
    [InlineData(false, Accessibility.Public, Accessibility.Internal, "MIST0188", true)]
    [InlineData(true, Accessibility.Public, Accessibility.Internal, "MIST0188", true)]
    [InlineData(false, Accessibility.Public, Accessibility.Protected, "", true)]
    public void AMappedInheritedAccessorIsMissingOnlyWhereTheConformerCannotNameIt(
        bool structs, Accessibility getter, Accessibility setter, string expected, bool library = false)
    {
        var contract = Contract();
        var slot = new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        ConcreteType parent = structs ? fragment.Struct("Base") : fragment.Class("Base");
        ConcreteType concrete = structs ? fragment.Struct("Thing") : Conformer();
        concrete.BaseType = parent;
        parent.Assembly = library ? new MistAssembly("Library", MistAssemblyKind.Reference) : concrete.Assembly;
        var source = new Property("Title", Text, DeclarationFragments.Public)
        {
            DeclaringType = parent,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = getter },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = setter },
        };
        parent.PropertiesList.Add(source);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [new PropertyMapping(source, slot, contract)], [], HandBuiltModel.Node(40)));

        Assert.Equal(expected, string.Join(", ", fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value)));
    }

    [Theory]
    [InlineData("a base", false, false, "")]
    [InlineData("a base", true, false, "")]
    [InlineData("a base", false, true, "MIST0188")]
    [InlineData("the conformer", true, true, "")]
    public void APrivateSetterAMappingAlreadyReachesFillsTheSlotOfAnAbstractListedAgain(
        string mapper, bool throughChild, bool declares, string expected)
    {
        var contract = Contract();
        var slot = new Property("Label", Text, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        var child = Contract("IChild");
        child.BaseAbstractTypes.Add(contract);
        var parent = fragment.Class("Base");
        parent.PropertiesList.Add(label(parent));
        var concrete = Conformer();
        concrete.BaseType = parent;
        concrete.BaseAbstractTypes.Add(throughChild ? child : contract);
        if(declares)
        {
            concrete.PropertiesList.Add(label(concrete));
        }

        var mapped = mapper == "a base" ? parent : concrete;
        mapped.ConformancesList.Add(new ConformanceDeclaration(mapped, contract, "Refusal",
            [new PropertyMapping(mapped.PropertiesList[0], slot, contract)], [], HandBuiltModel.Node(40)));

        Assert.Equal(expected, string.Join(", ", fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value)));

        Property label(ClassType declarer)
        {
            return new Property("Label", Text, DeclarationFragments.Public)
            {
                DeclaringType = declarer,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Private },
            };
        }
    }

    [Theory]
    [InlineData(true, "MIST0188")]
    [InlineData(false, "")]
    public void APrivateIndexerSetterFillsNoSetSlot(bool slotSets, string expected)
    {
        var contract = Contract();
        contract.IndexersList.Add(new Indexer(Text, [new Parameter("at", Integer)], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor(),
            Setter = slotSets ? new PropertyAccessor() : null,
        });
        var concrete = Conformer();
        concrete.BaseAbstractTypes.Add(contract);
        concrete.IndexersList.Add(new Indexer(Text, [new Parameter("at", Integer)], DeclarationFragments.Public)
        {
            DeclaringType = concrete,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Private },
        });

        Assert.Equal(expected, string.Join(", ", fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value)));
    }

    [Theory]
    [InlineData(Accessibility.Private, Accessibility.Public, false, new[] { "get" })]
    [InlineData(Accessibility.Public, Accessibility.Protected, false, new[] { "set" })]
    [InlineData(Accessibility.Public, Accessibility.Public, false, new string[0])]
    [InlineData(Accessibility.Private, Accessibility.Private, true, new string[0])]
    public void AnAccessorNarrowerThanItsPropertyAnswersASlotOnlyWhenForwarded(Accessibility getter, Accessibility setter, bool forwarded, string[] missing)
    {
        Assert.Equal(missing, ConformanceAnalyzer.MissingAccessors(
            new PropertyAccessor(), new PropertyAccessor(),
            new PropertyAccessor { Accessibility = getter }, new PropertyAccessor { Accessibility = setter }, _ => forwarded, () => false));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void APrivateSetterIsReportedAgainstASettableSlotUnlessTheConformanceMapsIt(bool mapped, int refusals)
    {
        var contract = Contract();
        var slot = new Property("Label", Text, DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        contract.PropertiesList.Add(slot);
        var concrete = Conformer();
        var answer = new Property("Label", Text, DeclarationFragments.Public)
        {
            DeclaringType = concrete,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Private },
        };
        concrete.PropertiesList.Add(answer);
        if(mapped)
        {
            concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40)));
        }
        else
        {
            concrete.BaseAbstractTypes.Add(contract);
        }

        Assert.Equal(Enumerable.Repeat("MIST0188", refusals), fragment.Run(new ConformanceAnalyzer()).Select(finding => finding.Number.Value));
    }

    [Fact]
    public void AMappedMemberThatDoesNotReturnOwnedIsNamedAndReportedWhereItIsDeclared()
    {
        var engine = fragment.Class("Engine");
        var contract = Contract("IMaker");
        var make = new Method("Make", engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = contract };
        contract.MethodsList.Add(make);
        var concrete = Conformer();
        var build = DeclarationFragments.Method(concrete, "Build", engine);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal", [new MethodMapping(build, make, contract)], [], HandBuiltModel.Node(40)));

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0186", finding.Number.Value);
        Assert.Equal(21, finding.Position().Start.Column);
        Assert.StartsWith("'Thing' does not fill slot 'owned Engine Make()' of 'IMaker': its 'Build' does not return owned", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorConstraintTheSlotDoesNotPromiseIsSpelledAsWritten()
    {
        var contract = Contract();
        var slot = DeclarationFragments.Method(contract, "Make", Integer);
        _ = DeclarationFragments.Parameter(slot, contract.Scope, "T");
        var concrete = Conformer();
        concrete.BaseAbstractTypes.Add(contract);
        var filler = DeclarationFragments.Method(concrete, "Make", Integer);
        DeclarationFragments.Parameter(filler, concrete.Scope, "U").ConstraintsList.Add(new ConstructorConstraint([Integer, Text]));

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));

        Assert.Equal("MIST0185", finding.Number.Value);
        Assert.Contains("its 'Make' requires 'new(int, string)' of type parameter 'U'", finding.Message, StringComparison.Ordinal);
    }

    private IMistType Integer => fragment.Built.Type("Int32");

    private IMistType Text => fragment.Built.Type("String");

    private AbstractType Contract(string name = "IContract")
    {
        return fragment.Abstract(name);
    }

    private ClassType Conformer()
    {
        return fragment.Class("Thing");
    }
}