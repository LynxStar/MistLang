using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AccessorUseBindingTests
{
    [Theory]
    [InlineData("shelf[1]", false, false)]
    [InlineData("shelf[1] = 4", false, true)]
    [InlineData("shelf[1] = shelf[1] + 10", false, true)]
    [InlineData("shelf.Slot", true, false)]
    [InlineData("shelf.Slot = 4", true, true)]
    [InlineData("shelf.Slot = shelf.Slot + 10", true, true)]
    [InlineData("shelf[\"key\"] ??= 5", false, true)]
    [InlineData("shelf.Spare ??= 5", true, true)]
    public void AReadOrWriteRetainsItsSelectedPropertyOrIndexer(string syntax, bool property, bool assignment)
    {
        var fixture = new Fixture();
        var bound = fixture.Bind(syntax);
        var target = assignment ? Assert.IsType<AssignmentExpression>(bound).Target : bound;

        if(property)
        {
            var read = Assert.IsType<MemberAccessExpression>(target);
            Assert.Same(syntax.Contains("Spare", StringComparison.Ordinal) ? fixture.Spare : fixture.Slot,
                Assert.IsType<PropertyResult>(read.Member).Property);
        }
        else
        {
            var read = Assert.IsType<IndexExpression>(target);
            Assert.Same(syntax.Contains("key", StringComparison.Ordinal) ? fixture.ByName : fixture.ByIndex, read.Indexer);
        }

        if(bound is AssignmentExpression assigned)
        {
            Assert.Equal(syntax.Contains("??=", StringComparison.Ordinal), assigned.IsCoalescing);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheIndexerWithoutAnAccessibleSetterDoesNotRescueOrBlockItsSibling(bool privateSetter)
    {
        var fixture = new Fixture(defaultSetter: false, writeIndex: privateSetter ? new PropertyAccessor { Accessibility = Accessibility.Private } : null);
        var bound = Assert.IsType<AssignmentExpression>(fixture.Bind("""shelf["key"] = 4"""));
        var access = Assert.IsType<IndexExpression>(bound.Target);

        Assert.Same(fixture.ByName, access.Indexer);
        Assert.Equal(privateSetter ? Accessibility.Private : null, fixture.ByIndex.Setter?.Accessibility);
    }

    [Fact]
    public void ASetOnlyIndexCanStillBeSelectedAtAWrite()
    {
        var fixture = new Fixture(readIndex: false, writeIndex: new PropertyAccessor());
        var write = Assert.IsType<AssignmentExpression>(fixture.Bind("shelf[0] = 1"));

        Assert.Same(fixture.ByIndex, Assert.IsType<IndexExpression>(write.Target).Indexer);
        Assert.Null(fixture.ByIndex.Getter);
    }

    [Theory]
    [InlineData("shelf.Slot", false)]
    [InlineData("shelf is { Slot: 0 }", true)]
    public void APropertyReadOrPatternRetainsThePropertyWithAPrivateSetter(string syntax, bool pattern)
    {
        var fixture = new Fixture();
        var bound = fixture.Bind(syntax);
        var lookup = pattern
            ? Assert.Single(Assert.IsType<PropertyPattern>(Assert.IsType<IsPatternExpression>(bound).Pattern).Subpatterns).Member
            : Assert.IsType<MemberAccessExpression>(bound).Member;

        Assert.Same(fixture.Slot, Assert.IsType<PropertyResult>(lookup).Property);
        Assert.Equal(Accessibility.Private, fixture.Slot.Setter!.Accessibility);
    }

    [Theory]
    [InlineData("new Shelf { Size = 2 }", false, false)]
    [InlineData("new Shelf { Size = 1, Spare = 2 }", false, false)]
    [InlineData("new Derived { Size = 2 }", true, false)]
    [InlineData("() => new Shelf { Size = 5 }", false, true)]
    public void AConstructionAssignmentRetainsTheSelectedInitProperty(string syntax, bool derived, bool lambda)
    {
        var fixture = new Fixture();
        var value = fixture.Bind(syntax);
        var creation = Assert.IsType<NewExpression>(lambda ? Assert.IsType<LambdaExpression>(value).Result : value);
        Assert.Same(derived ? fixture.Derived : fixture.Shelf, creation.Type);
        Assert.All(creation.Initializer, entry =>
        {
            var property = Assert.IsType<PropertyResult>(entry.Member).Property;
            Assert.Same(entry.MemberName == "Size" ? fixture.Size : fixture.Spare, property);
            Assert.True(property.Setter!.IsInit);
        });
        Assert.Equal(syntax.Contains("Spare", StringComparison.Ordinal) ? 2 : 1, creation.Initializer.Count);
    }

    [Theory]
    [InlineData("Size = 3", false, false)]
    [InlineData("this.Size = 4", false, false)]
    [InlineData("Spare ??= 1", false, false)]
    [InlineData("this.Size = 20", true, false)]
    [InlineData("Size = 21", true, false)]
    [InlineData("Count = 3", false, false)]
    [InlineData("this.Count = 4", false, false)]
    [InlineData("Made = 1", false, true)]
    public void SelfWritesRetainWhetherTheReceiverIsExplicitAndStatic(string syntax, bool derived, bool statics)
    {
        var f = new Fixture();
        var owner = derived ? f.Derived : f.Shelf;
        var scope = new BodyScope(new MethodScope(owner.Scope) { IsStatic = statics });
        var bound = Assert.IsType<AssignmentExpression>(f.Bind(syntax, new BindingContext(scope, f.Fragments.Built.Type("Void"))));
        var property = syntax.StartsWith("this.", StringComparison.Ordinal)
            ? Assert.IsType<PropertyResult>(Assert.IsType<MemberAccessExpression>(bound.Target).Member).Property
            : Assert.IsType<PropertyReferenceExpression>(bound.Target).Property;

        Assert.Same(f.Shelf, property.DeclaringType);
        Assert.Equal(statics, property.Modifiers.IsStatic);
        Assert.Equal(syntax.Contains("??=", StringComparison.Ordinal), bound.IsCoalescing);
        if(!statics && syntax.StartsWith("this.", StringComparison.Ordinal))
        {
            Assert.Same(owner, Assert.IsType<ThisExpression>(Assert.IsType<MemberAccessExpression>(bound.Target).Receiver).Type);
        }

        Assert.Equal(syntax.Contains("Count", StringComparison.Ordinal) || statics, property.Setter is null);
    }

    [Theory]
    [InlineData("Twice", "{ Size = value / 2; this.Spare = value; }", false)]
    [InlineData("Depth", "{ Size = value; }", true)]
    public void AnInitAccessorBindsABareWriteToItsOwnOrInheritedInitProperty(string name, string body, bool derived)
    {
        var f = new Fixture();
        var owner = derived ? f.Derived : f.Shelf;
        var type = f.Fragments.Built.Type("Int32");
        var initBody = new Block(ParsedSyntax.Block(body));
        var setter = new PropertyAccessor { IsInit = true, Body = initBody };
        var property = new Property(name, type, DeclarationFragments.Public) { DeclaringType = owner, Setter = setter };

        BodyBinder.BindAccessors(null, setter, new(type), [], isStatic: false, property, owner.Scope, f.Fragments.Builder);

        Assert.Empty(f.Fragments.Diagnostics.ToImmutableArray());
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(initBody.Statements[0]).Expression);
        Assert.Same(f.Size, Assert.IsType<PropertyReferenceExpression>(write.Target).Property);
        Assert.True(f.Size.Setter!.IsInit);
    }

    [Fact]
    public void FieldReadsAndWritesRetainTheFieldRatherThanAnAccessor()
    {
        var fixture = new Fixture();
        var owner = fixture.Shelf;
        var integer = fixture.Fragments.Built.Type("Int32");
        var field = new Field("stored", integer, default, DeclarationFragments.Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var scope = new BodyScope(new MethodScope(owner.Scope));

        var assignment = Assert.IsType<AssignmentExpression>(
            fixture.Bind("this.stored = stored + 1", new BindingContext(scope, fixture.Fragments.Built.Type("Void"))));
        var written = Assert.IsType<MemberAccessExpression>(assignment.Target);
        var read = Assert.IsType<BinaryExpression>(assignment.Value);

        Assert.Same(field, Assert.IsType<FieldResult>(written.Member).Field);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(read.Left).Field);
    }

    private sealed class Fixture
    {
        public BindingFragments Fragments { get; } = new();

        public ClassType Shelf { get; } = HandBuiltModel.Class("Shelf");

        public ClassType Derived { get; }

        public Property Slot { get; }

        public Property Size { get; }

        public Property Spare { get; }

        public Indexer ByIndex { get; }

        public Indexer ByName { get; }

        public Fixture(bool readIndex = true, bool defaultSetter = true, PropertyAccessor? writeIndex = null)
        {
            var number = Fragments.Built.Type("Int32");
            var word = Fragments.Built.Type("String");
            var optional = Fragments.Built.Interner.GetOrCreateUnionType([number, Fragments.Built.Type("Void")]);
            var writable = new PropertyAccessor { Accessibility = Accessibility.Private };
            var initialize = new PropertyAccessor { IsInit = true };
            Derived = HandBuiltModel.Class("Derived", Shelf);
            Slot = Add("Slot", number, writable);
            Size = Add("Size", number, initialize);
            Spare = Add("Spare", optional, initialize);
            _ = Add("Count", number, null);
            _ = Add("Made", number, null, statics: true);
            ByIndex = Indexer(number, number, readIndex, writeIndex ?? (defaultSetter ? new PropertyAccessor() : null));
            ByName = Indexer(word, optional, true, new PropertyAccessor());
            foreach(var type in new[] { Shelf, Derived })
            {
                type.ConstructorsList.Add(new Constructor(type.Name, type, [], DeclarationFragments.Public) { DeclaringType = type });
                Fragments.Register(type);
            }

            _ = Fragments.Local("shelf", Shelf);
        }

        public Expression Bind(string syntax, BindingContext? binding = null)
        {
            var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(syntax), binding ?? Fragments.Binding, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return bound;
        }

        private Property Add(string name, IMistType type, PropertyAccessor? setter, bool statics = false)
        {
            var property = new Property(name, type, DeclarationFragments.Public with { IsStatic = statics })
            {
                DeclaringType = Shelf,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = setter,
            };
            Shelf.PropertiesList.Add(property);
            return property;
        }

        private Indexer Indexer(IMistType key, IMistType result,
            bool read, PropertyAccessor? write)
        {
            var indexer = new Indexer(result, [new Parameter("key", key)], DeclarationFragments.Public)
            {
                DeclaringType = Shelf,
                Getter = read ? new PropertyAccessor() : null,
                Setter = write,
            };
            Shelf.IndexersList.Add(indexer);
            return indexer;
        }
    }
}