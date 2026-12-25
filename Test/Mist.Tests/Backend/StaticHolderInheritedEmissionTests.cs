using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StaticHolderInheritedEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AClosureCallingAnAbsorbedStaticUsesCapturedHolderArguments(bool localFunction, bool factory)
    {
        var slots = new HandBuiltSlots();
        var ancestor = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Base<>"), "N", slots.Int);
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct(factory ? "Outer<,>" : "Outer<>"), "M", slots.Int);
        outer.BaseType = slots.Closed(ancestor, slots.Literal(5));
        var product = factory ? GenericDefaultShapes.Parameter(outer) : null;
        if(product is not null)
        {
            product.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
            outer.ConstructorsList.Add(new Constructor(outer.Name, outer, [], new MemberModifiers { IsStatic = true }));
        }

        var node = HandBuiltModel.Node();
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, method), [], slots.Int, method, null);
        var callable = new FunctionType([], slots.Int);
        var nested = new Method("Nested", slots.Int, [], default) { Body = HandBuiltModel.Block(new ReturnStatement(call, slots.Int)) };
        var lambda = new LambdaExpression(node, [], call, null, false, callable);
        var body = localFunction
            ? HandBuiltModel.Block(new LocalFunctionStatement(nested, []))
            : HandBuiltModel.Block(new ReturnStatement(lambda, callable));
        var member = new Method("Make", callable, [], default) { DeclaringType = outer };
        using var routes = SlotRoutes.Enter([outer.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([], product is null ? [] : [product]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(member, body, writer, diagnostics);

        var emitted = writer.ToString();
        Assert.Contains("var __Mǀcaptured = this.__M;", emitted, StringComparison.Ordinal);
        Assert.Contains(factory ? "Read(__Mǀcaptured, ǀ__construct_T_0)" : "Read(__Mǀcaptured)", emitted, StringComparison.Ordinal);
        Assert.Equal(factory, emitted.Contains("var ǀ__construct_T_0 = this.__construct_T_0;", StringComparison.Ordinal));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnAbsorbedBodyHandsTheHolderTheStructsOwnValueOfAParameterBothCarry()
    {
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var ancestor = new StructType("Base", "Probe", new Scope(ring.Scope), ring, null);
        var closing = new ConstructedType(ancestor, [], slots.Closed(ring, slots.Literal(7)));
        var derived = new StructType("Derived", "Probe", new Scope(ring.Scope), ring, null) { BaseType = closing };
        derived.ConstructorsList.Add(new Constructor("Derived", derived, [], new MemberModifiers { IsStatic = true }) { DeclaringType = derived });
        var node = HandBuiltModel.Node();
        var read = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, read), [], slots.Int, read, null);
        var member = new Method("Use", slots.Int, [], default) { DeclaringType = ancestor };
        using var routes = SlotRoutes.Enter([ring.TypeParametersList[0]]);
        using var inherited = SlotReach.OfInherited(InheritedSlots.Of(derived, new DiagnosticBag()));
        using var absorbed = TypeEmitter.Substituting([closing]);
        var writer = new CSharpWriter();

        BodyEmitter.EmitMethodBody(member, HandBuiltModel.Block(new ReturnStatement(call, slots.Int)), writer, new DiagnosticBag(), owner: derived);

        Assert.Contains("return Read(__N);", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AReadThroughThisGivesTheBaseClosingsValueWhereTheBareNameGivesTheEnclosingTypes()
    {
        var slots = new HandBuiltSlots();
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "N", slots.Int);
        var sub = (StructType)HandBuiltSlots.Generic(new StructType("Sub<>", "Probe", new Scope(outer.Scope), outer, null), "M", slots.Int);
        var n = outer.TypeParametersList[0];
        var closing = slots.Closed(outer, sub.TypeParametersList[0]);
        sub.BaseType = closing;
        var node = HandBuiltModel.Node();
        var through = new MemberAccessExpression(node, new ThisExpression(node, sub), "N", slots.Int, member: new TypeResult(n, [closing]));
        var member = new Method("Mine", slots.Int, [], default) { DeclaringType = sub };
        using var routes = SlotRoutes.Enter([n, sub.TypeParametersList[0]]);
        using var inherited = SlotReach.OfInherited(InheritedSlots.Of(sub, new DiagnosticBag()));
        var writer = new CSharpWriter();

        BodyEmitter.EmitMethodBody(member, HandBuiltModel.Block(new ReturnStatement(through, slots.Int)), writer, new DiagnosticBag());
        BodyEmitter.EmitMethodBody(member, HandBuiltModel.Block(new ReturnStatement(new TypeReferenceExpression(node, n), slots.Int)), writer, new DiagnosticBag());

        Assert.Contains("return ((int)(__M));", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("return __N;", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedStaticMethodGroupBindsTheHoldersConstructorFactory()
    {
        var slots = new HandBuiltSlots();
        var ancestor = HandBuiltModel.Struct("Base");
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<,>"), "M", slots.Int);
        outer.BaseType = ancestor;
        var product = GenericDefaultShapes.Parameter(outer);
        product.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        outer.ConstructorsList.Add(new Constructor(outer.Name, outer, [], new MemberModifiers { IsStatic = true }));
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([outer.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([], [product]);
        using var enclosing = BodyEmitter.Within(outer);
        var diagnostics = new DiagnosticBag();

        var output = BodyEmitter.Render(group, diagnostics);

        Assert.Matches(@"Read\(__e\d+, __e\d+\)", output);
        Assert.Contains("((int)(__M), (System.Func<int, T>)(__construct_T_0)) switch", output, StringComparison.Ordinal);
        Assert.False(diagnostics.HasErrors);
    }

    [Fact]
    public void AQualifiedCallThroughARuntimeClosingSelectsTheCopiedOrOriginalMethod()
    {
        var slots = new HandBuiltSlots();
        var ancestor = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Base<>"), "N", slots.Int);
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "M", slots.Int);
        outer.BaseType = slots.Closed(ancestor, slots.Literal(5));
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var refinements = new SlotRefinements();
        refinements.Keep(capture, IntegralSet.Everything);
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(ancestor, capture.Value));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, slots.Int);
        var invocation = new InvocationExpression(HandBuiltModel.Node(), access, [], slots.Int, method, null);
        using var routes = SlotRoutes.Enter([ancestor.TypeParametersList[0], outer.TypeParametersList[0]]);
        using var predicates = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);
        using var enclosing = BodyEmitter.Within(outer);
        using var copying = BodyEmitter.CopyingStatics(outer, ancestor);
        using var holder = SlotReach.OfAbsorbingHolder(outer);
        var diagnostics = new DiagnosticBag();

        var emitted = BodyEmitter.Render(invocation, diagnostics);

        Assert.Contains("EqualityComparer<int>.Default.Equals(n, 5)", emitted, StringComparison.Ordinal);
        Assert.Contains("? Probe.Outer<TM>.Read(__holderǀ__M) : Probe.Base<", emitted, StringComparison.Ordinal);
        Assert.EndsWith(".Read(n))", emitted, StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(5, "Probe.Outer<TM>.Bump(__holderǀ__M)")]
    [InlineData(6, "Probe.Base<Const_6>.Bump(6)")]
    public void AQualifiedCallInACopyUsesSlotsFromTheTypeItTargets(int value, string expected)
    {
        var slots = new HandBuiltSlots();
        var ancestor = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Base<>"), "N", slots.Int);
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "M", slots.Int);
        outer.BaseType = slots.Closed(ancestor, slots.Literal(5));
        var method = new Method("Bump", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(ancestor, slots.Literal(value)));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, slots.Int);
        var invocation = new InvocationExpression(HandBuiltModel.Node(), access, [], slots.Int, method, null);
        using var routes = SlotRoutes.Enter([ancestor.TypeParametersList[0], outer.TypeParametersList[0]]);
        using var enclosing = BodyEmitter.Within(outer);
        using var copying = BodyEmitter.CopyingStatics(outer, ancestor);
        using var holder = SlotReach.OfAbsorbingHolder(outer);
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(invocation, diagnostics));
        Assert.False(diagnostics.HasErrors);
    }

    [Theory]
    [InlineData("N", false, false)]
    [InlineData("M", false, false)]
    [InlineData("N", true, false)]
    [InlineData("M", true, false)]
    [InlineData("N", false, true)]
    [InlineData("M", false, true)]
    [InlineData("N", true, true)]
    [InlineData("M", true, true)]
    public void AQualifiedInheritedStaticCallPassesItsOwnersSlotValue(string name, bool chain, bool isClass)
    {
        var slots = new HandBuiltSlots();
        var ancestor = type("Base<>", "N");
        var middle = type("Middle<>", "K");
        var outer = type("Outer<>", name);
        var closedBase = slots.Closed(ancestor, slots.Literal(5));
        middle.BaseType = closedBase;
        outer.BaseType = chain ? slots.Closed(middle, slots.Literal(7)) : closedBase;
        var method = new Method("S", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(outer, slots.Literal(15)));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, slots.Int);
        var invocation = new InvocationExpression(HandBuiltModel.Node(), access, [], slots.Int, method, null);
        using var routes = SlotRoutes.Enter([ancestor.TypeParametersList[0], middle.TypeParametersList[0]]);
        var diagnostics = new DiagnosticBag();

        var arguments = BodyEmitter.CallSlotArguments(invocation, diagnostics);

        Assert.Equal("5", Assert.Single(arguments));
        Assert.False(diagnostics.HasErrors);

        ConcreteType type(string typeName, string parameter)
        {
            return (ConcreteType)HandBuiltSlots.Generic(isClass ? HandBuiltModel.Class(typeName) : HandBuiltModel.Struct(typeName), parameter, slots.Int);
        }
    }

    [Theory]
    [InlineData("N", false, false)]
    [InlineData("M", false, false)]
    [InlineData("N", true, false)]
    [InlineData("M", true, false)]
    [InlineData("N", false, true)]
    [InlineData("M", false, true)]
    [InlineData("N", true, true)]
    [InlineData("M", true, true)]
    public void HeldMembersKeepTheirBaseClosingWhileOwnMembersKeepTheirSlot(string name, bool routedBase, bool deferred)
    {
        var slots = new HandBuiltSlots();
        var ancestor = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Base<>"), "N", slots.Int);
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), name, slots.Int);
        var baseN = ancestor.TypeParametersList[0];
        var own = outer.TypeParametersList[0];
        var closing = slots.Closed(ancestor, slots.Literal(5));
        outer.BaseType = closing;
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };
        var read = new TypeReferenceExpression(HandBuiltModel.Node(), baseN);
        var field = new Field("F", slots.Int, OwnershipKind.Unrestricted, modifiers) { DeclaringType = ancestor, Initializer = deferred ? defer(read) : read };
        var property = new Property("P", slots.Int, modifiers)
        {
            Getter = new PropertyAccessor { ExpressionBody = read },
        };
        var auto = new Property("Auto", slots.Int, modifiers)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Initializer = read,
        };
        var mine = new Field("Mine", slots.Int, OwnershipKind.Unrestricted, modifiers)
        {
            DeclaringType = outer,
            Initializer = new TypeReferenceExpression(HandBuiltModel.Node(), own),
        };
        var flattened = new FlattenedStruct(
            [new FlattenedField(field, slots.Int, Accessibility.Public) { DeclaringStruct = ancestor, Path = [closing] },
             new FlattenedField(mine, slots.Int, Accessibility.Public) { DeclaringStruct = outer }],
            [], [property, auto])
        {
            PropertyPaths = new Dictionary<Property, IReadOnlyList<ConstructedType>>
            {
                [property] = [closing],
                [auto] = [closing],
            },
        };
        using var routes = SlotRoutes.Enter(routedBase ? [baseN, own] : [own]);
        using var inherited = SlotReach.OfInheritedStatics(routedBase ? [new InheritedSlot(baseN, "unused", "5", true)] : []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        StaticHolderEmitter.Emit(outer, flattened, false, writer, diagnostics, ref anyEmitted);

        var output = writer.ToString();
        Assert.True(anyEmitted);
        Assert.False(diagnostics.HasErrors);
        Assert.Contains(routedBase ? "get => 5;" : "get => ((int)5);", output, StringComparison.Ordinal);
        Assert.Contains(deferred ? "this.F = __InitializeF();" : routedBase ? "this.F = 5;" : "this.F = ((int)5);", output, StringComparison.Ordinal);

        if(deferred)
        {
            Assert.Contains("private int __InitializeF()", output, StringComparison.Ordinal);
            Assert.Contains(routedBase ? ", 5);" : ", ((int)5));", output, StringComparison.Ordinal);
        }

        Assert.Contains(routedBase ? "this.Auto = 5;" : "this.Auto = ((int)5);", output, StringComparison.Ordinal);
        Assert.Contains($"this.Mine = __{name};", output, StringComparison.Ordinal);
        Assert.DoesNotContain("TN.Value", output, StringComparison.Ordinal);

        Expression defer(Expression value)
        {
            var unit = slots.Refinements.Built.Type("Void");
            var tick = new Method("Tick", unit, [], modifiers) { DeclaringType = ancestor };
            var choose = new Method("Choose", slots.Int, [new Parameter("unit", unit), new Parameter("value", slots.Int)], modifiers) { DeclaringType = ancestor };
            var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), tick), [], unit, tick, null);
            return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), choose), [call, value], slots.Int, choose, null);
        }
    }
}