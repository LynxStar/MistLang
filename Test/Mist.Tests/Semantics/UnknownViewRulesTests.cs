using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class UnknownViewRulesTests
{
    private static readonly UnknownViewRules Rules = new(TypeWalkAdapter.Search, Ancestry.Unwrap);

    private readonly List<string> log = [];

    private readonly HandBuiltModel built = new();

    private readonly ClassType pair = UnknownViewDecisionTests.Generic("Pair<,>", null, "A", "B");

    private TypeParameter A => pair.TypeParametersList[0];

    private TypeParameter B => pair.TypeParametersList[1];

    [Fact]
    public void TheRulesAndTheirAnswersComeFromTheSelectedAssembly()
    {
        var selected = typeof(UnknownViewRulesTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(UnknownViewRules), typeof(UnknownViewSelection), typeof(HiddenMember), typeof(HiddenAssignment), .. typeof(UnknownViewMethod).GetInterfaces()],
            type => Assert.Equal(selected, type.Assembly.GetName().Name));
    }

    [Fact]
    public void TheFirstWrittenParameterClosedWithUnknownEndsTheSearch()
    {
        var member = View("m", unknown: [A, B]);

        Assert.Same(B, Rules.HiddenBy([B, A], member));
        Assert.Equal(["m closes B"], log);
        Assert.Null(Rules.HiddenBy([A, B], View("open")));
        Assert.Null(Rules.HiddenBy([], member));
    }

    [Fact]
    public void TheFirstRefusalIsKeptAndReadersSurviveInOrder()
    {
        var selection = Rules.Declared(new Group(
            View("size", read: []), View("second", read: [B], unknown: [B]), View("look", read: [A], unknown: [B]), View("first", read: [A], unknown: [A])));

        Assert.Equal([0, 2], selection.Kept);
        Assert.False(selection.IsUnchanged);
        AssertHidden(selection.Hidden, "second", "called", B);
    }

    [Fact]
    public void AGroupWithNothingHiddenIsUnchangedAndOneWithNothingLeftKeepsNoIndex()
    {
        var untouched = Rules.Declared(new Group(View("size", read: []), View("deferred", unknown: [A])));
        var refused = Rules.Declared(new Group(View("set", read: [A], unknown: [A])));

        Assert.True(untouched.IsUnchanged);
        Assert.Null(untouched.Hidden);
        Assert.Empty(refused.Kept);
        AssertHidden(refused.Hidden, "set", "called", A);
    }

    [Fact]
    public void AKnownClassAnswersADefaultWithItsFirstHiddenFiller()
    {
        var slot = View("slot", read: [], unknown: [A], signature: [A]);
        slot.IsDefault = true;
        slot.Fillers = [View("reader", read: []), View("writer", read: [B], unknown: [B]), View("later", read: [A], unknown: [A])];

        AssertHidden(Rules.Declared(new Group(slot)).Hidden, "writer", "called", B);
        Assert.Equal(["slot reads", "slot answers", "reader reads", "writer reads", "writer closes B"], log);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ADefaultIsJudgedByItsSignatureOnlyWhereNoClassIsKnown(bool isClassKnown, bool isHidden)
    {
        var slot = View("slot", read: [], unknown: [A], signature: [A]);
        slot.IsDefault = true;
        slot.Fillers = isClassKnown ? [] : null;

        Assert.Equal(isHidden, Rules.Declared(new Group(slot)).Hidden is not null);
    }

    [Fact]
    public void ADeferredDefaultIsAdmittedWithoutAskingWhoAnswersIt()
    {
        var slot = View("slot", unknown: [A], signature: [A]);
        slot.IsDefault = true;

        Assert.True(Rules.Declared(new Group(slot)).IsUnchanged);
        Assert.Equal(["slot reads"], log);
    }

    [Fact]
    public void AnExtensionGroupIsFilteredWithItsLessSpecificCandidates()
    {
        var reader = View("look", read: []);
        reader.IsDefault = true;
        var group = new Group(View("set", read: [A], unknown: [A]), reader)
        {
            Rest = [View("general", read: [B], unknown: [B]), View("size", read: [])],
        };

        var selection = Rules.Extensions(group);

        Assert.Equal([1], selection.Kept);
        Assert.Equal([1], selection.LessSpecific);
        AssertHidden(selection.Hidden, "set", "called", A);
        Assert.DoesNotContain("look answers", log);
    }

    [Fact]
    public void LessSpecificExtensionsAreNotReadWhereNoCandidateSurvives()
    {
        var group = new Group(View("set", read: [A], unknown: [A])) { Rest = [View("general", read: [])] };

        Assert.Empty(Rules.Extensions(group).Kept);
        Assert.DoesNotContain("general reads", log);
    }

    [Theory]
    [InlineData(true, false, "read", "A", "m reads, m closes A")]
    [InlineData(false, true, "assigned", "B", "m stores, m closes B")]
    [InlineData(true, true, "assigned", "B", "m stores, m closes B")]
    public void AStoreIsJudgedBeforeARead(bool reads, bool stores, string operation, string parameter, string asked)
    {
        var property = new PropertyResult(new Property("Item", A, DeclarationFragments.Public) { DeclaringType = pair }, pair, []);
        var member = View("m", read: [A], store: [B], unknown: [A, B]);

        AssertHidden(Rules.Accessed(property, reads, stores, () => member), "Item", operation, parameter == "A" ? A : B);
        Assert.Equal(asked, string.Join(", ", log));
        AssertHidden(Rules.Element(member, reads, stores), "this[]", operation, parameter == "A" ? A : B);
    }

    [Fact]
    public void AnAllowedStoreStillHasItsReadJudged()
    {
        AssertHidden(Rules.Element(View("m", read: [A], store: [], unknown: [A]), true, true), "this[]", "read", A);
    }

    [Fact]
    public void AFieldIsJudgedOnlyAsAStoreAndAnotherResultNever()
    {
        var field = new FieldResult(new Field("slot", A, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = pair }, pair, []);
        var member = View("m", read: [A], store: [A], unknown: [A]);

        Assert.Null(Rules.Accessed(field, true, false, unreached));
        Assert.Null(Rules.Accessed(new NotFoundResult(), true, true, unreached));
        AssertHidden(Rules.Accessed(field, true, true, () => member), "slot", "assigned", A);
        Assert.DoesNotContain("m reads", log);

        static IUnknownViewMember unreached()
        {
            throw new InvalidOperationException("The receiver is not closed for an access that writes nothing.");
        }
    }

    [Fact]
    public void AStaticReceiverIsJudgedByTheTypeItNames()
    {
        var view = built.Interner.GetOrCreateConstructedType(pair, [UnknownType.Instance, built.Type("Int32")]);
        var closed = built.Interner.GetOrCreateConstructedType(pair, [built.Type("Int32"), built.Type("Int32")]);
        var member = View("m", store: [A], unknown: [A]);

        var hidden = Rules.Assigned(new Target(member) { IsElement = true, ReferencedType = view, ReceiverType = closed });

        Assert.Same(view, hidden?.Receiver);
        AssertHidden(hidden?.Member, "this[]", "assigned", A);
        Assert.Null(Rules.Assigned(new Target(member) { IsElement = true, ReferencedType = closed, ReceiverType = view }));
        Assert.Null(Rules.Assigned(new Target(member) { ReceiverType = view }));
        Assert.Null(Rules.Assigned(new Target(null) { IsElement = true, ReceiverType = view }));
    }

    private static void AssertHidden(HiddenMember? hidden, string name, string operation, TypeParameter parameter)
    {
        Assert.Equal((name, operation), (hidden?.Name, hidden?.Operation));
        Assert.Same(parameter, hidden?.Parameter);
    }

    private Member View(
        string name, ITypeParameter[]? read = null, ITypeParameter[]? store = null, ITypeParameter[]? unknown = null, ITypeParameter[]? signature = null)
    {
        return new Member(name, read, store, unknown ?? [], signature ?? [], log);
    }

    private sealed class Member(
        string name, ITypeParameter[]? read, ITypeParameter[]? store, ITypeParameter[] unknown, ITypeParameter[] signature, List<string> log) : IUnknownViewMethod
    {
        public string Name => name;

        public bool IsDefault { get; set; }

        public Member[]? Fillers { get; set; }

        public IEnumerable<ITypeParameter>? Writes(bool isStore)
        {
            log.Add($"{name} {(isStore ? "stores" : "reads")}");
            return isStore ? store : read;
        }

        public IMistType Close(ITypeParameter written)
        {
            log.Add($"{name} closes {written.Name}");
            return unknown.Contains(written) ? UnknownType.Instance : written;
        }

        public IEnumerable<IUnknownViewMethod>? Answers()
        {
            log.Add($"{name} answers");
            return Fillers;
        }

        public IEnumerable<ITypeParameter> SignatureWrites()
        {
            return signature;
        }
    }

    private sealed class Group(params Member[] methods) : IUnknownViewGroup
    {
        public Member[] Rest { get; init; } = [];

        public int Count => methods.Length;

        public int LessSpecificCount => Rest.Length;

        public IUnknownViewMethod Method(int index)
        {
            return methods[index];
        }

        public IUnknownViewMethod LessSpecific(int index)
        {
            return Rest[index];
        }
    }

    private sealed class Target(IUnknownViewMember? reached) : IUnknownViewTarget
    {
        public LookupResult? Member => null;

        public bool IsElement { get; init; }

        public IMistType? ReferencedType { get; init; }

        public IMistType? ReceiverType { get; init; }

        public IUnknownViewMember? Reach(IConstructedType owner)
        {
            return reached;
        }
    }
}