using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyParameterReceiverTests
{
    private const string CallsMutable = "MIST0253";
    private const string FieldAssigned = "MIST0252";
    private const string SetsProperty = "MIST0254";

    private readonly HandBuiltModel model = new();
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly ClassType integer;
    private readonly Field count;
    private readonly Field inner;
    private readonly Method bump;
    private readonly Method peek;
    private readonly Property level;
    private readonly Property fixedLevel;
    private readonly Property self;
    private readonly Property view;
    private readonly Field action;
    private readonly Indexer slots;

    public ReadonlyParameterReceiverTests()
    {
        integer = model.Type("Int32");
        count = Member(new Field("Count", integer, default, default) { DeclaringType = counter });
        inner = Member(new Field("Inner", counter, default, default) { DeclaringType = counter });
        var writes = HandBuiltModel.Block(new ExpressionStatement(Write(new FieldReferenceExpression(HandBuiltModel.Node(), count))));
        bump = new Method("Bump", integer, [], default) { Body = writes, DeclaringType = counter };
        peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), count), integer)),
            DeclaringType = counter,
        };
        counter.MethodsList.AddRange([bump, peek]);
        level = Auto("Level", integer, default);
        fixedLevel = Auto("Fixed", integer, new MemberModifiers { IsReadonly = true });
        self = new Property("Self", counter, default)
        {
            Getter = new PropertyAccessor { Body = writes },
            DeclaringType = counter,
        };
        view = new Property("View", counter, default) { Getter = new PropertyAccessor { IsAuto = true }, DeclaringType = counter };
        action = Member(new Field("Action", new FunctionType([], integer, isPure: false), default, default) { DeclaringType = counter });
        slots = new Indexer(integer, [new Parameter("index", integer)], default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { Body = writes },
            DeclaringType = counter,
        };
    }

    [Theory]
    [InlineData("c.Inner.Bump()", CallsMutable, "Cannot call 'Bump' on 'c.Inner', reached through readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Inner.Inner.Bump()", CallsMutable, "Cannot call 'Bump' on 'c.Inner.Inner', reached through readonly parameter 'c': it is not readonly.")]
    [InlineData("c.View.Bump()", CallsMutable, "Cannot call 'Bump' on 'c.View', reached through readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Inner.Count = 1", FieldAssigned, "Cannot assign to field 'Count' of 'c.Inner', reached through readonly parameter 'c'.")]
    [InlineData("c.Inner.Inner.Count = 1", FieldAssigned, "Cannot assign to field 'Count' of 'c.Inner.Inner', reached through readonly parameter 'c'.")]
    [InlineData("c.Inner.Level = 1", SetsProperty, "Cannot set 'Level' on 'c.Inner', reached through readonly parameter 'c': a readonly parameter admits no setter.")]
    [InlineData("c.Inner[0] = 1", SetsProperty, "Cannot set 'this[]' on 'c.Inner', reached through readonly parameter 'c': a readonly parameter admits no setter.")]
    public void AMutationReachedThroughAReadonlyParameterIsRefusedNamingTheReceiver(string shape, string expected, string message)
    {
        var finding = Assert.Single(Analyze(shape, ParameterKind.Readonly));

        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(message, finding.Message);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData("(c.Inner ?? d).Count = 1", FieldAssigned, "Cannot assign to field 'Count' of 'c.Inner', reached through readonly parameter 'c'.")]
    [InlineData("(c.Inner ?? d).Level = 1", SetsProperty, "Cannot set 'Level' on 'c.Inner', reached through readonly parameter 'c': a readonly parameter admits no setter.")]
    [InlineData("(c.Inner ?? d).Bump()", CallsMutable, "Cannot call 'Bump' on 'c.Inner', reached through readonly parameter 'c': it is not readonly.")]
    public void AMutationThroughACoalescedReceiverIsRefusedNamingTheOperandFromTheReadonlyParameter(string shape, string expected, string message)
    {
        var finding = Assert.Single(Analyze(shape, ParameterKind.Readonly));

        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(message, finding.Message);
        Assert.Empty(Analyze(shape, ParameterKind.Plain));
    }

    [Theory]
    [InlineData("c.Bump()", "Cannot call 'Bump' on readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Count = 1", "Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("c.Count... = 1", "Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("c.Level = 1", "Cannot set 'Level' on readonly parameter 'c': a readonly parameter admits no setter.")]
    public void AMutationDirectlyOnAReadonlyParameterKeepsItsMessage(string shape, string message)
    {
        Assert.Equal(message, Assert.Single(Analyze(shape, ParameterKind.Readonly)).Message);
    }

    [Fact]
    public void AFieldWriteThroughAReadonlyRefParameterIsRefusedAtAnyDepth()
    {
        Assert.Equal(FieldAssigned, Assert.Single(Analyze("c.Inner.Count = 1", ParameterKind.ReadonlyRef)).Number.Value);
    }

    [Theory]
    [InlineData("c.Inner.Peek()")]
    [InlineData("var read = c.Inner.Count")]
    [InlineData("var read = c.View")]
    public void AReadOrAReadonlyAccessThroughAReadonlyParameterIsAdmitted(string shape)
    {
        Assert.Empty(Analyze(shape, ParameterKind.Readonly));
    }

    [Theory]
    [InlineData("var read = c.Self", "Cannot call 'Self' on readonly parameter 'c': it is not readonly.")]
    [InlineData("c is { Self: var s }", "Cannot call 'Self' on readonly parameter 'c': it is not readonly.")]
    [InlineData("var bound = c.Bump", "Cannot call 'Bump' on readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Action()", "Cannot call 'Invoke' on 'c.Action', reached through readonly parameter 'c': it is not readonly.")]
    public void AGetterMethodGroupOrStoredFunctionOnAReadonlyParameterIsRefusedAsACallIs(string shape, string message)
    {
        var finding = Assert.Single(Analyze(shape, ParameterKind.Readonly));

        Assert.Equal(CallsMutable, finding.Number.Value);
        Assert.Equal(message, finding.Message);
        Assert.Empty(Analyze(shape, ParameterKind.Plain));
    }

    [Theory]
    [InlineData("var read = c.Self")]
    [InlineData("c is { Self: var s }")]
    public void InAReadonlyMemberAMemberUsedOnAReadonlyParameterIsOneComplaintFromTheContext(string shape)
    {
        var finding = Assert.Single(Analyze(shape, ParameterKind.Readonly, readonlyMember: true));

        Assert.Equal("MIST0257", finding.Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadonlySetterIsRefusedAsAReadonlyPropertyWhateverTheParameter(bool isReadonly)
    {
        var finding = Assert.Single(Analyze("c.Inner.Fixed = 1", isReadonly ? ParameterKind.Readonly : ParameterKind.Plain));

        Assert.Equal("MIST0687", finding.Number.Value);
        Assert.Equal("Cannot set readonly property 'Fixed' outside a constructor of 'Counter'.", finding.Message);
    }

    [Theory]
    [InlineData("c.Inner.Bump()")]
    [InlineData("c.Inner.Count = 1")]
    [InlineData("c.Inner.Level = 1")]
    [InlineData("c.Inner[0] = 1")]
    public void TheSameChainFromAPlainParameterStaysMutable(string shape)
    {
        Assert.Empty(Analyze(shape, ParameterKind.Plain));
    }

    [Theory]
    [InlineData("c.Bump()", CallsMutable, "Cannot call 'Bump' on readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Inner.Bump()", CallsMutable, "Cannot call 'Bump' on 'c.Inner', reached through readonly parameter 'c': it is not readonly.")]
    [InlineData("var read = c.Self", CallsMutable, "Cannot call 'Self' on readonly parameter 'c': it is not readonly.")]
    [InlineData("c.Level = 1", SetsProperty, "Cannot set 'Level' on readonly parameter 'c': a readonly parameter admits no setter.")]
    [InlineData("c.Inner.Level = 1", SetsProperty, "Cannot set 'Level' on 'c.Inner', reached through readonly parameter 'c': a readonly parameter admits no setter.")]
    public void ACallOrSetterThroughAReadonlyRefParameterIsRefusedAsThroughOnePassedByValue(string shape, string expected, string message)
    {
        var finding = Assert.Single(Analyze(shape, ParameterKind.ReadonlyRef));

        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(message, finding.Message);
    }

    [Theory]
    [InlineData("c.Bump()")]
    [InlineData("c.Inner.Bump()")]
    [InlineData("var read = c.Self")]
    [InlineData("c.Level = 1")]
    [InlineData("c.Inner.Level = 1")]
    public void ACallOrSetterThroughAReadonlyRefParameterOfAnOwnedTypeIsLeftToTheReferenceRules(string shape)
    {
        counter.Modifiers = new MemberModifiers { IsOwned = true };

        Assert.Empty(Analyze(shape, ParameterKind.ReadonlyRef));
    }

    [Theory]
    [InlineData(true, "Cannot set 'W' on readonly parameter 's': a readonly parameter admits no setter.")]
    [InlineData(false, null)]
    public void AnAutoPropertyOfAStructIsSetThroughARefParameterOnlyWhenTheParameterIsNotReadonly(bool isReadonly, string? message)
    {
        var point = HandBuiltModel.Struct("Pt");
        var width = new Property("W", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = point };
        point.PropertiesList.Add(width);
        var modifier = new ParameterModifier(isReadonly, true, OwnershipKind.Unrestricted, isReadonly ? ByRefDirection.In : ByRefDirection.Ref);
        var s = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("s", point) { IsRef = true, Parameter = new Parameter("s", point, modifier) });
        var set = new MemberAccessExpression(HandBuiltModel.Node(37), s, width.Name, integer, member: new PropertyResult(width, point, []));
        var body = HandBuiltModel.Block(new ExpressionStatement(Write(set)));
        var method = new Method("Set", integer, [], new MemberModifiers { IsStatic = true }) { Body = body, DeclaringType = counter };

        var findings = model.Analyze(new ReadonlyAnalyzer(), body, owner: counter, member: method);

        if(message is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(SetsProperty, finding.Number.Value);
        Assert.Equal(message, finding.Message);
    }

    [Fact]
    public void InAReadonlyMemberADeepChainIsOneComplaintFromTheContext()
    {
        var finding = Assert.Single(Analyze("c.Inner.Bump()", ParameterKind.Readonly, readonlyMember: true));

        Assert.Equal("MIST0257", finding.Number.Value);
    }

    [Theory]
    [InlineData("element", false, "field", FieldAssigned)]
    [InlineData("element", false, "replace", FieldAssigned)]
    [InlineData("element", false, "call", CallsMutable)]
    [InlineData("slice", false, "setter", FieldAssigned)]
    [InlineData("slice", false, "call", CallsMutable)]
    [InlineData("slice", true, "call", CallsMutable)]
    [InlineData("slice method", false, "field", FieldAssigned)]
    [InlineData("ref return", false, "field", FieldAssigned)]
    [InlineData("ref return", false, "replace", FieldAssigned)]
    [InlineData("ref return", false, "call", CallsMutable)]
    [InlineData("returned span", false, "field", FieldAssigned)]
    [InlineData("returned span", false, "call", CallsMutable)]
    [InlineData("returned span", false, "read", null)]
    [InlineData("returned wrapper", false, "field", FieldAssigned)]
    [InlineData("returned wrapper", false, "call", CallsMutable)]
    [InlineData("returned wrapper", false, "read", null)]
    [InlineData("returned wrapper", false, "readonly call", null)]
    [InlineData("returned class", false, "field", FieldAssigned)]
    [InlineData("returned class", false, "call", CallsMutable)]
    [InlineData("returned class", false, "read", null)]
    [InlineData("returned tuple", false, "field", FieldAssigned)]
    [InlineData("returned tuple", false, "call", CallsMutable)]
    [InlineData("returned tuple", false, "readonly call", null)]
    [InlineData("slice", false, "readonly call", null)]
    [InlineData("ref return", false, "read", null)]
    public void WritesAndMutableCallsThroughViewsAndResultsAreRefused(string shape, bool isRef, string operation, string? diagnostic)
    {
        var view = View(shape, isReadonly: true, isRef);
        var body = HandBuiltModel.Block(new ExpressionStatement(Apply(view, operation)));
        var findings = model.Analyze(new ReadonlyAnalyzer(), body);

        if(diagnostic is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(diagnostic, finding.Number.Value);
        Assert.Contains("readonly parameter 'p'", finding.Message);
    }

    [Theory]
    [InlineData("element", true, "field", FieldAssigned)]
    [InlineData("slice", true, "setter", FieldAssigned)]
    [InlineData("ref return", true, "field", FieldAssigned)]
    [InlineData("element", true, "call", CallsMutable)]
    [InlineData("ref return", true, "call", CallsMutable)]
    [InlineData("element", true, "read", null)]
    [InlineData("ref return", true, "readonly call", null)]
    [InlineData("element", false, "field", null)]
    [InlineData("ref return", false, "call", null)]
    public void AClassReferenceReturnedByValueRetainsItsViewAccess(string shape, bool isReadonly, string operation, string? diagnostic)
    {
        var receiver = ByValueResult(View(shape, isReadonly));
        var findings = model.Analyze(new ReadonlyAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(Apply(receiver, operation))));

        if(diagnostic is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(diagnostic, finding.Number.Value);
        Assert.Contains(".BoxView()", finding.Message);
        Assert.Contains("readonly parameter 'p'", finding.Message);
    }

    [Theory]
    [InlineData("element", false, "call", "Bump")]
    [InlineData("ref return", false, "call", "Bump")]
    [InlineData("returned span", false, "call", "Bump")]
    [InlineData("returned tuple", false, "call", "Bump")]
    [InlineData("slice", true, "call", "Bump")]
    [InlineData("element", true, "getter", "Self")]
    [InlineData("ref return", true, "bound method", "Bump")]
    [InlineData("element", false, "slice call", "Slice")]
    public void AReadonlyBlockNamesTheParameterForAMutableCallThroughAViewOrResult(string shape, bool throughResult, string operation, string member)
    {
        var view = View(shape, isReadonly: true);
        var receiver = throughResult ? ByValueResult(view) : view;
        var block = HandBuiltModel.Block(new ExpressionStatement(Apply(receiver, operation)));
        block.IsReadonly = true;

        var finding = Assert.Single(model.Analyze(new ReadonlyAnalyzer(), HandBuiltModel.Block(block)));

        Assert.Equal(CallsMutable, finding.Number.Value);
        Assert.Contains($"Cannot call '{member}'", finding.Message);
        Assert.Contains("readonly parameter 'p'", finding.Message);
    }

    [Theory]
    [InlineData("element", true, false)]
    [InlineData("slice", true, false)]
    [InlineData("ref return", true, false)]
    [InlineData("element", false, false)]
    [InlineData("ref return", false, false)]
    [InlineData("slice", true, true)]
    [InlineData("ref return", true, true)]
    [InlineData("slice", false, true)]
    [InlineData("returned span slice", true, false)]
    [InlineData("returned span slice", false, false)]
    [InlineData("returned wrapper", true, false)]
    [InlineData("returned wrapper", false, false)]
    [InlineData("returned class", true, false)]
    [InlineData("returned class", false, false)]
    [InlineData("returned tuple", true, false)]
    [InlineData("returned tuple", false, false)]
    public void WritableRefBindingChecksTheSourceOfTheViewOrResult(string shape, bool isReadonly, bool throughResult)
    {
        var view = View(shape, isReadonly);
        var source = shape switch
        {
            "returned span slice" or "returned wrapper" or "returned class" or "returned tuple" => FieldOf(view, count),
            _ when throughResult => FieldOf(ByValueResult(view), count),
            _ => view,
        };
        var alias = new LocalVariable("alias", source.Type) { IsRef = true, Referent = source };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, source));
        var findings = model.Analyze(new PositionAnalyzer(), body);

        if(isReadonly)
        {
            var finding = Assert.Single(findings);
            Assert.Equal(FieldAssigned, finding.Number.Value);
            Assert.Contains("readonly parameter 'p'", finding.Message);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("returned class")]
    [InlineData("returned tuple")]
    public void ResultsFromPlainParametersStayMutable(string shape)
    {
        var view = View(shape, isReadonly: false);
        var body = HandBuiltModel.Block(new ExpressionStatement(Write(FieldOf(view, count))), new ExpressionStatement(Call(view, bump)));

        Assert.Empty(model.Analyze(new ReadonlyAnalyzer(), body));
    }

    private InvocationExpression ByValueResult(Expression receiver)
    {
        return Call(receiver, new Method("BoxView", counter, [], new MemberModifiers { IsReadonly = true }));
    }

    private Expression Apply(Expression receiver, string operation)
    {
        return operation switch
        {
            "field" => Write(FieldOf(receiver, count)),
            "replace" => new AssignmentExpression(receiver.Node, receiver, new DefaultExpression(receiver.Node, receiver.Type), receiver.Type),
            "setter" => Write(PropertyOf(receiver, level)),
            "call" => Call(receiver, bump),
            "readonly call" => Call(receiver, peek),
            "read" => FieldOf(receiver, count),
            "getter" => PropertyOf(receiver, self),
            "bound method" => new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, bump, UnknownType.Instance),
            "slice call" => MutableSlice(receiver),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    private IndexExpression MutableSlice(Expression receiver)
    {
        var slice = new Method("Slice", counter, [], default) { Body = bump.Body, DeclaringType = counter };
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(model.Type("Range")), counter)
        {
            Slice = new CountedSlice(fixedLevel, null, slice),
        };
    }

    private Expression View(string shape, bool isReadonly, bool isRef = false)
    {
        var node = HandBuiltModel.Node();
        var spanDefinition = new StructType(WellKnownTypes.Span.Name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var span = new ConstructedType(spanDefinition, [counter, UnknownType.Instance]);
        var type = shape switch
        {
            "ref return" or "returned class" or "returned tuple" => (IMistType)counter,
            "returned span" or "returned span slice" or "returned wrapper" => HandBuiltModel.Struct("Outer"),
            _ => span,
        };
        var modifier = new ParameterModifier(isReadonly, isRef, OwnershipKind.Unrestricted, isRef ? ByRefDirection.In : ByRefDirection.None);
        var root = new LocalReferenceExpression(node, new LocalVariable("p", type)
        {
            IsRef = isRef,
            Parameter = new Parameter("p", type, modifier),
        });
        if(shape == "ref return")
        {
            return Call(root, new Method("At", counter, [], new MemberModifiers { IsRef = true, IsReadonly = true }));
        }

        if(shape == "returned class")
        {
            return ByValueResult(root);
        }

        if(shape == "returned tuple")
        {
            var tuple = new TupleType([counter, integer]);
            var result = Call(root, new Method("GetPair", tuple, [], new MemberModifiers { IsReadonly = true }));
            var field = tuple.PositionalFields[0];
            return new MemberAccessExpression(node, result, field.Name, field.Type, member: new FieldResult(field, tuple, []));
        }

        if(shape == "returned wrapper")
        {
            var wrapper = HandBuiltModel.Struct("Inner");
            wrapper.Modifiers = new MemberModifiers { IsRef = true };
            var outer = (StructType)type;
            outer.Modifiers = new MemberModifiers { IsRef = true };
            var item = new Field("Item", wrapper, default, default) { DeclaringType = outer };
            outer.FieldsList.Add(item);
            var cells = new Field("Cells", span, default, default) { DeclaringType = wrapper };
            wrapper.FieldsList.Add(cells);
            var getter = new Method("GetItem", wrapper, [], new MemberModifiers { IsReadonly = true }) { DeclaringType = outer };
            var data = FieldOf(Call(root, getter), cells);
            return new IndexExpression(node, data, HandBuiltModel.Literal(integer, 0L), counter);
        }

        Expression view = shape is "returned span" or "returned span slice"
            ? Call(root, new Method("GetSpan", span, [], new MemberModifiers { IsReadonly = true }))
            : root;
        var receiver = shape switch
        {
            "slice" or "returned span slice" => new IndexExpression(node, view, HandBuiltModel.Literal(model.Type("Range")), span),
            "slice method" => Call(view, new Method("Slice", span, [], new MemberModifiers { IsReadonly = true })),
            _ => view,
        };
        return new IndexExpression(node, receiver, HandBuiltModel.Literal(integer, 0L), counter);
    }

    private enum ParameterKind
    {
        Plain,
        Readonly,
        ReadonlyRef,
    }

    private IReadOnlyList<Diagnostic> Analyze(string shape, ParameterKind kind, bool readonlyMember = false)
    {
        var isRef = kind == ParameterKind.ReadonlyRef;
        var modifier = new ParameterModifier(kind != ParameterKind.Plain, isRef, OwnershipKind.Unrestricted, isRef ? ByRefDirection.In : ByRefDirection.None);
        var c = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", counter) { IsRef = isRef, Parameter = new Parameter("c", counter, modifier) });
        var statement = Statement(shape, c);
        var body = HandBuiltModel.Block(statement);
        var method = new Method("Touch", integer, [], new MemberModifiers { IsReadonly = readonlyMember, IsStatic = true })
        {
            Body = body,
            DeclaringType = counter,
        };

        return model.Analyze(new ReadonlyAnalyzer(), body, owner: counter, member: method);
    }

    private Statement Statement(string shape, LocalReferenceExpression c)
    {
        return shape switch
        {
            "c.Bump()" => new ExpressionStatement(Call(c, bump)),
            "c.Inner.Bump()" => new ExpressionStatement(Call(FieldOf(c, inner), bump)),
            "c.Inner.Inner.Bump()" => new ExpressionStatement(Call(FieldOf(FieldOf(c, inner), inner), bump)),
            "c.View.Bump()" => new ExpressionStatement(Call(PropertyOf(c, view), bump)),
            "c.Inner.Peek()" => new ExpressionStatement(Call(FieldOf(c, inner), peek)),
            "c.Count = 1" => new ExpressionStatement(Write(FieldOf(c, count, 37))),
            "c.Count... = 1" => new ExpressionStatement(Write(new SpreadExpression(HandBuiltModel.Node(), FieldOf(c, count, 37), integer))),
            "c.Inner.Count = 1" => new ExpressionStatement(Write(FieldOf(FieldOf(c, inner), count, 37))),
            "c.Inner.Inner.Count = 1" => new ExpressionStatement(Write(FieldOf(FieldOf(FieldOf(c, inner), inner), count, 37))),
            "c.Level = 1" => new ExpressionStatement(Write(PropertyOf(c, level, 37))),
            "c.Inner.Level = 1" => new ExpressionStatement(Write(PropertyOf(FieldOf(c, inner), level, 37))),
            "c.Inner.Fixed = 1" => new ExpressionStatement(Write(PropertyOf(FieldOf(c, inner), fixedLevel, 37))),
            "c.Inner[0] = 1" => new ExpressionStatement(Write(
                new IndexExpression(HandBuiltModel.Node(37), FieldOf(c, inner), HandBuiltModel.Literal(integer, 0L), integer) { Indexer = slots })),
            "(c.Inner ?? d).Count = 1" => new ExpressionStatement(Write(FieldOf(Coalesced(c), count, 37))),
            "(c.Inner ?? d).Level = 1" => new ExpressionStatement(Write(PropertyOf(Coalesced(c), level, 37))),
            "(c.Inner ?? d).Bump()" => new ExpressionStatement(Call(Coalesced(c), bump)),
            "var read = c.Inner.Count" => new LocalDeclarationStatement(new LocalVariable("read", integer), FieldOf(FieldOf(c, inner), count)),
            "var read = c.Self" => new LocalDeclarationStatement(new LocalVariable("read", counter), PropertyOf(c, self)),
            "var read = c.View" => new LocalDeclarationStatement(new LocalVariable("read", counter), PropertyOf(c, view)),
            "c is { Self: var s }" => new ExpressionStatement(new IsPatternExpression(HandBuiltModel.Node(), c, new PropertyPattern(HandBuiltModel.Node(), counter,
                [new PropertySubpattern(HandBuiltModel.Node(), self.Name, new CatchAllPattern(HandBuiltModel.Node(), counter, new LocalVariable("s", counter)),
                    counter, new PropertyResult(self, counter, []))]), model.Type("Boolean"))),
            "var bound = c.Bump" => new LocalDeclarationStatement(new LocalVariable("bound", action.Type),
                new FunctionReferenceExpression(HandBuiltModel.Node(), c, bump, action.Type)),
            "c.Action()" => new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), FieldOf(c, action), [], integer, null, [])),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private CoalesceExpression Coalesced(LocalReferenceExpression c)
    {
        var d = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("d", counter) { Parameter = new Parameter("d", counter) });
        return new CoalesceExpression(HandBuiltModel.Node(), FieldOf(c, inner), d, counter);
    }

    private Field Member(Field field)
    {
        counter.FieldsList.Add(field);
        return field;
    }

    private Property Auto(string name, ClassType type, MemberModifiers modifiers)
    {
        return new Property(name, type, modifiers)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = counter,
        };
    }

    private static InvocationExpression Call(Expression receiver, Method method)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }

    private static MemberAccessExpression FieldOf(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private MemberAccessExpression PropertyOf(Expression receiver, Property property, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, property.Name, property.Type, member: new PropertyResult(property, counter, []));
    }

    private AssignmentExpression Write(Expression target)
    {
        return new AssignmentExpression(HandBuiltModel.Node(37), target, HandBuiltModel.Literal(integer, 1L), integer);
    }
}