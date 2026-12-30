// What an inherited member of a GENERIC base resolves to. Asserted on the model because the answer
// is a type, and a sample can only show it indirectly: printing the right value proves the field was
// found and initialized, not that Mist typed it by the receiver's argument rather than leaving it an
// open parameter. A method's half of the same question is InheritedGenericMethodTests.

using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class InheritedGenericMemberTests
{
    [Fact]
    public void AnInheritedGenericFieldTakesTheReceiversArgument()
    {
        Assert.Equal("Standard.Int32", TypeOf("var probe = same.Value;"));
    }

    /// <summary>
    /// The case a name-and-ordinal match answers wrongly: <c>Holder</c>'s parameter is <c>T</c> and
    /// <c>Renamed</c>'s is <c>U</c>, so matching by name leaves the field an open <c>T</c>. Composing the
    /// base construction's own mapping is what makes the spelling irrelevant.
    /// </summary>
    [Fact]
    public void ABaseParameterRenamedByTheDeriverStillTakesTheReceiversArgument()
    {
        Assert.Equal("Standard.String", TypeOf("var probe = renamed.Value;"));
    }

    [Fact]
    public void ARenamedInheritedFieldIsUsableAsItsSubstitutedType()
    {
        BindsCleanly("var probe = renamed.Value.Length;");
    }

    [Fact]
    public void TwoLevelsOfGenericBaseCompose()
    {
        Assert.Equal("Standard.Boolean", TypeOf("var probe = twoLevel.Value;"));
    }

    /// <summary>
    /// The base's arguments are REORDERED, so an ordinal match answers the other parameter. Asserted in
    /// both positions, since swapping them twice would leave one of the two right by accident.
    /// </summary>
    [Fact]
    public void ReorderedBaseArgumentsAreNotMatchedByOrdinal()
    {
        Assert.Equal("Standard.String", TypeOf("var probe = swapped.First;"));
        Assert.Equal("Standard.Int32", TypeOf("var probe = swapped.Second;"));
    }

    [Fact]
    public void ABaseArgumentThatIsItselfConstructedSubstitutesThrough()
    {
        Assert.Equal("Standard.Array<Int32, unknown>", TypeOf("var probe = holdsArray.Value;"));
    }

    [Fact]
    public void AnInheritedMemberNamingNoParameterIsUnaffected()
    {
        Assert.Equal("Standard.Int32", TypeOf("var probe = same.Count;"));
    }

    [Theory]
    [InlineData("var probe = same.Echo(1);", "Standard.Int32")]
    [InlineData("var probe = renamed.Echo(\"b\");", "Standard.String")]
    [InlineData("var probe = twoLevel.ReadOwn();", "Standard.Boolean")]
    public void AnInheritedGenericMethodTakesTheReceiversArgument(string statement, string expected)
    {
        Assert.Equal(expected, TypeOf(statement));
    }

    [Fact]
    public void AnInheritedGenericFieldNamedBare_TakesTheBasesArgument()
    {
        var f = new Fixture();
        var counted = HandBuiltModel.Class("Counted", f.Close(f.Holder, f.Types.Binding.Built.Type("Int32")));
        var body = new BindingContext(new BodyScope(new MethodScope(counted.Scope)), f.Types.Binding.Built.Type("Int32"));

        var read = IdentifierBinder.BindName(Assert.IsType<Generated.IdentifierExpressionPrimaryNode>(ParsedSyntax.Postfix("Value").Target), "Value", body, f.Types.Binding.Builder);

        Assert.Equal("Standard.Int32", read.Type.FullyQualifiedName);
    }

    private static string TypeOf(string statement)
    {
        return new Fixture().Types.Declare(statement).Local.Type.FullyQualifiedName;
    }

    private static void BindsCleanly(string statement)
    {
        var f = new Fixture();
        _ = f.Types.Declare(statement);

        Assert.Empty(f.Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();

        public ClassType Holder { get; }

        public Fixture()
        {
            var f = Types.Binding;
            var integer = f.Built.Type("Int32");
            var text = f.Built.Type("String");
            var boolean = f.Built.Type("Boolean");
            ClosingFragments.AddProperty(text, "Length", integer, automatic: true, isStatic: false);
            _ = Types.RegisterArray();

            Holder = Types.Generic("Holder", "T");
            var held = Holder.TypeParametersList[0];
            AddField(Holder, "Value", held);
            AddField(Holder, "Count", integer);
            _ = BindingFragments.Member(Holder, "Echo", held, held);
            _ = BindingFragments.Member(Holder, "ReadOwn", held);

            var same = Derive("SameName", "T", Holder);
            var renamed = Derive("Renamed", "U", Holder);
            var two = Derive("TwoLevel", "W", renamed);

            var pair = Types.Generic("Pair", "A", "B");
            AddField(pair, "First", pair.TypeParametersList[0]);
            AddField(pair, "Second", pair.TypeParametersList[1]);
            var swapped = Types.Generic("Swapped", "X", "Y");
            swapped.BaseType = Close(pair, swapped.TypeParametersList[1], swapped.TypeParametersList[0]);

            var holdsArray = Types.Generic("HoldsAnArray", "T");
            holdsArray.BaseType = Close(Holder, Types.Resolver.ConstructArray(holdsArray.TypeParametersList[0], length: null));

            _ = f.Local("same", Close(same, integer));
            _ = f.Local("renamed", Close(renamed, text));
            _ = f.Local("twoLevel", Close(two, boolean));
            _ = f.Local("swapped", Close(swapped, integer, text));
            _ = f.Local("holdsArray", Close(holdsArray, integer));
        }

        public MistType Close(MistType definition, params IMistType[] arguments)
        {
            return Assert.IsType<ConstructedType>(Types.Binding.Built.Interner.GetOrCreateConstructedType(definition, arguments));
        }

        private ClassType Derive(string name, string parameter, ClassType baseType)
        {
            var derived = Types.Generic(name, parameter);
            derived.BaseType = Close(baseType, derived.TypeParametersList[0]);
            return derived;
        }

        private static void AddField(ConcreteType type, string name, IMistType value)
        {
            type.FieldsList.Add(new Field(name, value, default, DeclarationFragments.Public) { DeclaringType = type });
        }
    }
}