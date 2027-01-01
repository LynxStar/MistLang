using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    [Fact]
    public void CounterPeekKeepsItsReadonlyModifierAndBothBumpCalls()
    {
        var f = new BindingFragments();
        var counter = f.BuildClass("Counter", """
            public class Counter
            {
                public int n;
                public void Bump() { n = n + 1; }
                public readonly int Peek() { Bump(); Bump(); return n; }
            }
            """);

        MemberBinder.BindAll([counter], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var bump = Assert.Single(counter.MethodsList, method => method.Name == "Bump");
        var peek = Assert.Single(counter.MethodsList, method => method.Name == "Peek");
        var field = Assert.Single(counter.FieldsList);
        var integer = f.Built.Type("Int32");
        Assert.False(bump.Modifiers.IsReadonly);
        Assert.True(peek.Modifiers.IsReadonly);
        Assert.Same(integer, peek.ReturnType);
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(bump.Body!.Statements)).Expression);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Target).Field);
        var increment = Assert.IsType<BinaryExpression>(write.Value);
        Assert.Equal(BinaryOperatorKind.Add, increment.OperatorKind);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(increment.Left).Field);
        var one = Assert.IsType<LiteralExpression>(increment.Right);
        Assert.Same(integer, one.Type);
        Assert.Equal(1, Assert.IsType<int>(one.Value));
        Assert.Collection(peek.Body!.Statements, checkCall, checkCall, result =>
        {
            var returned = Assert.IsType<ReturnStatement>(result);
            Assert.Same(integer, returned.TargetType);
            Assert.Same(field, Assert.IsType<FieldReferenceExpression>(returned.Value).Field);
        });
        AssertConstruction(BindLocal(f, "var c = new Counter();").Initializer, counter, f);

        void checkCall(Statement statement)
        {
            var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(statement).Expression);
            Assert.Same(bump, call.Method);
            Assert.Empty(call.Arguments);
        }
    }

    [Fact]
    public void CallsInAReadonlyBodyKeepTheSelectedInstanceMethod()
    {
        var f = new BindingFragments();
        var box = f.BuildClass("Box", """
            public class Box
            {
                public int v;
                public readonly Box(int x) { v = x; }
                public int Pure(int x) { return x + 1; }
                public readonly int Uses() { return Pure(v); }
            }
            """);
        MemberBinder.BindAll([box], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var field = Assert.Single(box.FieldsList);
        var pure = Assert.Single(box.MethodsList, method => method.Name == "Pure");
        var uses = Assert.Single(box.MethodsList, method => method.Name == "Uses");
        var integer = f.Built.Type("Int32");
        Assert.False(pure.Modifiers.IsReadonly);
        Assert.True(uses.Modifiers.IsReadonly);
        var addition = Assert.IsType<BinaryExpression>(ReturnValue(pure));
        Assert.Equal(BinaryOperatorKind.Add, addition.OperatorKind);
        Assert.Same(Assert.Single(pure.ParametersList), Assert.IsType<LocalReferenceExpression>(addition.Left).Local.Parameter);
        AssertInteger(addition.Right, integer, 1);
        var call = Assert.IsType<InvocationExpression>(ReturnValue(uses));
        Assert.Same(pure, call.Method);
        Assert.Same(integer, Assert.Single(call.ParameterTypes!));
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(Assert.Single(call.Arguments)).Field);
        AssertInstanceCall(f, "var u = new Box(1).Uses();", box, uses, 1);
    }

    [Theory]
    [InlineData("Frozen")]
    [InlineData("Box")]
    public void AConstructionInAReadonlyBodyKeepsTheConstructorAndThisField(string name)
    {
        var f = new BindingFragments();
        var frozen = name == "Frozen";
        var declaration = frozen
            ? "public readonly class Frozen { public int v; public Frozen(int x) { v = x; } public Frozen Next() { return new Frozen(v + 1); } }"
            : "public class Box { public int v; public readonly Box(int x) { v = x; } public readonly Box Copy() { return new Box(v); } }";
        var box = f.BuildClass(name, declaration);
        var integer = f.Built.Type("Int32");
        MemberBinder.BindAll([box], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var field = Assert.Single(box.FieldsList);
        var constructor = Assert.Single(box.ConstructorsList);
        var method = Assert.Single(box.MethodsList);
        Assert.Equal(frozen, box.Modifiers.IsReadonly);
        Assert.True(constructor.Modifiers.IsReadonly);
        Assert.True(method.Modifiers.IsReadonly);
        var ctorWrite = Assignment(Assert.Single(constructor.Body!.Statements));
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(ctorWrite.Target).Field);
        Assert.Same(Assert.Single(constructor.ParametersList), Assert.IsType<LocalReferenceExpression>(ctorWrite.Value).Local.Parameter);
        var created = Assert.IsType<NewExpression>(ReturnValue(method));
        Assert.Same(constructor, created.Constructor);
        Assert.Same(box, created.Type);
        var supplied = Assert.Single(created.Arguments);
        Assert.Same(integer, Assert.Single(created.ParameterTypes!));
        if(frozen)
        {
            var increment = Assert.IsType<BinaryExpression>(supplied);
            Assert.Equal(BinaryOperatorKind.Add, increment.OperatorKind);
            Assert.Same(integer, increment.Type);
            AssertInteger(increment.Right, integer, 1);
            supplied = increment.Left;
        }

        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(supplied).Field);
        AssertInstanceCall(f, frozen ? "var f = new Frozen(1).Next();" : "var c = new Box(1).Copy();", box, method, 1);
    }

    [Fact]
    public void PropertyAndIndexerAssignmentsKeepTheirWriteTargets()
    {
        var f = new BindingFragments();
        var meter = f.BuildClass("Meter", """
            public class Meter
            {
                public int reads;
                public int stored;
                public int Level
                {
                    get { reads = reads + 1; return stored; }
                    set { stored = value; }
                }
                public int this[int slot]
                {
                    get { reads = reads + 1; return stored; }
                    set { stored = value; }
                }
                public readonly void Reset() { Level = 0; this.Level = 0; this[0] = 1; }
            }
            """);
        var integer = f.Built.Type("Int32");
        MemberBinder.BindAll([meter], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var property = Assert.Single(meter.PropertiesList);
        var indexer = Assert.Single(meter.IndexersList);
        var reset = Assert.Single(meter.MethodsList);
        var reads = Assert.Single(meter.FieldsList, field => field.Name == "reads");
        var stored = Assert.Single(meter.FieldsList, field => field.Name == "stored");
        Assert.Same(integer, property.Type);
        Assert.Same(integer, indexer.Type);
        Assert.Same(integer, Assert.Single(indexer.ParametersList).Type);
        Assert.True(reset.Modifiers.IsReadonly);
        Assert.Collection(reset.Body!.Statements, bare =>
        {
            var write = Assignment(bare);
            Assert.Same(property, Assert.IsType<PropertyReferenceExpression>(write.Target).Property);
            AssertInteger(write.Value, integer, 0);
        }, qualified =>
        {
            var write = Assignment(qualified);
            var member = Assert.IsType<MemberAccessExpression>(write.Target);
            Assert.Same(property, Assert.IsType<PropertyResult>(member.Member).Property);
            Assert.Same(meter, Assert.IsType<ThisExpression>(member.Receiver).Type);
            AssertInteger(write.Value, integer, 0);
        }, indexed =>
        {
            var write = Assignment(indexed);
            var index = Assert.IsType<IndexExpression>(write.Target);
            Assert.Same(indexer, index.Indexer);
            Assert.Same(meter, Assert.IsType<ThisExpression>(index.Receiver).Type);
            AssertInteger(index.Index, integer, 0);
            AssertInteger(write.Value, integer, 1);
        });
        checkAccessors(property.Getter!, property.Setter!);
        checkAccessors(indexer.Getter!, indexer.Setter!);
        AssertConstruction(BindLocal(f, "var m = new Meter();").Initializer, meter, f);

        void checkAccessors(PropertyAccessor getter, PropertyAccessor setter)
        {
            Assert.Collection(getter.Body!.Statements, statement =>
            {
                var write = Assignment(statement);
                Assert.Same(reads, Assert.IsType<FieldReferenceExpression>(write.Target).Field);
                var addition = Assert.IsType<BinaryExpression>(write.Value);
                Assert.Equal(BinaryOperatorKind.Add, addition.OperatorKind);
                Assert.Same(reads, Assert.IsType<FieldReferenceExpression>(addition.Left).Field);
                AssertInteger(addition.Right, integer, 1);
            }, statement =>
            {
                var returned = Assert.IsType<ReturnStatement>(statement);
                Assert.Same(stored, Assert.IsType<FieldReferenceExpression>(returned.Value).Field);
            });
            var store = Assignment(Assert.Single(setter.Body!.Statements));
            Assert.Same(stored, Assert.IsType<FieldReferenceExpression>(store.Target).Field);
            var value = Assert.IsType<LocalReferenceExpression>(store.Value);
            Assert.Equal("value", value.Local.Name);
            Assert.Same(integer, value.Type);
        }
    }

    [Fact]
    public void LedgerFirstKeepsItsReadonlyModifierAndDeclaredIndexer()
    {
        var f = new BindingFragments();
        var ledger = f.BuildClass("Ledger", """
            public class Ledger
            {
                public int cell;
                public int this[int i]
                {
                    get { return cell; }
                    set { cell = value; }
                }
                public readonly int First() { return this[0]; }
            }
            """);
        MemberBinder.BindAll([ledger], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var first = Assert.Single(ledger.MethodsList);
        var indexer = Assert.Single(ledger.IndexersList);
        var cell = Assert.Single(ledger.FieldsList);
        var integer = f.Built.Type("Int32");
        Assert.True(first.Modifiers.IsReadonly);
        var index = Assert.IsType<IndexExpression>(ReturnValue(first));
        Assert.Same(indexer, index.Indexer);
        Assert.Same(integer, index.ParameterType);
        AssertInteger(index.Index, integer, 0);
        Assert.Same(ledger, Assert.IsType<ThisExpression>(index.Receiver).Type);
        var get = Assert.IsType<ReturnStatement>(Assert.Single(indexer.Getter!.Body!.Statements));
        Assert.Same(cell, Assert.IsType<FieldReferenceExpression>(get.Value).Field);
        var put = Assignment(Assert.Single(indexer.Setter!.Body!.Statements));
        Assert.Same(cell, Assert.IsType<FieldReferenceExpression>(put.Target).Field);
        Assert.Equal("value", Assert.IsType<LocalReferenceExpression>(put.Value).Local.Name);
        AssertInstanceCall(f, "var l = new Ledger().First();", ledger, first);
    }

    [Fact]
    public void AnOwnArrayWriteRetainsTheLocalAllocatedInTheReadonlyBody()
    {
        var f = new BindingFragments();
        var (array, _, _) = HandBuiltRefinements.IndexedArray(f.Built);
        f.Register(array);
        var integer = f.Built.Type("Int32");
        var box = f.BuildClass("Box", """
            public class Box
            {
                public int v;
                public readonly Box(int x) { v = x; }
                public readonly int Scratch() { int[] tmp = [0, 0]; tmp[0] = 1; return tmp[0]; }
            }
            """);
        var scratch = Assert.Single(box.MethodsList);

        BodyBinder.BindDelegate(scratch, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(scratch.Modifiers.IsReadonly);
        var block = scratch.Body!;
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
        AssertInstanceCall(f, "var s2 = new Box(1).Scratch();", box, scratch, 1);
    }

    [Fact]
    public void AnOperatorAndFieldInAReadonlyBodyKeepTheirSelectedDeclarations()
    {
        var f = new BindingFragments();
        var vec = f.BuildStruct("Vec", """
            public struct Vec
            {
                public int x;
                public Vec(int x) { this.x = x; }
                public static Vec operator +(Vec a, Vec b) { return new Vec(a.x + b.x); }
                public readonly int Doubled() { return (this + this).x; }
            }
            """);
        var integer = f.Built.Type("Int32");
        MemberBinder.BindAll([vec], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var plus = Assert.Single(vec.OperatorsList);
        var doubled = Assert.Single(vec.MethodsList);
        var field = Assert.Single(vec.FieldsList);
        var constructor = Assert.Single(vec.ConstructorsList);
        Assert.Same(integer, field.Type);
        Assert.True(doubled.Modifiers.IsReadonly);
        Assert.True(plus.Modifiers.IsStatic);
        Assert.Equal(OperatorKind.Plus, plus.Kind);
        Assert.Same(vec, plus.ReturnType);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(plus.Body!.Statements));
        var created = Assert.IsType<NewExpression>(returned.Value);
        Assert.Same(constructor, created.Constructor);
        var addition = Assert.IsType<BinaryExpression>(Assert.Single(created.Arguments));
        Assert.Equal(BinaryOperatorKind.Add, addition.OperatorKind);
        Assert.Collection(new[] { addition.Left, addition.Right },
            left => checkProjection(left, plus.ParametersList[0]),
            right => checkProjection(right, plus.ParametersList[1]));
        var access = Assert.IsType<MemberAccessExpression>(ReturnValue(doubled));
        Assert.Same(field, Assert.IsType<FieldResult>(access.Member).Field);
        var sum = Assert.IsType<BinaryExpression>(access.Receiver);
        Assert.Same(plus, sum.Operator);
        Assert.Same(vec, Assert.IsType<ThisExpression>(sum.Left).Type);
        Assert.Same(vec, Assert.IsType<ThisExpression>(sum.Right).Type);
        AssertInstanceCall(f, "var d = new Vec(1).Doubled();", vec, doubled, 1);

        void checkProjection(Expression operand, Parameter parameter)
        {
            var projection = Assert.IsType<MemberAccessExpression>(operand);
            Assert.Same(field, Assert.IsType<FieldResult>(projection.Member).Field);
            Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(projection.Receiver).Local.Parameter);
        }
    }

    [Fact]
    public void ReadonlyParameterProjectionsKeepTheirOriginalReceiverAndMembers()
    {
        var f = new BindingFragments();
        var gauge = f.BuildClass("Gauge", """
            public class Gauge
            {
                public int n;
                public int Total { get; set; }
                public readonly int Peek() { return n; }
                public static int Through(readonly Gauge gauge) { return gauge.Peek() + gauge.Total + gauge.n; }
            }
            """);
        MemberBinder.BindAll([gauge], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var peek = Assert.Single(gauge.MethodsList, method => method.Name == "Peek");
        var through = Assert.Single(gauge.MethodsList, method => method.Name == "Through");
        var total = Assert.Single(gauge.PropertiesList);
        var field = Assert.Single(gauge.FieldsList);
        var parameter = Assert.Single(through.ParametersList);
        Assert.True(peek.Modifiers.IsReadonly);
        Assert.True(through.Modifiers.IsStatic);
        Assert.True(parameter.Modifier.IsReadonly);
        Assert.Same(gauge, parameter.Type);
        Assert.True(total.Getter?.IsAuto);
        Assert.True(total.Setter?.IsAuto);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(ReturnValue(peek)).Field);
        var sum = Assert.IsType<BinaryExpression>(ReturnValue(through));
        Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
        var left = Assert.IsType<BinaryExpression>(sum.Left);
        var call = Assert.IsType<InvocationExpression>(left.Left);
        var property = Assert.IsType<MemberAccessExpression>(left.Right);
        var read = Assert.IsType<MemberAccessExpression>(sum.Right);
        Assert.Same(peek, call.Method);
        Assert.Same(total, Assert.IsType<PropertyResult>(property.Member).Property);
        Assert.Same(field, Assert.IsType<FieldResult>(read.Member).Field);
        var local = Assert.IsType<LocalReferenceExpression>(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver).Local;
        Assert.False(local.IsReadonly);
        Assert.Same(parameter, local.Parameter);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(property.Receiver).Local);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(read.Receiver).Local);
        var caller = BindLocal(f, "var t = Gauge.Through(new Gauge());");
        var invocation = Assert.IsType<InvocationExpression>(caller.Initializer);
        Assert.Same(through, invocation.Method);
        Assert.Same(through.ReturnType, caller.Local.Type);
        Assert.Same(gauge, Assert.Single(invocation.ParameterTypes!));
        AssertConstruction(Assert.Single(invocation.Arguments), gauge, f);
    }

    [Fact]
    public void AReadonlyBlockCarriesItsModifierAndActualStoragewriteTarget()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = f.BuildClass("Box", """
            public class Box
            {
                public int v;
                public readonly Box(int x) { v = x; }
                public int Reader() { var r = 0; readonly { r = v; } return r; }
            }
            """);
        var field = Assert.Single(owner.FieldsList);
        var reader = Assert.Single(owner.MethodsList);
        BodyBinder.BindDelegate(reader, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(reader.Modifiers.IsReadonly);
        var local = Assert.IsType<LocalDeclarationStatement>(reader.Body!.Statements[0]);
        AssertInteger(local.Initializer, integer, 0);
        var block = Assert.IsType<Block>(reader.Body.Statements[1]);
        Assert.True(block.IsReadonly);
        var write = Assignment(Assert.Single(block.Statements));
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Value).Field);
        var returned = Assert.IsType<ReturnStatement>(reader.Body.Statements[2]);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(returned.Value).Local);
        AssertInstanceCall(f, "var r = new Box(1).Reader();", owner, reader, 1);
    }

    [Fact]
    public void ACoalescingWriteFromThisFieldKeepsTheLocalAndPresentType()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = f.BuildClass("Box", """
            public class Box
            {
                public int v;
                public readonly Box(int x) { v = x; }
                public readonly int Fallback() { int? spare = void; spare ??= v; return spare ?? 0; }
            }
            """);
        var field = Assert.Single(owner.FieldsList);
        var fallback = Assert.Single(owner.MethodsList);
        BodyBinder.BindDelegate(fallback, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(fallback.Modifiers.IsReadonly);
        var declaration = Assert.IsType<LocalDeclarationStatement>(fallback.Body!.Statements[0]);
        Assert.Same(integer, OptionalUnion.InnerType(declaration.Local.Type));
        var write = Assignment(fallback.Body.Statements[1]);
        Assert.True(write.IsCoalescing);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(field, Assert.IsType<FieldReferenceExpression>(write.Value).Field);
        Assert.Same(integer, write.Type);
        var returned = Assert.IsType<ReturnStatement>(fallback.Body.Statements[2]);
        var choice = Assert.IsType<CoalesceExpression>(returned.Value);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(choice.Left).Local);
        AssertInteger(choice.Right, integer, 0);
        AssertInstanceCall(f, "var fb = new Box(1).Fallback();", owner, fallback, 1);
    }

    [Fact]
    public void ABackingFieldWriteCarriesItsEnclosingProperty()
    {
        var f = new BindingFragments();
        var box = f.BuildClass("Box", """
            public class Box
            {
                public int v;
                public readonly Box(int x) { v = x; }
                public readonly int Score { get { return field; } set { field = value; } }
            }
            """);
        MemberBinder.BindAll([box], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var property = Assert.Single(box.PropertiesList);
        Assert.True(property.Modifiers.IsReadonly);
        Assert.False(property.Setter!.IsInit);
        var assignment = Assignment(Assert.Single(property.Setter.Body!.Statements));
        Assert.Same(property, Assert.IsType<BackingFieldReferenceExpression>(assignment.Target).Property);
        var input = Assert.IsType<LocalReferenceExpression>(assignment.Value);
        Assert.Equal("value", input.Local.Name);
        Assert.Same(property.Type, input.Type);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(property.Getter!.Body!.Statements));
        Assert.Same(property, Assert.IsType<BackingFieldReferenceExpression>(returned.Value).Property);
        var caller = BindLocal(f, "var s = new Box(1).Score;");
        var access = Assert.IsType<MemberAccessExpression>(caller.Initializer);
        Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Property);
        Assert.Same(property.Type, caller.Local.Type);
        AssertConstruction(access.Receiver, box, f, 1);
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
        f.Register(array);
        f.Register(userType);
        var erased = f.Built.Interner.GetOrCreateUnknownValue(integer);
        var storage = intrinsic ? (MistType)f.Built.Interner.GetOrCreateConstructedType(array, [integer, erased]) : userType;
        var writtenType = intrinsic ? "int[]" : "Storage";
        var gauge = f.BuildClass("Gauge",
            $"public class Gauge {{ public static void Fill(readonly {writtenType} slots) {{ slots[0] = 1; }} }}");
        var fill = Assert.Single(gauge.MethodsList);
        BodyBinder.BindDelegate(fill, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var parameter = Assert.Single(fill.ParametersList);
        Assert.True(fill.Modifiers.IsStatic);
        Assert.True(parameter.Modifier.IsReadonly);
        Assert.True(ConversionRelation.IsIdentity(storage, parameter.Type));
        var write = Assignment(Assert.Single(fill.Body!.Statements));
        var index = Assert.IsType<IndexExpression>(write.Target);
        var slots = Assert.IsType<LocalReferenceExpression>(index.Receiver).Local;
        Assert.False(slots.IsReadonly);
        Assert.Same(parameter, slots.Parameter);
        Assert.Same(intrinsic ? null : accessor, index.Indexer);
        Assert.Same(integer, index.Type);
        Assert.Equal(0, Assert.IsType<int>(Assert.IsType<LiteralExpression>(index.Index).Value));
        Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(write.Value).Value));
        if(intrinsic)
        {
            var parameterType = Assert.IsType<RefinedType>(index.ParameterType);
            Assert.Same(bounds, parameterType.Declaration);
            Assert.Same(erased, parameterType.Closing[length]);
            var caller = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(
                ParsedSyntax.Statement("Gauge.Fill([0]);"), f.Binding, f.Builder));
            var call = Assert.IsType<InvocationExpression>(caller.Expression);
            Assert.Same(fill, call.Method);
            Assert.True(ConversionRelation.IsIdentity(storage, Assert.Single(call.ParameterTypes!)));
            var argument = Assert.IsType<ArrayLiteralExpression>(Assert.Single(call.Arguments));
            Assert.Same(integer, argument.ElementType);
            AssertInteger(Assert.Single(argument.Elements), integer, 0);
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            Assert.Same(integer, index.ParameterType);
        }
    }

    private static LocalDeclarationStatement BindLocal(BindingFragments f, string text)
    {
        var statement = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return statement;
    }

    private static void AssertInstanceCall(BindingFragments f, string text, ConcreteType owner, Method method, params int[] arguments)
    {
        var caller = BindLocal(f, text);
        var call = Assert.IsType<InvocationExpression>(caller.Initializer);
        Assert.Same(method, call.Method);
        Assert.Same(method.ReturnType, caller.Local.Type);
        Assert.Empty(call.Arguments);
        AssertConstruction(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver, owner, f, arguments);
    }

    private static void AssertConstruction(Expression? expression, ConcreteType owner, BindingFragments f, params int[] arguments)
    {
        var creation = Assert.IsType<NewExpression>(expression);
        Assert.Same(owner, creation.Type);
        Assert.Same(owner.ConstructorsList.SingleOrDefault(), creation.Constructor);
        Assert.Equal(arguments.Length, creation.Arguments.Count);
        for(var index = 0; index < arguments.Length; index++)
        {
            AssertInteger(creation.Arguments[index], f.Built.Type("Int32"), arguments[index]);
        }
    }

    private static AssignmentExpression Assignment(Statement statement)
    {
        return Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(statement).Expression);
    }

    private static Expression? ReturnValue(Method method)
    {
        return Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements)).Value;
    }

    private static void AssertInteger(Expression? expression, IMistType type, int value)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(value, Assert.IsType<int>(literal.Value));
    }
}