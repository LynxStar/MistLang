using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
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
public sealed partial class AccessorUseBindingTests
{
    [Theory]
    [InlineData("rw[1] = 4; int read = rw[1];", "index", 1, 4, true)]
    [InlineData("rw.Level = 4; int level = rw.Level;", "Level", 0, 4, true)]
    [InlineData("rw[2] = rw[2] + 10;", "index", 2, 10, false)]
    [InlineData("rw.Level = rw.Level + 10;", "Level", 0, 10, false)]
    [InlineData("""rw["k"] ??= 5;""", "key", 0, 5, false)]
    [InlineData("rw.Spare ??= 5;", "Spare", 0, 5, false)]
    public void AReadOrWriteRetainsItsSelectedPropertyOrIndexer(
        string statements, string member, int index, int written, bool separate)
    {
        var fixture = new Fixture("ReadWrite");
        var f = fixture.Fragments;
        var preamble = fixture.BindBody("var rw = new ReadWrite();");
        var rw = Assert.IsType<LocalDeclarationStatement>(Assert.Single(preamble.Statements));
        var construction = Assert.IsType<NewExpression>(rw.Initializer);
        Assert.Same(fixture.Shelf, construction.Type);
        Assert.Empty(construction.Arguments);
        var body = fixture.BindBody(statements);
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(body.Statements[0]).Expression);
        var field = Assert.Single(fixture.Shelf.FieldsList, field => field.Name == (member is "key" or "Spare" ? "spare" : "stored"));
        var (getter, setter) = assignment.Target switch
        {
            IndexExpression { Indexer: { } indexer } => (indexer.Getter, indexer.Setter),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => (property.Getter, property.Setter),
            _ => throw new InvalidOperationException("Expected an accessor target."),
        };
        fixture.BindAccessors(assignment.Target);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(getter!.Body!.Statements));
        var read = member == "index" ? Assert.IsType<BinaryExpression>(returned.Value).Left : returned.Value;
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(read).Field);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(Assignment(setter!.Body!, 0).Target).Field);

        checkAccess(assignment.Target);
        Assert.Equal(member is "key" or "Spare", assignment.IsCoalescing);
        if(separate)
        {
            var local = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);
            checkAccess(local.Initializer);
            Assert.Same(f.Built.Type("Int32"), local.Local.Type);
        }
        else if(!assignment.IsCoalescing)
        {
            var sum = Assert.IsType<BinaryExpression>(assignment.Value);
            Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
            checkAccess(sum.Left);
            AssertLiteral(sum.Right, f.Built.Type("Int32"), written);
            return;
        }

        AssertLiteral(assignment.Value, f.Built.Type("Int32"), written);

        void checkAccess(Expression? expression)
        {
            if(member is "index" or "key")
            {
                var access = Assert.IsType<IndexExpression>(expression);
                var selected = member == "index" ? fixture.ByIndex : fixture.ByName;
                Assert.Same(selected, access.Indexer);
                Assert.Same(selected.ParametersList[0].Type, access.ParameterType);
                Assert.Equal(Accessibility.Public, selected.Getter!.Accessibility);
                Assert.Equal(Accessibility.Public, selected.Setter!.Accessibility);
                Assert.False(selected.Getter.IsAuto);
                Assert.False(selected.Setter.IsAuto);
                Assert.Same(rw.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
                AssertLiteral(access.Index, member == "index" ? f.Built.Type("Int32") : f.Built.Type("String"),
                    member == "index" ? index : "k");
            }
            else
            {
                var access = Assert.IsType<MemberAccessExpression>(expression);
                var selected = Assert.IsType<PropertyResult>(access.Member).Property;
                Assert.Same(member == "Level" ? fixture.Level : fixture.Spare, selected);
                Assert.Equal(Accessibility.Public, selected.Getter!.Accessibility);
                Assert.Equal(Accessibility.Public, selected.Setter!.Accessibility);
                Assert.False(selected.Getter.IsAuto);
                Assert.False(selected.Setter.IsAuto);
                Assert.Same(rw.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
            }
        }
    }

    [Theory]
    [InlineData("""var catalog = new Catalog(); catalog["a"] = "b";""", "Catalog", false)]
    [InlineData("""var counter = new Counter(); counter["a"] = "b";""", "Counter", true)]
    public void TheWriteSelectsTheSiblingWithTheWrittenParameter(string statements, string owner, bool privateSetter)
    {
        var fixture = new Fixture(owner);
        var body = fixture.BindBody(statements);
        var instance = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var bound = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(body.Statements[1]).Expression);
        var access = Assert.IsType<IndexExpression>(bound.Target);

        Assert.Same(instance.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        Assert.Same(fixture.ByName, access.Indexer);
        Assert.Equal(privateSetter ? Accessibility.Private : null, fixture.ByIndex.Setter?.Accessibility);
        AssertLiteral(access.Index, fixture.Fragments.Built.Type("String"), "a");
        AssertLiteral(bound.Value, fixture.Fragments.Built.Type("String"), "b");
        fixture.BindAccessors(access);
        var write = Assignment(fixture.ByName.Setter!.Body!, 0);
        if(privateSetter)
        {
            Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(write.Target).Property);
        }
        else
        {
            var field = Assert.Single(fixture.Shelf.FieldsList);
            Assert.Equal("title", field.Name);
            Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Target).Field);
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(fixture.ByName.Getter!.Body!.Statements));
            Assert.Same(field, Assert.IsType<FieldReferenceExpression>(returned.Value).Field);
        }
    }

    [Theory]
    [InlineData("var getOnly = new GetOnly(); int read = getOnly[0];", "GetOnly", true)]
    [InlineData("var setOnly = new SetOnly(); setOnly[0] = 1;", "SetOnly", false)]
    public void AnIndexCanBeSelectedForItsOnlyAccessor(string statements, string owner, bool read)
    {
        var fixture = new Fixture(owner);
        var body = fixture.BindBody(statements);
        var storage = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]).Local;
        var integer = fixture.Fragments.Built.Type("Int32");
        var value = read ? Assert.IsType<LocalDeclarationStatement>(body.Statements[1]).Initializer
            : Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(body.Statements[1]).Expression).Target;
        var access = Assert.IsType<IndexExpression>(value);

        Assert.Same(fixture.ByIndex, access.Indexer);
        Assert.Same(storage, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        Assert.Equal(read, fixture.ByIndex.Getter is not null);
        Assert.Equal(!read, fixture.ByIndex.Setter is not null);
        var accessor = read ? fixture.ByIndex.Getter! : fixture.ByIndex.Setter!;
        Assert.False(accessor.IsAuto);
        Assert.Equal(Accessibility.Public, accessor.Accessibility);
        Assert.Same(integer, access.ParameterType);
        AssertLiteral(access.Index, integer, 0);
        fixture.BindAccessors(access);
        if(!read)
        {
            AssertLiteral(Assignment(body, 1).Value, integer, 1);
            var write = Assignment(accessor.Body!, 0);
            var field = Assert.Single(fixture.Shelf.FieldsList);
            Assert.Equal("last", field.Name);
            Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Target).Field);
        }
        else
        {
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(accessor.Body!.Statements));
            Assert.Same(Assert.Single(fixture.ByIndex.ParametersList), Assert.IsType<LocalReferenceExpression>(returned.Value).Local.Parameter);
        }
    }

    [Theory]
    [InlineData("var counter = new Counter(); int count = counter.Count;", "Count")]
    [InlineData("var counter = new Counter(); int slot = counter[2];", "index")]
    [InlineData("var counter = new Counter(); bool fresh = counter is { Count: 0 };", "pattern")]
    [InlineData("var jar = new Jar(); bool three = jar is { Size: 3 };", "init pattern")]
    public void APropertyReadOrPatternRetainsItsSelectedAccessor(string statements, string form)
    {
        var fixture = new Fixture(form == "init pattern" ? "Jar" : "Counter");
        var body = fixture.BindBody(statements);
        var receiver = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]).Local;
        var value = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]).Initializer;
        if(form == "index")
        {
            var access = Assert.IsType<IndexExpression>(value);
            Assert.Same(fixture.ByIndex, access.Indexer);
            Assert.Same(receiver, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
            Assert.Equal(Accessibility.Private, fixture.ByIndex.Setter!.Accessibility);
            AssertLiteral(access.Index, fixture.Fragments.Built.Type("Int32"), 2);
        }
        else if(form is "pattern" or "init pattern")
        {
            var match = Assert.IsType<IsPatternExpression>(value);
            Assert.Same(receiver, Assert.IsType<LocalReferenceExpression>(match.Scrutinee).Local);
            var subpattern = Assert.Single(Assert.IsType<PropertyPattern>(match.Pattern).Subpatterns);
            var property = Assert.IsType<PropertyResult>(subpattern.Member).Property;
            Assert.Same(form == "pattern" ? fixture.Count : fixture.Size, property);
            var comparison = Assert.IsType<ComparisonPattern>(subpattern.Pattern);
            Assert.Equal(ComparisonKind.Equal, comparison.Kind);
            AssertLiteral(comparison.Bound, fixture.Fragments.Built.Type("Int32"), form == "pattern" ? 0 : 3);
        }
        else
        {
            var access = Assert.IsType<MemberAccessExpression>(value);
            Assert.Same(receiver, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
            var property = Assert.IsType<PropertyResult>(access.Member).Property;
            Assert.Same(fixture.Count, property);
            Assert.Equal(Accessibility.Private, property.Setter!.Accessibility);
        }
    }

    [Theory]
    [InlineData("var stamped = new Stamped { Serial = 2 };", "Stamped", "Serial", 2)]
    [InlineData("var jar = new Jar { Size = 1, Spare = 2 };", "Jar", "Size", 1, "Spare", 2)]
    [InlineData("var twice = new Jar { Twice = 8 };", "Jar", "Twice", 8)]
    [InlineData("var crate = new Crate { Depth = 2, Size = 3 };", "Jar", "Depth", 2, "Size", 3)]
    [InlineData("func<Jar> make = () => new Jar { Size = 5 };", "Jar", "Size", 5)]
    [InlineData("var stamped = new Stamped { Serial = 2 }; int serial = stamped.Serial;", "Stamped", "Serial", 2)]
    public void AConstructionAssignmentRetainsTheSelectedInitProperty(
        string statements, string owner, string first, int firstValue, string? second = null, int secondValue = 0)
    {
        var fixture = new Fixture(owner);
        var body = fixture.BindBody(statements);
        var initializer = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]).Initializer;
        var creation = Assert.IsType<NewExpression>(initializer is LambdaExpression lambda ? lambda.Result : initializer);
        var expectedOwner = first == "Depth" ? fixture.Derived : fixture.Shelf;

        Assert.Same(expectedOwner, creation.Type);
        Assert.Equal(second is null ? 1 : 2, creation.Initializer.Count);
        var property = checkEntry(creation.Initializer[0], first, firstValue);
        if(second is not null)
        {
            _ = checkEntry(creation.Initializer[1], second, secondValue);
        }

        if(body.Statements.Count == 2)
        {
            var read = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);
            var access = Assert.IsType<MemberAccessExpression>(read.Initializer);
            Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Property);
            Assert.Same(Assert.IsType<LocalDeclarationStatement>(body.Statements[0]).Local,
                Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        }

        Property checkEntry(ObjectInitializerAssignment entry, string name, int literal)
        {
            var type = name == "Depth" ? fixture.Derived : fixture.Shelf;
            var expected = type.PropertiesList.Single(property => property.Name == name);
            var selected = Assert.IsType<PropertyResult>(entry.Member).Property;
            Assert.Same(expected, selected);
            var automatic = name is "Serial" or "Size" or "Spare";
            Assert.Equal(automatic, selected.Getter!.IsAuto);
            Assert.Equal(automatic, selected.Setter!.IsAuto);
            Assert.True(selected.Setter.IsInit);
            Assert.Same(selected.Type, entry.TargetType);
            AssertLiteral(entry.Value, fixture.Fragments.Built.Type("Int32"), literal);
            return selected;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorsBindExplicitAndImplicitWritesToTheSameInitProperty(bool derived)
    {
        var f = new Fixture();
        var owner = derived ? f.Derived : f.Shelf;
        var constructor = f.BindConstructor(derived
            ? "public Crate() { this.Size = 20; Size = 21; }"
            : "public Jar() { Size = 3; this.Size = 4; Spare ??= 1; }", owner);

        var body = constructor.Body!;
        Assert.Same(owner, constructor.DeclaringType);
        Assert.False(constructor.Modifiers.IsStatic);
        var implicitWrite = Assignment(body, derived ? 1 : 0);
        var explicitWrite = Assignment(body, derived ? 0 : 1);
        Assert.Same(f.Size, Assert.IsType<PropertyReferenceExpression>(implicitWrite.Target).Property);
        Assert.Same(f.Size, SelectedProperty(explicitWrite.Target));
        Assert.Same(owner, Assert.IsType<ThisExpression>(Assert.IsType<MemberAccessExpression>(explicitWrite.Target).Receiver).Type);
        Assert.True(f.Size.Setter!.IsInit);
        var integer = f.Fragments.Built.Type("Int32");
        AssertLiteral(implicitWrite.Value, integer, derived ? 21 : 3);
        AssertLiteral(explicitWrite.Value, integer, derived ? 20 : 4);
        if(!derived)
        {
            var coalescing = Assignment(body, 2);
            Assert.True(coalescing.IsCoalescing);
            Assert.Same(integer, coalescing.Type);
            var target = Assert.IsType<PropertyReferenceExpression>(coalescing.Target);
            Assert.Same(f.Spare, target.Property);
            Assert.Same(f.Fragments.Built.Interner.GetOrCreateUnionType([integer, f.Fragments.Built.Type("Void")]), target.Type);
            Assert.True(f.Spare.Getter!.IsAuto);
            Assert.True(f.Spare.Setter is { IsInit: true, IsAuto: true });
            AssertLiteral(coalescing.Value, integer, 1);
        }
    }

    [Theory]
    [InlineData("Twice", false)]
    [InlineData("Depth", true)]
    public void AnInitAccessorBindsABareWriteToItsOwnOrInheritedInitProperty(string name, bool derived)
    {
        var f = new Fixture();
        var owner = derived ? f.Derived : f.Shelf;
        var type = f.Fragments.Built.Type("Int32");
        var property = Assert.Single(owner.PropertiesList, property => property.Name == name);
        var setter = Assert.IsType<PropertyAccessor>(property.Setter);
        Assert.True(setter.IsInit);
        Assert.False(setter.IsAuto);
        Assert.Same(type, property.Type);
        Assert.Same(owner, property.DeclaringType);

        BodyBinder.BindAccessors(property.Getter, setter, new(type), [], isStatic: false, property, property.Scope!, f.Fragments.Builder);

        var getter = Assert.IsType<PropertyAccessor>(property.Getter);
        Assert.False(getter.IsAuto);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(Assert.IsType<Block>(getter.Body).Statements));
        var initBody = Assert.IsType<Block>(setter.Body);
        Assert.Empty(f.Fragments.Diagnostics.ToImmutableArray());
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(initBody.Statements[0]).Expression);
        Assert.Same(f.Size, Assert.IsType<PropertyReferenceExpression>(write.Target).Property);
        Assert.True(f.Size.Setter!.IsInit);
        if(derived)
        {
            Assert.Same(f.Size, Assert.IsType<PropertyReferenceExpression>(returned.Value).Property);
            Assert.Same(type, Assert.IsType<LocalReferenceExpression>(write.Value).Type);
            Assert.Equal("value", Assert.IsType<LocalReferenceExpression>(write.Value).Local.Name);
        }
        else
        {
            var product = Assert.IsType<BinaryExpression>(returned.Value);
            Assert.Equal(BinaryOperatorKind.Multiply, product.OperatorKind);
            Assert.Same(type, product.Type);
            Assert.Same(f.Size, Assert.IsType<PropertyReferenceExpression>(product.Left).Property);
            AssertLiteral(product.Right, type, 2);
            var division = Assert.IsType<BinaryExpression>(write.Value);
            Assert.Equal(BinaryOperatorKind.Divide, division.OperatorKind);
            var input = Assert.IsType<LocalReferenceExpression>(division.Left);
            Assert.Same(type, input.Type);
            Assert.Equal("value", input.Local.Name);
            AssertLiteral(division.Right, type, 2);
            var spareWrite = Assignment(initBody, 1);
            var target = Assert.IsType<MemberAccessExpression>(spareWrite.Target);
            Assert.Same(owner, Assert.IsType<ThisExpression>(target.Receiver).Type);
            Assert.Same(f.Spare, SelectedProperty(target));
            Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(spareWrite.Value).Local);
        }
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

    private static void AssertLiteral(Expression? expression, IMistType type, object value)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(value, literal.Value);
    }

    private sealed class Fixture
    {
        public BindingFragments Fragments { get; } = new();

        public ClassType Shelf { get; }

        public ClassType Derived { get; }

        public Property Count { get; }

        public Property Level { get; }

        public Property Size { get; }

        public Property Spare { get; }

        public Indexer ByIndex { get; }

        public Indexer ByName { get; }

        public Fixture(string name = "Jar")
        {
            var fields = name switch
            {
                "ReadWrite" => "public int stored; public int? spare;",
                "SetOnly" => "public int last;",
                "Catalog" => """public string title = "";""",
                _ => "",
            };
            var owner = ParsedSyntax.Parse($"public class {name} {{ {fields} }}", MistParser.WithPositions.ParseTypeDeclaration);
            Shelf = new ClassType(name, "Probe", Fragments.Types, null, owner);
            var typeBuilder = new ConcreteTypeBuilder(Fragments.Builder, Fragments.Builder.Resolver);
            typeBuilder.SetModifiers(Shelf);
            typeBuilder.Build(Shelf);
            var inheritance = ParsedSyntax.Parse($"public class Crate : {name} {{ }}", MistParser.WithPositions.ParseTypeDeclaration);
            Derived = new ClassType("Crate", "Probe", Fragments.Types, null, inheritance);
            Level = BuildProperty(Shelf, "public int Level { get { return stored; } set { stored = value; } }");
            Size = BuildProperty(Shelf, "public int Size { get; init; }");
            Spare = BuildProperty(Shelf, name == "ReadWrite"
                ? "public int? Spare { get { return spare; } set { spare = value; } }"
                : "public int? Spare { get; init; }");
            Count = BuildProperty(Shelf, name == "Counter" ? "public int Count { get; private set; }" : "public int Count { get; }");
            _ = BuildProperty(Shelf, "public int Serial { get; init; }");
            _ = BuildProperty(Shelf, """
                public int Twice
                {
                    get { return Size * 2; }
                    init { Size = value / 2; this.Spare = value; }
                }
                """);
            _ = BuildProperty(Derived, """
                public int Depth
                {
                    get { return Size; }
                    init { Size = value; }
                }
                """);
            if(name != "Counter")
            {
                _ = BuildProperty(Shelf, "public static int Made { get; }");
            }

            ByIndex = BuildIndexer(name switch
            {
                "ReadWrite" => "public int this[int slot] { get { return stored + slot; } set { stored = value; } }",
                "GetOnly" or "Catalog" => "public int this[int slot] { get { return slot; } }",
                "SetOnly" => "public int this[int slot] { set { last = value; } }",
                "Counter" => "public int this[int slot] { get { return Count + slot; } private set { Count = value; } }",
                _ => "public int this[int slot] { get { return slot; } }",
            });
            ByName = BuildIndexer(name switch
            {
                "Catalog" => "public string this[string key] { get { return title; } set { title = value; } }",
                "Counter" => """public string this[string key] { get { return ""; } set { Count = 0; } }""",
                _ => "public int? this[string key] { get { return spare; } set { spare = value; } }",
            });
            foreach(var type in new[] { Shelf, Derived })
            {
                type.ConstructorsList.Add(new Constructor(type.Name, type, [], DeclarationFragments.Public) { DeclaringType = type });
                Fragments.Register(type);
            }

            Fragments.Builder.Bases.Resolve(inheritance, Derived);
            Assert.Same(Shelf, Derived.BaseType);
            _ = Fragments.Local("shelf", Shelf);
        }

        public Expression Bind(string syntax, BindingContext? binding = null)
        {
            var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(syntax), binding ?? Fragments.Binding, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return bound;
        }

        public Block BindBody(string statements, BindingContext? binding = null)
        {
            var syntax = ParsedSyntax.Block("{ " + statements + " }");
            var context = binding ?? Fragments.Binding;
            var body = BodyBinder.BindStatementList(syntax, syntax.Statements, context.Scope, context, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return body;
        }

        public void BindAccessors(Expression expression)
        {
            if(expression is IndexExpression { Indexer: { } indexer })
            {
                BodyBinder.BindAccessors(indexer.Getter, indexer.Setter, new(indexer.Type, indexer.TypeIsFailed),
                    indexer.ParametersList, indexer.Modifiers.IsStatic, owningProperty: null, indexer.Scope!, Fragments.Builder);
            }
            else
            {
                var property = SelectedProperty(expression);
                BodyBinder.BindAccessors(property.Getter, property.Setter, new(property.Type, property.TypeIsFailed),
                    [], property.Modifiers.IsStatic, property, property.Scope!, Fragments.Builder);
            }

            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
        }

        private Property BuildProperty(ClassType owner, string text)
        {
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePropertyDeclaration);
            var builder = Fragments.Builder;
            new PropertyBuilder(builder, builder.Resolver, new AccessorBuilder(builder)).Resolve(declaration, owner);
            return owner.PropertiesList[^1];
        }

        private Indexer BuildIndexer(string text)
        {
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseIndexerDeclaration);
            var builder = Fragments.Builder;
            var resolver = builder.Resolver;
            var parameters = new ParameterBuilder(resolver, builder.Attributes, Fragments.Diagnostics);
            new IndexerBuilder(builder, resolver, new AccessorBuilder(builder), parameters, new ConstraintResolver(builder, resolver))
                .Resolve(declaration, Shelf);
            return Shelf.IndexersList[^1];
        }

        public Constructor BindConstructor(string text, ClassType? owner = null)
        {
            owner ??= Shelf;
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseConstructorDeclaration);
            var builder = Fragments.Builder;
            var resolver = builder.Resolver;
            var parameters = new ParameterBuilder(resolver, builder.Attributes, Fragments.Diagnostics);
            new ConstructorBuilder(builder, new DelegateResolver(builder, parameters, resolver), new ConstraintResolver(builder, resolver))
                .Resolve(declaration, owner);
            var constructor = owner.ConstructorsList[^1];
            BodyBinder.BindDelegate(constructor, builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return constructor;
        }
    }
}