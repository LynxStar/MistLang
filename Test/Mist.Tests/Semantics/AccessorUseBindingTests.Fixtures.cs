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
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class AccessorUseBindingTests
{
    [Fact]
    public void ASeededInstanceAndItsTypeExposeTheGetOnlyProperties()
    {
        var fixture = new Fixture("Seeded");
        var f = fixture.Fragments;
        var body = fixture.BindBody("var seeded = new Seeded(); int count = seeded.Count + Seeded.Made;");
        var seeded = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var sum = Assert.IsType<BinaryExpression>(Assert.IsType<LocalDeclarationStatement>(body.Statements[1]).Initializer);
        var count = Assert.IsType<MemberAccessExpression>(sum.Left);
        var made = Assert.IsType<MemberAccessExpression>(sum.Right);

        Assert.Same(seeded.Local, Assert.IsType<LocalReferenceExpression>(count.Receiver).Local);
        Assert.Same(fixture.Shelf, Assert.IsType<TypeReferenceExpression>(made.Receiver).Type);
        Assert.Same(fixture.Count, Assert.IsType<PropertyResult>(count.Member).Property);
        var property = Assert.IsType<PropertyResult>(made.Member).Property;
        Assert.Equal("Made", property.Name);
        Assert.True(property.Modifiers.IsStatic);
        foreach(var selected in new[] { fixture.Count, property })
        {
            Assert.Null(selected.Setter);
            Assert.True(selected.Getter!.IsAuto);
            Assert.Equal(Accessibility.Public, selected.Getter.Accessibility);
            Assert.Same(f.Built.Type("Int32"), selected.Type);
        }

        var instance = fixture.BindConstructor("public Seeded() { Count = 3; this.Count = 4; }");
        var statics = fixture.BindConstructor("static Seeded() { Made = 1; }");
        Assert.False(instance.Modifiers.IsStatic);
        Assert.True(statics.Modifiers.IsStatic);
        var implicitWrite = Assignment(instance.Body!, 0);
        var explicitWrite = Assignment(instance.Body!, 1);
        var staticWrite = Assignment(statics.Body!, 0);
        Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(implicitWrite.Target).Property);
        Assert.Same(fixture.Count, SelectedProperty(explicitWrite.Target));
        Assert.Same(fixture.Shelf, Assert.IsType<ThisExpression>(Assert.IsType<MemberAccessExpression>(explicitWrite.Target).Receiver).Type);
        Assert.Same(property, Assert.IsType<PropertyReferenceExpression>(staticWrite.Target).Property);
        AssertLiteral(implicitWrite.Value, f.Built.Type("Int32"), 3);
        AssertLiteral(explicitWrite.Value, f.Built.Type("Int32"), 4);
        AssertLiteral(staticWrite.Value, f.Built.Type("Int32"), 1);
        Assert.Same(f.Built.Type("Int32"), sum.Type);
    }

    [Fact]
    public void TheArrayWriteHasNoSelectedUserIndexer()
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture(declaresArrayIndexer: false);
        var f = fixture.Fragments;
        var syntax = ParsedSyntax.Block("{ int[] cells = [1]; cells[0] = 2; }");
        var body = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var cells = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var write = Assert.IsType<ExpressionStatement>(body.Statements[1]);
        var assignment = Assert.IsType<AssignmentExpression>(write.Expression);
        var access = Assert.IsType<IndexExpression>(assignment.Target);

        var values = Assert.IsType<ArrayLiteralExpression>(cells.Initializer);
        AssertLiteral(Assert.Single(values.Elements), fixture.Integer, 1);
        var sized = Assert.IsType<ConstructedType>(values.Type);
        var erased = Assert.IsType<ConstructedType>(cells.Local.Type);
        Assert.Same(f.Built.Type("Array<,>"), sized.Definition);
        Assert.Same(sized.Definition, erased.Definition);
        Assert.Same(fixture.Integer, sized.TypeArguments[0]);
        Assert.Same(fixture.Integer, erased.TypeArguments[0]);
        Assert.Equal(1L, Assert.IsType<LiftedType>(sized.TypeArguments[1]).Value);
        Assert.Same(fixture.Integer, Assert.IsType<UnknownValueType>(erased.TypeArguments[1]).Domain);
        Assert.Same(cells.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        Assert.Null(access.Indexer);
        Assert.Null(access.ParameterType);
        AssertLiteral(access.Index, fixture.Integer, 0);
        AssertLiteral(assignment.Value, fixture.Integer, 2);
    }

    [Theory]
    [InlineData(false, """var row = new Row<int, string>(7, "z"); int slot = row.Slot1;""")]
    [InlineData(true, """var framed = new Framed<int, string>(7, "z"); int both = framed.Both();""")]
    public void ASpreadProjectionUsesItsGetOnlyAggregate(bool fixedArity, string statements)
    {
        var types = new TypeResolutionFragments();
        _ = types.RegisterArray();
        var f = types.Binding;
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var declaration = Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(fixedArity ? """
            public struct Framed<Type[2]:TParts>
            {
                public TParts... Part { get; }

                public Framed(params TParts parts) { Part... = parts...; }

                public int Both()
                {
                    var first = Part1;
                    var second = Part2;
                    return 2;
                }
            }
            """ : """
            public class Row<params TArgs>
            {
                public TArgs... Slot { get; }

                public Row(params TArgs values) { Slot... = values...; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration));
        ConcreteType owner = fixedArity ? new StructType("Framed<>", "Probe", f.Types, null, declaration)
            : new ClassType("Row<>", "Probe", f.Types, null, declaration);
        TypeParameterPopulator.Populate(owner, owner.Scope, owner, declaration.TypeBody.TypeParams, f.Diagnostics, f.Builder.Domains);
        f.Register(owner);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(owner);
        MemberBinder.BindInOrder([owner], [], f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        var pack = Assert.Single(owner.TypeParametersList);
        Assert.Equal(TypePackKind.Unbracketed, pack.PackKind);
        Assert.Equal(fixedArity ? 2 : null, pack.PackLength);
        var slot = Assert.Single(owner.PropertiesList);
        Assert.True(slot.Getter!.IsAuto);
        Assert.Equal(Accessibility.Public, slot.Getter.Accessibility);
        Assert.Null(slot.Setter);
        var constructor = Assert.Single(owner.ConstructorsList);
        var write = Assignment(constructor.Body!, 0);
        var parameter = Assert.Single(constructor.ParametersList);
        var target = Assert.IsType<SpreadExpression>(write.Target);
        Assert.Same(slot, Assert.IsType<PropertyReferenceExpression>(target.Operand).Property);
        var spread = Assert.IsType<SpreadExpression>(write.Value);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(spread.Operand).Local.Parameter);

        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var body = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var instance = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var read = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);
        var creation = Assert.IsType<NewExpression>(instance.Initializer);
        Assert.Same(owner, Assert.IsType<ConstructedType>(creation.Type).Definition);
        Assert.Same(constructor, creation.Constructor);
        AssertLiteral(creation.Arguments[0], integer, 7);
        AssertLiteral(creation.Arguments[1], text, "z");

        if(fixedArity)
        {
            var call = Assert.IsType<InvocationExpression>(read.Initializer);
            var both = Assert.Single(owner.MethodsList);
            Assert.Same(both, call.Method);
            assertProjection(ExpressionBinder.BindExpression(ParsedSyntax.Expression("framed.Part1"), f.Binding, f.Builder), 0, integer);
            assertProjection(ExpressionBinder.BindExpression(ParsedSyntax.Expression("framed.Part2"), f.Binding, f.Builder), 1, text);
            var bothBody = both.Body!;
            AssertLiteral(Assert.IsType<ReturnStatement>(bothBody.Statements[2]).Value, integer, 2);
            assertOpenProjection(0);
            assertOpenProjection(1);

            void assertOpenProjection(int index)
            {
                var local = Assert.IsType<LocalDeclarationStatement>(bothBody.Statements[index]);
                var projected = Assert.IsType<PropertyReferenceExpression>(local.Initializer);
                var property = projected.Property;
                Assert.Same(slot, property.StorageSource);
                Assert.Equal(index, property.StorageElementIndex);
                Assert.Same(pack.ElementAt(index), projected.Type);
            }
        }
        else
        {
            assertProjection(read.Initializer, 0, integer);
        }

        void assertProjection(Expression? value, int index, IMistType type)
        {
            var member = Assert.IsType<MemberAccessExpression>(value);
            var property = Assert.IsType<PropertyResult>(member.Member).Property;
            Assert.Same(slot, property.StorageSource);
            Assert.Equal(index, property.StorageElementIndex);
            Assert.Same(slot.Getter, property.Getter);
            Assert.Null(property.Setter);
            Assert.Same(type, member.Type);
        }
    }

    [Fact]
    public void APrivateSetterIsBoundInItsTypeAndTheNestedHelper()
    {
        var fixture = new Fixture("Counter");
        var f = fixture.Fragments;
        var owner = fixture.Shelf;
        var integer = f.Built.Type("Int32");
        var helper = new ClassType("Helper", "Probe", owner.Scope, owner, null)
        {
            Modifiers = DeclarationFragments.Public,
        };
        owner.NestedTypes.Add(helper);
        var bump = BindMethod(f, owner, """
            public void Bump()
            {
                Count = Count + 1;
                this.Count = this.Count + 1;
                this[0] = this[0] + 1;
                func<int> later = () => { Count = 5; return Count; };
            }
            """);
        var made = BindMethod(f, owner, """
            public static Counter Made()
            {
                var made = new Counter { Count = 40 };
                made.Count = made.Count + 1;
                made[1] = 2;
                return made;
            }
            """);
        var poke = BindMethod(f, helper, """
            public static void Poke(Counter counter)
            {
                counter.Count = counter.Count + 100;
                counter[2] = 3;
            }
            """);
        Assert.False(bump.Modifiers.IsStatic);
        Assert.True(made.Modifiers.IsStatic);
        Assert.True(poke.Modifiers.IsStatic);
        Assert.Same(owner, made.ReturnType);
        Assert.Same(owner, Assert.Single(poke.ParametersList).Type);
        Assert.Same(owner, poke.DeclaringType!.DeclaringType);
        var bumped = bump.Body!;
        var constructed = made.Body!;
        var poked = poke.Body!;
        var called = fixture.BindBody("var made = Counter.Made(); made.Bump(); Counter.Helper.Poke(made);");

        Assert.Same(made, Assert.IsType<InvocationExpression>(Assert.IsType<LocalDeclarationStatement>(called.Statements[0]).Initializer).Method);
        Assert.Same(bump, Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(called.Statements[1]).Expression).Method);
        Assert.Same(poke, Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(called.Statements[2]).Expression).Method);
        Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(Assignment(bumped, 0).Target).Property);
        Assert.Same(fixture.Count, SelectedProperty(Assignment(bumped, 1).Target));
        Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(assertAdd(Assignment(bumped, 0).Value, 1).Left).Property);
        Assert.Same(fixture.Count, SelectedProperty(assertAdd(Assignment(bumped, 1).Value, 1).Left));
        assertIndex(Assignment(bumped, 2).Target, 0);
        assertIndex(assertAdd(Assignment(bumped, 2).Value, 1).Left, 0);
        var later = Assert.IsType<LambdaExpression>(Assert.IsType<LocalDeclarationStatement>(bumped.Statements[3]).Initializer);
        var lambdaBody = Assert.IsType<Block>(later.Body);
        var lambdaWrite = Assignment(lambdaBody, 0);
        Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(lambdaWrite.Target).Property);
        AssertLiteral(lambdaWrite.Value, integer, 5);
        Assert.Same(fixture.Count, Assert.IsType<PropertyReferenceExpression>(Assert.IsType<ReturnStatement>(lambdaBody.Statements[1]).Value).Property);
        var creation = Assert.IsType<NewExpression>(Assert.IsType<LocalDeclarationStatement>(constructed.Statements[0]).Initializer);
        var initializer = Assert.Single(creation.Initializer);
        Assert.Same(fixture.Count, Assert.IsType<PropertyResult>(initializer.Member).Property);
        AssertLiteral(initializer.Value, integer, 40);
        Assert.Same(fixture.Count, SelectedProperty(Assignment(constructed, 1).Target));
        Assert.Same(fixture.Count, SelectedProperty(assertAdd(Assignment(constructed, 1).Value, 1).Left));
        assertIndex(Assignment(constructed, 2).Target, 1);
        AssertLiteral(Assignment(constructed, 2).Value, integer, 2);
        Assert.Same(fixture.Count, SelectedProperty(Assignment(poked, 0).Target));
        Assert.Same(fixture.Count, SelectedProperty(assertAdd(Assignment(poked, 0).Value, 100).Left));
        assertIndex(Assignment(poked, 1).Target, 2);
        AssertLiteral(Assignment(poked, 1).Value, integer, 3);

        BinaryExpression assertAdd(Expression expression, int amount)
        {
            var sum = Assert.IsType<BinaryExpression>(expression);
            Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
            AssertLiteral(sum.Right, integer, amount);
            return sum;
        }

        void assertIndex(Expression expression, int offset)
        {
            var index = Assert.IsType<IndexExpression>(expression);
            Assert.Same(fixture.ByIndex, index.Indexer);
            Assert.Same(integer, index.ParameterType);
            AssertLiteral(index.Index, integer, offset);
        }
    }

    private static Method BindMethod(BindingFragments f, ClassType owner, string text)
    {
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
        var builder = f.Builder;
        var resolver = builder.Resolver;
        var parameters = new ParameterBuilder(resolver, builder.Attributes, f.Diagnostics);
        new MethodBuilder(builder, resolver, new DelegateResolver(builder, parameters, resolver), new ConstraintResolver(builder, resolver))
            .Resolve(declaration, owner);
        var method = owner.MethodsList[^1];
        BodyBinder.BindDelegate(method, builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return method;
    }

    private static AssignmentExpression Assignment(Block body, int index)
    {
        return Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(body.Statements[index]).Expression);
    }

    private static Property SelectedProperty(Expression value)
    {
        return Assert.IsType<PropertyResult>(Assert.IsType<MemberAccessExpression>(value).Member).Property;
    }
}