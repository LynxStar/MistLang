using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

public sealed class UnionSpecializationTests
{
    private UnionSpecializationDeclarations Declarations => field ??= new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Pair", true)]
    [InlineData("Slot", true)]
    [InlineData("Unused", true)]
    [InlineData("Caller", true)]
    [InlineData("LeaseSlot", true)]
    [InlineData("Cell", false)]
    [InlineData("ValueSlot", false)]
    [InlineData("RefSlot", false)]
    public void ATypeIsSpecializedExactlyWhenItWritesAUnionNoCSharpGenericCanSpell(string type, bool expected)
    {
        using var specialization = Declarations.Enter();

        Assert.Equal(expected, UnionSpecialization.Specializes(Declarations.Definition(type)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EveryInstantiationTheProgramReachesIsAnInstance_IncludingThroughSubstitution()
    {
        using var specialization = Declarations.Enter();

        Assert.Equal(
            ["Pair<int, int>", "Pair<int, string>", "Pair<string, int>"],
            UnionSpecialization.InstancesOf(Declarations.Definition("Pair")).Select(TypeDisplay.Mist).Order());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnusedDeclarationHasNoInstanceToEmit()
    {
        using var specialization = Declarations.Enter();

        Assert.Empty(UnionSpecialization.InstancesOf(Declarations.Definition("Unused")));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Lifted<int>", "Take\u01C0K_s_b_svoid(int? key)")]
    [InlineData("Lifted<int>", "Take\u01C0int_s_b_svoid(int? number)")]
    [InlineData("Lifted<string>", "Take\u01C0K_s_b_svoid(string? key)")]
    [InlineData("Lifted<string>", "Take\u01C0int_s_b_svoid(int? number)")]
    public void OverloadsAnInstanceMakesIdenticalAreNamedApart_AtEveryInstance(string instance, string expected)
    {
        Assert.Contains(expected, Declarations.EmitInstance(instance), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Derived<int>", "this.Take\u01C0K_s_b_svoid(key)")]
    [InlineData("Via<int>", "derived.Take\u01C0int_s_b_svoid(3)")]
    public void ACallThroughADerivedReceiverIsNamedAtTheBaseConstructionItReaches(string instance, string expected)
    {
        Assert.Contains(expected, Declarations.EmitInstance(instance), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Constrained", "Lifted__Standard_Int32", "Take\u01C0int_s_b_svoid")]
    [InlineData("DerivedConstraint", "Derived__Standard_Int32", "Take\u01C0int_s_b_svoid")]
    [InlineData("NonCollidingConstraint", "Lifted__Standard_String", "Take\u01C0int_s_b_svoid")]
    public void ACallThroughAClassConstraintNamesTheSelectedOverload(string owner, string constraint, string overload)
    {
        var emitted = Declarations.EmitType(owner);

        Assert.Contains($"where X : Probe.{constraint}", emitted, StringComparison.Ordinal);
        Assert.Contains($"return item.{overload}(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("TransitiveConstraint", "item.Take\u01C0int_s_b_svoid(3)")]
    [InlineData("OptionalReceiver", "item?.Take\u01C0int_s_b_svoid(3)")]
    public void ACallKeepsTheOverloadNameThroughAnIndirectReceiver(string owner, string call)
    {
        Assert.Contains(call, Declarations.EmitType(owner), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMethodGroupOfACoincidingPairIsNamedForTheOverloadMistChose_WhereverItWasChosen()
    {
        Assert.Contains("lifted.Take\u01C0int_s_b_svoid;", Declarations.EmitType("Chooser"), StringComparison.Ordinal);
        Assert.Contains("lifted.Take\u01C0K_s_b_svoid;", Declarations.EmitInstance("Valued<int>"), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Filler<int>", "public int Take(int? key)")]
    [InlineData("Filler<int>", "public int Take\u01C0int_s_b_svoid(int? number)")]
    public void TheOverloadAnsweringAnAbstractSlotKeepsItsName_AndOnlyItsSiblingIsRenamed(string instance, string expected)
    {
        Assert.Contains(expected, Declarations.EmitInstance(instance), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInstanceIsDeclaredUnderItsOwnNameWithNoTypeParameters()
    {
        Assert.Contains(
            "public class Pair__Standard_String__Standard_Int32",
            UnionSpecializationDeclarations.EmitReversedPair(),
            StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Pick", "bool, int")]
    [InlineData("UseSlot", "int")]
    [InlineData("Pick", "long, string")]
    public void AGenericMethodIsSpecializedPerCall_IncludingOneReachedThroughAGenericCaller(
        string method, string arguments)
    {
        using var specialization = Declarations.Enter();

        var declared = Declarations.Definition("Api").MethodsList.Single(m => m.Name == method);

        Assert.Contains(
            arguments,
            UnionSpecialization.InstancesOf(declared).Select(instance => string.Join(", ", instance.Select(TypeDisplay.Mist))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Runner", "Run")]
    [InlineData("Overriding", "Run")]
    [InlineData("Overriding", "Fallback")]
    [InlineData("Qualified", "Run")]
    [InlineData("Mapped", "Go")]
    public void ACallThroughAnAbstractAdmitsTheSameInstanceForTheMemberThatAnswersIt(string type, string method)
    {
        using var specialization = Declarations.Enter();

        var answer = Declarations.Definition(type).MethodsList.Single(m => m.Name == method);

        Assert.Equal("int", TypeDisplay.Mist(Assert.Single(Assert.Single(UnionSpecialization.InstancesOf(answer)))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Runner", "public int Fallback__Standard_Int32(Union_Int32_String value)")]
    [InlineData("Qualified", "int Probe.IRun.Run__Standard_Int32(Union_Int32_String value) => this.__Run_Qualified0__Standard_Int32(value);")]
    [InlineData("Mapped", "int Probe.IRun.Run__Standard_Int32(Union_Int32_String value) => this.Go__Standard_Int32(value);")]
    public void AConformerWritesEachInstanceOfAnAbstractsMemberItRestatesOrForwards(string type, string expected)
    {
        var lines = Lines(Declarations.EmitType(type)).ToList();

        Assert.Contains(expected, lines);
        Assert.DoesNotContain(lines, line => line.Contains("<T>", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("new()")]
    [InlineData("default")]
    public void ACallNamingAnInstancePassesNoneOfTheHiddenArgumentsItsDeclarationDrops(string constraint)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        var generic = declarations.Helper();
        foreach(var method in new[] { declarations.Splitting, declarations.Slot, generic })
        {
            method.TypeParametersList[0].ConstraintsList.Add(constraint == "default" ? new KeywordConstraint(TypeParameterConstraintKind.Default) : new ConstructorConstraint([]));
        }

        declarations.Call(declarations.Splitting, declarations.Integer);

        using(declarations.Enter())
        {
            _ = Assert.Single(DefaultWitnesses.MethodArguments(generic, [declarations.Integer], generic.DeclaringType));
            Assert.Empty(DefaultWitnesses.MethodArguments(declarations.Splitting, [declarations.Integer], declarations.Splitting.DeclaringType));
            using var instance = UnionSpecialization.For(declarations.Splitting, [declarations.Integer]);
            Assert.Equal("value", MethodEmitter.ForwardingArguments(declarations.Splitting));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInstanceCalledThroughAClassStaysOffTheAbstractAndItsOtherConformers()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        declarations.Call(declarations.Splitting, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);

        using(declarations.Enter())
        {
            Assert.Equal(["Hidden", "int"], Instances(declarations.Splitting));
            Assert.Equal(["int"], Instances(declarations.Slot));
            Assert.Equal(["int"], Instances(declarations.Sibling));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAbstractDeclaresACopyLessVisibleThanItselfAsInternal()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        declarations.Call(declarations.Slot, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);

        var emitted = declarations.Emit(declarations.Contract);

        Assert.Contains("\n    int Run__Standard_Int32(", emitted.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("\n    internal int Run__Probe_Hidden(", emitted.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("its own member", "internal int Run__Probe_Hidden(")]
    [InlineData("the default", "internal int Run__Probe_Hidden(")]
    [InlineData("the default on a struct", "internal int Run__Probe_Hidden(")]
    [InlineData("a member qualified by the abstract", "internal int __Run")]
    [InlineData("a member a with block names", "private protected int __conformance")]
    public void AConformerAnswersACopyLessVisibleThanItselfExplicitly(string answer, string declared)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        ConcreteType conformer = answer switch
        {
            "its own member" => (ClassType)declarations.Sibling.DeclaringType!,
            "the default" => declarations.Implementing("Taking", Accessibility.Public),
            "the default on a struct" => declarations.ImplementingStruct("Taking"),
            "a member qualified by the abstract" => declarations.Qualifying("Taking"),
            _ => declarations.Mapping("Taking"),
        };
        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Hidden);

        var emitted = declarations.Emit(conformer);

        Assert.Contains(declared, emitted, StringComparison.Ordinal);
        Assert.Contains("int Probe.IRun.Run__Probe_Hidden(Probe.Hidden value) => this.", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("public int Run", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADerivedStructNamesEachCopyOfTheDefaultItTakesAndCallsItByThatName()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        var conformer = declarations.StructDerivingFrom(declarations.ImplementingStruct("Taking"), "Deriving");
        declarations.DefaultCallingSlot("Go");
        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Hidden);

        var lines = Lines(declarations.Emit(conformer)).ToList();

        var copies = new[] { "Standard_Int32(int value)", "Probe_Hidden(Probe.Hidden value)" }
            .Select(copy => Assert.Single(lines, line => line.Contains("__mistDefault", StringComparison.Ordinal) && line.EndsWith($"__{copy}", StringComparison.Ordinal))).ToList();
        var called = copies[0].Split(' ').Single(word => word.StartsWith("__mistDefault", StringComparison.Ordinal));
        _ = Assert.Single(lines, line => line.StartsWith("return", StringComparison.Ordinal) && line.Contains(called.Replace("(int", "(5", StringComparison.Ordinal), StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, "Go")]
    [InlineData(true, false, "Go")]
    [InlineData(true, true, "Run")]
    public void AStructAnswersARestrictedCopyByItsBasesMappingUnlessItListsTheAbstractAgainAndFillsTheSlot(bool listed, bool fills, string answer)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        var conformer = declarations.StructDerivingFrom(declarations.MappingStruct("Taking", fills: !fills), "Deriving");
        if(fills)
        {
            declarations.Fill(conformer);
        }

        if(listed)
        {
            conformer.BaseAbstractTypes.Add(declarations.Contract);
        }

        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Hidden);

        var bridge = Assert.Single(Lines(declarations.Emit(conformer)), line => line.StartsWith("int Probe.IRun.Run__Probe_Hidden(", StringComparison.Ordinal));

        Assert.Contains($"=> this.{answer}", bridge, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AMemberAWithBlockMapsOntoAClosedAbstractAnswersEachCopy(bool lent, bool restricted)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        var conformer = declarations.MappingOntoClosed("Taking", restricted ? declarations.Hidden : declarations.Integer, lent);
        var copy = restricted ? "Run__Probe_Hidden" : "Run__Standard_Int32";

        var lines = Lines(declarations.Emit(conformer)).ToList();

        _ = Assert.Single(lines, line => line.StartsWith($"int Probe.IKeyed<int>.{copy}(", StringComparison.Ordinal)
            && line.Contains($"this.{copy}(", StringComparison.Ordinal));
        _ = Assert.Single(lines, line => line.Contains("int __conformance", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("<T>", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AConformerAnswersACopyItCannotDeclarePublicThroughAForwarder(bool isInternal, bool forwarded)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        declarations.Call(declarations.Slot, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);
        var answer = isInternal ? declarations.Splitting : declarations.Sibling;

        var emitted = declarations.Emit(answer.DeclaringType!);

        Assert.Contains($"{(forwarded ? "internal" : "public")} int Run__Probe_Hidden(", emitted, StringComparison.Ordinal);
        Assert.Equal(forwarded, emitted.Contains("IRun.Run__Probe_Hidden(", StringComparison.Ordinal));
        Assert.DoesNotContain("IRun.Run__Standard_Int32(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMemberThatAwaitsCompletesForEachCopyOfTheSlotItAnswers()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        declarations.DropTaskIn(declarations.Splitting);
        declarations.Call(declarations.Slot, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);

        var bridges = Lines(declarations.Emit(declarations.Splitting.DeclaringType!)).Where(line => line.Contains("Probe.IRun.", StringComparison.Ordinal)).ToList();

        foreach(var copy in new[] { "Run__Probe_Hidden", "Run__Standard_Int32" })
        {
            _ = Assert.Single(bridges, line => line.StartsWith($"int Probe.IRun.{copy}(", StringComparison.Ordinal)
                && line.EndsWith($"=> this.{copy}(value).GetAwaiter().GetResult();", StringComparison.Ordinal));
        }

        Assert.Equal(2, bridges.Count);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AQualifiedMembersCopyIsNoMoreVisibleThanTheTypeThatClosesIt(bool isStruct)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        MemberType owner = isStruct ? declarations.DeclareStruct("Answering") : declarations.Declare("Answering", Accessibility.Public);
        _ = declarations.Qualified(owner);
        declarations.Call(declarations.Slot, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);

        var emitted = declarations.Emit(owner);

        var modifier = isStruct ? "readonly " : "";
        Assert.Contains($"internal {modifier}int __Run_Answering0__Probe_Hidden(", emitted, StringComparison.Ordinal);
        Assert.Contains($"public {modifier}int __Run_Answering0__Standard_Int32(", emitted, StringComparison.Ordinal);
        Assert.Contains("IRun.Run__Probe_Hidden(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCompletedFormOfAQualifiedMembersCopyIsNoMoreVisibleThanTheCopy(bool isStruct)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: false);
        MemberType owner = isStruct ? declarations.DeclareStruct("Answering") : declarations.Declare("Answering", Accessibility.Public);
        declarations.DropTaskIn(declarations.Qualified(owner));
        declarations.Call(declarations.Slot, declarations.Hidden);
        declarations.Call(declarations.Slot, declarations.Integer);

        var emitted = declarations.Emit(owner);

        Assert.Matches(@"internal (readonly )?int __Run_Answering0\u01C0Completed__Probe_Hidden\(", emitted);
        Assert.Matches(@"public (readonly )?int __Run_Answering0\u01C0Completed__Standard_Int32\(", emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("called", true)]
    [InlineData("called through a generic helper", true)]
    [InlineData("not called", false)]
    [InlineData("called with an internal type", true)]
    [InlineData("called through a helper with an internal type", true)]
    [InlineData("called with a compiled type", false)]
    [InlineData("called through a helper with a compiled type", false)]
    [InlineData("called with a growing argument", false)]
    public void ADefaultBodiedSlotJoinsTheMemberThatWritesTheUnionOnlyWhenEveryCopyCanBeWritten(string use, bool joined)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        declarations.Call(declarations.Splitting, declarations.Integer);
        switch(use)
        {
            case "called":
                declarations.Call(declarations.Slot, declarations.Integer);
                break;
            case "called with an internal type":
                declarations.Call(declarations.Slot, declarations.Hidden);
                break;
            case "called with a compiled type":
                declarations.Call(declarations.Slot, declarations.Compiled);
                break;
            case "called with a growing argument":
                declarations.Call(declarations.Slot, declarations.Integer);
                declarations.CallGrowing(declarations.Slot);
                break;
            case "not called":
                break;
            default:
                var helper = declarations.Helper();
                declarations.Call(declarations.Slot, helper.TypeParametersList[0]);
                declarations.Call(helper, use.EndsWith("internal type", StringComparison.Ordinal) ? declarations.Hidden
                    : use.EndsWith("compiled type", StringComparison.Ordinal) ? declarations.Compiled : declarations.Integer);
                break;
        }

        using var specialization = declarations.Enter();

        Assert.True(UnionSpecialization.Specializes(declarations.Splitting));
        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Slot));
        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Sibling));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Internal, "directly", true)]
    [InlineData(Accessibility.Public, "directly", false)]
    [InlineData(Accessibility.Internal, "from another default", true)]
    [InlineData(Accessibility.Public, "from another default", false)]
    public void ADefaultBodiedSlotJoinsOnlyWhenEveryConformerTakingADefaultCanWriteTheCopies(Accessibility access, string called, bool joined)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true, Accessibility.Internal);
        declarations.Call(declarations.Splitting, declarations.Integer);
        if(called == "directly")
        {
            _ = declarations.Implementing("Taking", access);
            declarations.Call(declarations.Slot, declarations.Compiled);
        }
        else
        {
            var caller = declarations.DefaultTakenBy("Taking", access);
            declarations.Call(declarations.Slot, caller.TypeParametersList[0]);
            declarations.Call(caller, declarations.Compiled);
        }

        using var specialization = declarations.Enter();

        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Slot));
        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Sibling));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "with a public type", true)]
    [InlineData(false, "with a public type", true)]
    [InlineData(true, "with an internal type", true)]
    [InlineData(false, "with an internal type", true)]
    [InlineData(true, "with a compiled type", false)]
    [InlineData(false, "with a compiled type", false)]
    [InlineData(true, "with a growing argument", false)]
    [InlineData(false, "with a growing argument", false)]
    [InlineData(true, "while its other member takes a compiled type", false)]
    [InlineData(false, "while its other member takes a compiled type", false)]
    public void SlotsSharingAMemberJoinTogetherOrNotAtAll(bool defaulted, string called, bool joined)
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        var second = declarations.SecondSlotOfSibling(defaulted);
        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Integer);
        declarations.Call(second, called switch
        {
            "with an internal type" => declarations.Hidden,
            "with a compiled type" => declarations.Compiled,
            _ => declarations.Integer,
        });
        if(called == "with a growing argument")
        {
            declarations.CallGrowing(second);
        }
        else if(called.StartsWith("while", StringComparison.Ordinal))
        {
            declarations.Call(declarations.AnotherAnswering(second), declarations.Compiled);
        }

        using var specialization = declarations.Enter();

        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Slot));
        Assert.Equal(joined, UnionSpecialization.Specializes(declarations.Sibling));
        Assert.Equal(joined, UnionSpecialization.Specializes(second));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMemberThatAlsoAnswersAFrameworkSlotKeepsItsGenericForm()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        _ = declarations.SecondSlotOfSibling(defaulted: false, framework: true);
        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Slot, declarations.Integer);

        using var specialization = declarations.Enter();

        Assert.False(UnionSpecialization.Specializes(declarations.Slot));
        Assert.False(UnionSpecialization.Specializes(declarations.Sibling));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMemberSpecializedForItsOwnCallsDoesNotTieItsSlotsTogether()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        var second = declarations.SecondSlotOfSibling(defaulted: true);
        declarations.Call(declarations.Splitting, declarations.Sibling.TypeParametersList[0]);
        declarations.Call(declarations.Slot, declarations.Integer);
        declarations.Call(second, declarations.Compiled);

        using var specialization = declarations.Enter();

        Assert.True(UnionSpecialization.Specializes(declarations.Sibling));
        Assert.True(UnionSpecialization.Specializes(declarations.Slot));
        Assert.False(UnionSpecialization.Specializes(second));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConformerThatWritesNoUnionMayRecurseWithGrowingArgumentsBesideOneThatDoes()
    {
        var declarations = new DispatchedUnionDeclarations(defaulted: true);
        declarations.Call(declarations.Splitting, declarations.Integer);
        declarations.Call(declarations.Sibling, declarations.Integer);
        declarations.CallGrowing(declarations.Sibling);

        using var specialization = declarations.Enter();

        Assert.False(UnionSpecialization.Specializes(declarations.Sibling));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Duo", true)]
    [InlineData("Either", true)]
    [InlineData("Nest", true)]
    [InlineData("Forward", true)]
    [InlineData("ValueDuo", false)]
    [InlineData("Spread", false)]
    public void APackDeclarationIsSpecializedExactlyWhenItWritesAUnionOverAnElement_OrNamesOneThatDoes(string type, bool expected)
    {
        using var specialization = Declarations.Enter();

        Assert.Equal(expected, UnionSpecialization.Specializes(Declarations.Definition(type)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachClosedPackIsOneInstance_RepeatsMergedAndOnesReachedThroughSubstitutionIncluded()
    {
        using var specialization = Declarations.Enter();

        Assert.Equal(
            ["Duo<[Boolean, Char]>", "Duo<[Int32, String]>", "Duo<[String, Int32]>"],
            UnionSpecialization.InstancesOf(Declarations.Definition("Duo")).Select(TypeDisplay.Structural).Order());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Duo<[Int32, String]>", "Second", "public string? Second;")]
    [InlineData("Duo<[String, Int32]>", "Second", "public int? Second;")]
    [InlineData("Duo<[Int32, String]>", "Item", "public (int, string) Item;")]
    [InlineData("Either<[Int32, Boolean]>", "Held", "public Union_Int32_String Held;")]
    public void AClosedPackField_SpellsItsType(string instance, string field, string expected)
    {
        var integer = new StructType("Int32", "Standard", null, null, null);
        var text = new ClassType("String", "Standard", null, null, null);
        var absence = new StructType("Void", "Standard", null, null, null);
        IMistType closedType = (instance, field) switch
        {
            ("Duo<[Int32, String]>", "Second") => new UnionType([text, absence]),
            ("Duo<[String, Int32]>", "Second") => new UnionType([integer, absence]),
            ("Duo<[Int32, String]>", "Item") => new TupleType([integer, text]),
            ("Either<[Int32, Boolean]>", "Held") => new UnionType([integer, text]),
            _ => throw new ArgumentOutOfRangeException(nameof(instance)),
        };
        var declaration = new Field(field, closedType, OwnershipKind.Unrestricted, Public);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(declaration, inReadonlyType: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(expected, Lines(writer.ToString()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Duo<[Int32, String]>", "public class Duo__P2__Standard_Int32__Standard_String")]
    [InlineData("Duo<[Int32, String]>", "public Duo__P2__Standard_Int32__Standard_String((int, string) values)")]
    [InlineData("Duo<[Int32, String]>", "public int Item1 { get => Item.Item1; set => Item.Item1 = value; }")]
    [InlineData("Duo<[String, Int32]>", "public int Item2 { get => Item.Item2; set => Item.Item2 = value; }")]
    [InlineData("Duo<[Int32, String]>", "return 2;")]
    [InlineData("Nest<[String, Int32]>", "public Probe.Slot__Standard_Int32 Held;")]
    [InlineData("Forward<[Boolean, Char]>", "public Probe.Duo__P2__Standard_Boolean__Standard_Char Inner;")]
    public void AnInstanceOfAPackDeclaration_SpellsEachElementAsClosedCodeDoes(string instance, string expected)
    {
        Assert.Contains(expected, Lines(Declarations.EmitInstance(instance)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AVariadicMethodWritingAUnionOverItsElement_IsSpecializedPerCall()
    {
        using var specialization = Declarations.Enter();

        var declared = Declarations.Definition("Api").MethodsList.Single(m => m.Name == "Maybe");

        Assert.Equal("[Int32, String]", TypeDisplay.Structural(Assert.Single(Assert.Single(UnionSpecialization.InstancesOf(declared)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASpecializedPackDeclarationIsWrittenWithItsFile_AndOnlyThatOne()
    {
        using var specialization = Declarations.Enter();

        var written = CSharpEmitterV2.WrittenDeclarations(Declarations.Unit)
            .Select(type => MistType.StripArity(type.Name)).ToList();

        Assert.Contains("Duo", written);
        Assert.DoesNotContain("Spread", written);
        Assert.DoesNotContain("ValueDuo", written);
    }

    private static IEnumerable<string> Instances(Method method)
    {
        return UnionSpecialization.InstancesOf(method).Select(instance => TypeDisplay.Mist(Assert.Single(instance))).Order();
    }

    private static IEnumerable<string> Lines(string emitted)
    {
        return emitted.Split('\n').Select(line => line.Trim());
    }
}