using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ReadonlyAnalysisInputBindingTests
{
    [Theory]
    [InlineData("return Pure(v);", "Pure", 1)]
    [InlineData("Bump(); Bump();", "Bump", 2)]
    public void CallsInAReadonlyBodyKeepTheSelectedInstanceMethod(string text, string name, int count)
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box");
        var integer = f.Built.Type("Int32");
        var field = new Field("v", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(field);
        var method = new Method(name, count == 1 ? integer : f.Built.Type("Void"),
            count == 1 ? [new Parameter("value", integer)] : [], DeclarationFragments.Public)
        { DeclaringType = box };
        box.MethodsList.Add(method);
        var binding = new BindingContext(new BodyScope(new ReceiverScope(box.Scope, box)), integer);

        var block = Assert.IsType<Block>(StatementBinder.BindStatement(
            ParsedSyntax.Statement($"{{ {text} }}"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(count, block.Statements.Count);
        Assert.All(block.Statements, statement =>
        {
            var expression = statement is ReturnStatement result ? result.Value : Assert.IsType<ExpressionStatement>(statement).Expression;
            var call = Assert.IsType<InvocationExpression>(expression);
            Assert.Same(method, call.Method);
            if(count == 1)
            {
                Assert.Same(field, Assert.IsType<FieldReferenceExpression>(Assert.Single(call.Arguments)).Field);
            }
        });
    }

    [Theory]
    [InlineData("Frozen")]
    [InlineData("Box")]
    public void AConstructionInAReadonlyBodyKeepsTheConstructorAndThisField(string name)
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class(name);
        box.Modifiers = DeclarationFragments.Public with { IsReadonly = name == "Frozen" };
        var integer = f.Built.Type("Int32");
        var field = new Field("v", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(field);
        var constructor = new Constructor(name, box, [new Parameter("x", integer)], DeclarationFragments.Public) { DeclaringType = box };
        box.ConstructorsList.Add(constructor);
        f.Register(box);
        var binding = new BindingContext(new BodyScope(new ReceiverScope(f.Types, box)), box);

        var argument = name == "Frozen" ? "v + 1" : "v";
        var returned = Assert.IsType<ReturnStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement($"return new {name}({argument});"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var created = Assert.IsType<NewExpression>(returned.Value);
        Assert.Same(constructor, created.Constructor);
        Assert.Same(box, created.Type);
        var supplied = Assert.Single(created.Arguments);
        if(name == "Frozen")
        {
            var increment = Assert.IsType<BinaryExpression>(supplied);
            Assert.Equal(BinaryOperatorKind.Add, increment.OperatorKind);
            Assert.Same(integer, increment.Type);
            Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(increment.Right).Value));
            supplied = increment.Left;
        }

        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(supplied).Field);
    }

    [Fact]
    public void PropertyAndIndexerAssignmentsKeepTheirWriteTargets()
    {
        var f = new BindingFragments();
        var meter = HandBuiltModel.Class("Meter");
        var integer = f.Built.Type("Int32");
        var property = new Property("Level", integer, DeclarationFragments.Public)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var indexer = new Indexer(integer, [new Parameter("i", integer)], DeclarationFragments.Public)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        meter.PropertiesList.Add(property);
        meter.IndexersList.Add(indexer);
        var binding = new BindingContext(new BodyScope(new ReceiverScope(meter.Scope, meter)), integer);

        var block = Assert.IsType<Block>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("{ Level = 0; this.Level = 0; this[0] = 1; return this[0]; }"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Collection(block.Statements,
            bare => Assert.Same(property, Assert.IsType<PropertyReferenceExpression>(writeTarget(bare)).Property),
            qualified => Assert.Same(property, Assert.IsType<PropertyResult>(Assert.IsType<MemberAccessExpression>(writeTarget(qualified)).Member).Property),
            indexed => Assert.Same(indexer, Assert.IsType<IndexExpression>(writeTarget(indexed)).Indexer),
            read => Assert.Same(indexer, Assert.IsType<IndexExpression>(Assert.IsType<ReturnStatement>(read).Value).Indexer));

        static Expression writeTarget(Statement statement)
        {
            return Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(statement).Expression).Target;
        }
    }

    [Fact]
    public void AnOwnArrayWriteRetainsTheLocalAllocatedInTheReadonlyBody()
    {
        var f = new BindingFragments();
        var (array, _, _) = HandBuiltRefinements.IndexedArray(f.Built);
        f.Register(array);
        var integer = f.Built.Type("Int32");
        var block = Assert.IsType<Block>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("{ int[] tmp = [0, 0]; tmp[0] = 1; return tmp[0]; }"),
            new BindingContext(f.Scope, integer), f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var own = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var created = Assert.IsType<ArrayLiteralExpression>(own.Initializer);
        Assert.Same(integer, created.ElementType);
        Assert.Equal(2, created.Elements.Count);
        Assert.All(created.Elements, item => Assert.Equal(0, Assert.IsType<int>(Assert.IsType<LiteralExpression>(item).Value)));
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(block.Statements[1]).Expression);
        var index = Assert.IsType<IndexExpression>(write.Target);
        Assert.Same(own.Local, Assert.IsType<LocalReferenceExpression>(index.Receiver).Local);
        Assert.Null(index.Indexer);
        Assert.Same(integer, index.Type);
        Assert.Equal(0, Assert.IsType<int>(Assert.IsType<LiteralExpression>(index.Index).Value));
        Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(write.Value).Value));
        var read = Assert.IsType<IndexExpression>(Assert.IsType<ReturnStatement>(block.Statements[2]).Value);
        Assert.Same(own.Local, Assert.IsType<LocalReferenceExpression>(read.Receiver).Local);
        Assert.Null(read.Indexer);
    }

    [Fact]
    public void AnOperatorAndFieldInAReadonlyBodyKeepTheirSelectedDeclarations()
    {
        var f = new BindingFragments();
        var vec = HandBuiltModel.Struct("Vec");
        var integer = f.Built.Type("Int32");
        var plus = new Operator(OperatorKind.Plus, vec, [new Parameter("left", vec), new Parameter("right", vec)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = vec };
        var field = new Field("x", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = vec };
        vec.OperatorsList.Add(plus);
        vec.FieldsList.Add(field);
        var binding = new BindingContext(new BodyScope(new ReceiverScope(vec.Scope, vec)), integer);

        var returned = Assert.IsType<ReturnStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("return (this + this).x;"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var access = Assert.IsType<MemberAccessExpression>(returned.Value);
        Assert.Same(field, Assert.IsType<FieldResult>(access.Member).Field);
        var sum = Assert.IsType<BinaryExpression>(access.Receiver);
        Assert.Same(plus, sum.Operator);
        Assert.Same(vec, Assert.IsType<ThisExpression>(sum.Left).Type);
        Assert.Same(vec, Assert.IsType<ThisExpression>(sum.Right).Type);
    }

    [Fact]
    public void ReadonlyParameterProjectionsKeepTheirOriginalReceiverAndMembers()
    {
        var f = new BindingFragments();
        var gauge = HandBuiltModel.Class("Gauge");
        var integer = f.Built.Type("Int32");
        var peek = new Method("Peek", integer, [], DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = gauge };
        var total = new Property("Total", integer, DeclarationFragments.Public)
        {
            DeclaringType = gauge,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var field = new Field("n", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = gauge };
        gauge.MethodsList.Add(peek);
        gauge.PropertiesList.Add(total);
        gauge.FieldsList.Add(field);
        var parameter = new Parameter("gauge", gauge, new ParameterModifier { IsReadonly = true });
        var local = new LocalVariable("gauge", gauge) { Parameter = parameter, IsReadonly = true };
        f.Scope.DeclareLocal(local, HandBuiltModel.Node(), f.Diagnostics);

        var sum = Assert.IsType<BinaryExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("gauge.Peek() + gauge.Total + gauge.n"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var left = Assert.IsType<BinaryExpression>(sum.Left);
        var call = Assert.IsType<InvocationExpression>(left.Left);
        var property = Assert.IsType<MemberAccessExpression>(left.Right);
        var read = Assert.IsType<MemberAccessExpression>(sum.Right);
        Assert.Same(peek, call.Method);
        Assert.Same(total, Assert.IsType<PropertyResult>(property.Member).Property);
        Assert.Same(field, Assert.IsType<FieldResult>(read.Member).Field);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver).Local);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(property.Receiver).Local);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(read.Receiver).Local);
    }

    [Fact]
    public void AReadonlyBlockCarriesItsModifierAndActualStoragewriteTarget()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = HandBuiltModel.Class("Box");
        var field = new Field("v", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var scope = new BodyScope(new ReceiverScope(f.Types, owner));
        var local = new LocalVariable("r", integer);
        scope.DeclareLocal(local, HandBuiltModel.Node(), f.Diagnostics);

        var block = Assert.IsType<Block>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("readonly { r = v; }"), new BindingContext(scope, integer), f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(block.IsReadonly);
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(block.Statements)).Expression);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Value).Field);
    }

    [Fact]
    public void ACoalescingWriteFromThisFieldKeepsTheLocalAndPresentType()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = HandBuiltModel.Class("Box");
        var field = new Field("v", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var scope = new BodyScope(new ReceiverScope(f.Types, owner));
        var binding = new BindingContext(scope, integer);
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("int? spare = void;"), binding, f.Builder));

        var write = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("spare ??= v"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(write.IsCoalescing);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Value).Field);
        Assert.Same(integer, write.Type);
    }

    [Fact]
    public void ABackingFieldWriteCarriesItsEnclosingProperty()
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box");
        var property = new Property("Score", f.Built.Type("Int32"), DeclarationFragments.Public with { IsReadonly = true })
        {
            DeclaringType = box,
        };
        var scope = new BodyScope(new ReceiverScope(box.Scope, box));
        scope.DeclareLocal(new LocalVariable("value", property.Type), HandBuiltModel.Node(), f.Diagnostics);
        var binding = new BindingContext(scope, null) { EnclosingProperty = property };

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("field = value"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(property, Assert.IsType<BackingFieldReferenceExpression>(assignment.Target).Property);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyParameterIndexRetainsWhetherTheIndexerIsIntrinsic(bool intrinsic)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var userType = HandBuiltModel.Class("Storage");
        var accessor = new Indexer(integer, [new Parameter("i", integer)], DeclarationFragments.Public)
        {
            DeclaringType = userType,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        userType.IndexersList.Add(accessor);
        var (array, length, bounds) = HandBuiltRefinements.IndexedArray(f.Built);
        var erased = f.Built.Interner.GetOrCreateUnknownValue(integer);
        var storage = intrinsic ? (MistType)f.Built.Interner.GetOrCreateConstructedType(array, [integer, erased]) : userType;
        var parameter = new Parameter("slots", storage, new ParameterModifier { IsReadonly = true });
        var slots = new LocalVariable("slots", storage) { Parameter = parameter, IsReadonly = true };
        f.Scope.DeclareLocal(slots, HandBuiltModel.Node(), f.Diagnostics);

        var write = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("slots[0] = 1"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var index = Assert.IsType<IndexExpression>(write.Target);
        Assert.Same(slots, Assert.IsType<LocalReferenceExpression>(index.Receiver).Local);
        Assert.Same(intrinsic ? null : accessor, index.Indexer);
        Assert.Same(integer, index.Type);
        Assert.Equal(0, Assert.IsType<int>(Assert.IsType<LiteralExpression>(index.Index).Value));
        Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(write.Value).Value));
        if(intrinsic)
        {
            var parameterType = Assert.IsType<RefinedType>(index.ParameterType);
            Assert.Same(bounds, parameterType.Declaration);
            Assert.Same(erased, parameterType.Closing[length]);
        }
        else
        {
            Assert.Same(integer, index.ParameterType);
        }
    }
}