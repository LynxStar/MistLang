using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The context a readonly body is judged in: constructor privilege over the type's own fields and readonly setters
/// (readonly-contexts Requirement 11.11), lost inside a readonly block (11.13, 11.14) and inside a function nested in
/// the constructor; pure and local readonly bodies left to the purity rules (purity Requirement 2); and how each
/// refusal names the context it was made in.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyFramePrivilegeTests
{
    private const string NotReadonly = "it is not readonly. A non-readonly call requires a local member on an owned receiver.";
    private const string CallsNoSetter = "a readonly context calls no setter.";

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType unit;
    private readonly ClassType root = HandBuiltModel.Class("Root");
    private readonly ClassType box;
    private readonly ClassType cell = HandBuiltModel.Class("Cell");
    private readonly ClassType tally = HandBuiltModel.Class("Tally");
    private readonly Field value;
    private readonly Field count;
    private readonly Property fixedLevel;
    private readonly Property plain;
    private readonly Property noisy;
    private readonly Property inherited;
    private readonly Method bump;

    public ReadonlyFramePrivilegeTests()
    {
        integer = model.Type("Int32");
        unit = model.Type("Void");
        box = HandBuiltModel.Class("Box", root);
        value = Hold(box, "Value");
        count = Hold(cell, "Count");
        var hits = new Field("hits", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = tally };
        tally.FieldsList.Add(hits);
        bump = new Method("Bump", unit, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(Run(Write(new FieldReferenceExpression(HandBuiltModel.Node(), hits)))),
            DeclaringType = tally,
        };
        tally.MethodsList.Add(bump);
        fixedLevel = Settable(box, "Fixed", new MemberModifiers { IsReadonly = true }, new PropertyAccessor { IsAuto = true });
        plain = Settable(box, "Plain", default, new PropertyAccessor { IsAuto = true });
        noisy = Settable(box, "Noisy", default, new PropertyAccessor { Body = HandBuiltModel.Block(Run(Bump()), new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)) });
        inherited = Settable(root, "Inherited", new MemberModifiers { IsReadonly = true }, new PropertyAccessor { IsAuto = true });
    }

    [Theory]
    [InlineData("own-field", null)]
    [InlineData("own-field-through-this", null)]
    [InlineData("field-of-another-type", "MIST0251@38: Cannot assign to field 'Count' within readonly member 'Box'.")]
    public void AReadonlyConstructorMayAssignOnlyItsOwnTypesFields(string target, string? expected)
    {
        var other = Input("other", cell);
        Expression written = target switch
        {
            "own-field" => new FieldReferenceExpression(HandBuiltModel.Node(37), value),
            "own-field-through-this" => Access(This(), value),
            _ => Access(other, count),
        };

        Assert.Equal(Expect(expected), Reported(Construct(other, Run(Write(written)))));
    }

    [Theory]
    [InlineData("readonly-through-this", null)]
    [InlineData("readonly-bare", null)]
    [InlineData("readonly-getter-through-this", null)]
    [InlineData("mutable-getter-through-this", "MIST0259@38: Cannot set 'Noisy' from readonly constructor: " + CallsNoSetter)]
    [InlineData("readonly-through-another-instance", "MIST0259@38: Cannot set 'Fixed' from readonly constructor: " + CallsNoSetter)]
    [InlineData("readonly-of-the-base-type", "MIST0259@38: Cannot set 'Inherited' from readonly constructor: " + CallsNoSetter)]
    public void AReadonlyConstructorMaySetOnlyItsOwnTypesReadonlyOrReadonlyGetterPropertiesThroughThis(string target, string? expected)
    {
        var other = Input("other", box);

        Assert.Equal(Expect(expected), Reported(Construct(other, Run(Write(SetTarget(target, other))))));
    }

    [Theory]
    [InlineData("readonly-through-this")]
    [InlineData("readonly-through-another-instance")]
    public void SettingAReadonlyPropertyIsRefusedInAReadonlyMethod(string target)
    {
        var peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(Run(Write(SetTarget(target, Input("other", box))))),
            DeclaringType = box,
        };

        Assert.Equal(["MIST0259@38: Cannot set 'Fixed' from readonly method 'Peek': " + CallsNoSetter], Reported(peek.Body!, peek));
    }

    [Theory]
    [InlineData("readonly-through-this", "MIST0687@38: Cannot set readonly property 'Fixed' outside a constructor of 'Box'.")]
    [InlineData("readonly-bare", "MIST0687@38: Cannot set readonly property 'Fixed' outside a constructor of 'Box'.")]
    [InlineData("readonly-through-another-instance", "MIST0687@38: Cannot set readonly property 'Fixed' outside a constructor of 'Box'.")]
    [InlineData("readonly-getter-through-this", null)]
    public void AnOrdinaryMethodSetsNoReadonlyProperty(string target, string? expected)
    {
        var reset = new Method("Reset", unit, [], default)
        {
            Body = HandBuiltModel.Block(Run(Write(SetTarget(target, Input("other", box))))),
            DeclaringType = box,
        };

        Assert.Equal(Expect(expected), Reported(reset.Body!, reset));
    }

    [Theory]
    [InlineData("readonly-through-this", false, null)]
    [InlineData("readonly-bare", false, null)]
    [InlineData("readonly-through-another-instance", false, "MIST0687@38: Cannot set readonly property 'Fixed' outside a constructor of 'Box'.")]
    [InlineData("readonly-of-the-base-type", false, "MIST0687@38: Cannot set readonly property 'Inherited' outside a constructor of 'Root'.")]
    [InlineData("readonly-through-this", true, "MIST0687@38: Cannot set readonly property 'Fixed' outside a constructor of 'Box'.")]
    public void AnOrdinaryConstructorSetsOnlyItsOwnTypesReadonlyPropertiesThroughThis(string target, bool inLambda, string? expected)
    {
        var other = Input("other", box);
        var set = Run(Write(SetTarget(target, other)));
        var body = inLambda
            ? Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(set), false, new FunctionType([], unit)))
            : set;
        var constructor = new Constructor(box.Name, box, [other.Local.Parameter!], default) { Body = HandBuiltModel.Block(body), DeclaringType = box };

        Assert.Equal(Expect(expected), Reported(constructor));
    }

    [Theory]
    [InlineData(true, "MIST0687@38: Cannot set readonly property 'Amount' outside a constructor of 'Money'.")]
    [InlineData(false, null)]
    public void AnAutoPropertyOfAReadonlyTypeIsNotSetThroughALocalOutsideTheType(bool readonlyType, string? expected)
    {
        var money = HandBuiltModel.Class("Money");
        money.Modifiers = new MemberModifiers { IsReadonly = readonlyType };
        var amount = Settable(money, "Amount", new MemberModifiers { IsReadonly = readonlyType }, new PropertyAccessor { IsAuto = true });
        var before = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("before", money));
        var main = new Method("Main", unit, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(Run(Write(Access(before, amount)))),
            DeclaringType = tally,
        };

        Assert.Equal(Expect(expected), Reported(main.Body!, main));
    }

    [Theory]
    [InlineData("readonly-block", "set", "MIST0259@38: Cannot set 'Fixed' from readonly block in constructor: " + CallsNoSetter)]
    [InlineData("lambda", "set", "MIST0259@38: Cannot set 'Fixed' from readonly constructor: " + CallsNoSetter)]
    [InlineData("lambda", "assign", "MIST0251@38: Cannot assign to field 'Value' within readonly member 'Box'.")]
    public void AReadonlyBlockOrANestedFunctionTakesAwayTheConstructorsPrivilege(string region, string use, string expected)
    {
        var used = Run(Write(use == "set" ? SetTarget("readonly-through-this", Input("other", box)) : Access(This(), value)));
        Statement enclosed;
        if(region == "readonly-block")
        {
            var block = HandBuiltModel.Block(used);
            block.IsReadonly = true;
            enclosed = block;
        }
        else
        {
            enclosed = Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(used), false, new FunctionType([], unit)));
        }

        Assert.Equal([expected], Reported(Construct(Input("other", box), enclosed)));
    }

    [Theory]
    [InlineData("pure", null)]
    [InlineData("local readonly", null)]
    [InlineData("readonly", "MIST0257@38: Cannot call 'Bump' from readonly block in method 'Peek': " + NotReadonly)]
    [InlineData("local", "MIST0257@38: Cannot call 'Bump' from readonly block in method 'Peek': " + NotReadonly)]
    [InlineData("none", "MIST0257@38: Cannot call 'Bump' from readonly block in method 'Peek': " + NotReadonly)]
    public void AReadonlyBlockInAPureOrLocalReadonlyMemberIsLeftToThePurityRules(string declared, string? expected)
    {
        var block = HandBuiltModel.Block(Run(Bump(37)));
        block.IsReadonly = true;
        var peek = new Method("Peek", integer, [], declared switch
        {
            "pure" => new MemberModifiers { IsReadonly = true, IsPure = true },
            "local readonly" => new MemberModifiers { IsReadonly = true, IsLocal = true },
            "readonly" => new MemberModifiers { IsReadonly = true },
            "local" => new MemberModifiers { IsLocal = true },
            _ => default,
        })
        {
            Body = HandBuiltModel.Block(block),
            DeclaringType = box,
        };

        Assert.Equal(Expect(expected), Reported(peek.Body!, peek));
    }

    [Theory]
    [InlineData("pure-constructor", "own-field", "MIST0255@38: Cannot assign to field 'Value' inside a readonly block, which admits no field write and suspends a constructor's privilege to make one.")]
    [InlineData("pure-constructor", "field-of-another-type", null)]
    [InlineData("pure-method", "own-field", null)]
    public void AReadonlyBlockInAPureConstructorStillSuspendsItsPrivilegeOverItsOwnFields(string member, string target, string? expected)
    {
        var other = Input("other", cell);
        var block = HandBuiltModel.Block(Run(Write(target == "own-field" ? new FieldReferenceExpression(HandBuiltModel.Node(37), value) : Access(other, count))));
        block.IsReadonly = true;
        var pure = new MemberModifiers { IsReadonly = true, IsPure = true };
        var body = member == "pure-constructor"
            ? new Constructor(box.Name, box, [other.Local.Parameter!], pure) { Body = HandBuiltModel.Block(block), DeclaringType = box }
            : new Method("Peek", integer, [other.Local.Parameter!], pure) { Body = HandBuiltModel.Block(block), DeclaringType = box };

        Assert.Equal(Expect(expected), Reported(body.Body!, body));
    }

    [Theory]
    [InlineData("readonly-constructor", "MIST0257@38: Cannot call 'Bump' from readonly constructor: " + NotReadonly)]
    [InlineData("readonly-property", "MIST0257@38: Cannot call 'Bump' from readonly property 'Level': " + NotReadonly)]
    [InlineData("readonly-indexer", "MIST0257@38: Cannot call 'Bump' from readonly indexer: " + NotReadonly)]
    [InlineData("block-in-property", "MIST0257@38: Cannot call 'Bump' from readonly block in property 'Level': " + NotReadonly)]
    [InlineData("block-in-field-initializer", "MIST0257@38: Cannot call 'Bump' from readonly block: " + NotReadonly)]
    public void AMutableCallNamesTheReadonlyContextItWasMadeIn(string context, string expected)
    {
        var called = Run(Bump(37));
        var block = HandBuiltModel.Block(called);
        block.IsReadonly = context.StartsWith("block-", StringComparison.Ordinal);
        var body = HandBuiltModel.Block(block, new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer));
        var isReadonly = new MemberModifiers { IsReadonly = context.StartsWith("readonly-", StringComparison.Ordinal) };

        var findings = context switch
        {
            "readonly-constructor" => Reported(Construct(Input("other", box), block)),
            "readonly-indexer" => Reported(body, new Indexer(integer, [new Parameter("index", integer)], isReadonly) { Getter = new PropertyAccessor { Body = body }, DeclaringType = box }),
            "block-in-field-initializer" => Reported(
                new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(block), false, new FunctionType([], unit)),
                new Field("Later", new FunctionType([], unit), default, default) { DeclaringType = box }),
            _ => Reported(body, new Property("Level", integer, isReadonly) { Getter = new PropertyAccessor { Body = body }, DeclaringType = box }),
        };

        Assert.Equal([expected], findings);
    }

    [Theory]
    [InlineData("property", "MIST0251@38: Cannot assign to field 'Value' within readonly member 'Level'.")]
    [InlineData("indexer", "MIST0251@38: Cannot assign to field 'Value' within readonly member 'this[]'.")]
    public void AFieldWriteNamesTheReadonlyAccessorItWasMadeIn(string declared, string expected)
    {
        var body = HandBuiltModel.Block(Run(Write(Access(This(), value))), new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer));
        var getter = new PropertyAccessor { Body = body };
        var isReadonly = new MemberModifiers { IsReadonly = true };
        object member = declared == "property"
            ? new Property("Level", integer, isReadonly) { Getter = getter, DeclaringType = box }
            : new Indexer(integer, [new Parameter("index", integer)], isReadonly) { Getter = getter, DeclaringType = box };

        Assert.Equal([expected], Reported(body, member));
    }

    [Theory]
    [InlineData("setter", null)]
    [InlineData("getter", "MIST0251@38: Cannot assign to field 'field' within readonly member 'Level'.")]
    public void AnExpressionBodiedSetterOfAReadonlyPropertyMayWriteItsBackingField(string accessor, string? expected)
    {
        var getter = new PropertyAccessor();
        var setter = new PropertyAccessor();
        var level = new Property("Level", integer, new MemberModifiers { IsReadonly = true }) { Getter = getter, Setter = setter, DeclaringType = box };
        getter.ExpressionBody = Write(new BackingFieldReferenceExpression(HandBuiltModel.Node(37), level));
        setter.ExpressionBody = Write(new BackingFieldReferenceExpression(HandBuiltModel.Node(37), level));

        Assert.Equal(Expect(expected), Reported(accessor == "setter" ? setter.ExpressionBody : getter.ExpressionBody, level));
    }

    private Constructor Construct(LocalReferenceExpression other, params Statement[] statements)
    {
        var constructor = new Constructor(box.Name, box, [other.Local.Parameter!], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(statements),
            DeclaringType = box,
        };
        box.ConstructorsList.Add(constructor);
        return constructor;
    }

    private Expression SetTarget(string target, LocalReferenceExpression other)
    {
        return target switch
        {
            "readonly-bare" => new PropertyReferenceExpression(HandBuiltModel.Node(37), fixedLevel),
            "readonly-getter-through-this" => Access(This(), plain),
            "mutable-getter-through-this" => Access(This(), noisy),
            "readonly-through-another-instance" => Access(other, fixedLevel),
            "readonly-of-the-base-type" => Access(This(), inherited),
            _ => Access(This(), fixedLevel),
        };
    }

    private Field Hold(ClassType holder, string name)
    {
        var field = new Field(name, integer, default, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }

    private Property Settable(ClassType holder, string name, MemberModifiers modifiers, PropertyAccessor getter)
    {
        var property = new Property(name, integer, modifiers) { Getter = getter, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = holder };
        holder.PropertiesList.Add(property);
        return property;
    }

    private static LocalReferenceExpression Input(string name, ClassType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }

    private ThisExpression This()
    {
        return new ThisExpression(HandBuiltModel.Node(), box);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static MemberAccessExpression Access(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }

    private InvocationExpression Bump(int offset = 0)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), tally), bump.Name, unit), [], unit, bump, []);
    }

    private AssignmentExpression Write(Expression target)
    {
        return new AssignmentExpression(HandBuiltModel.Node(11), target, HandBuiltModel.Literal(integer, 1L), integer);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static string[] Expect(string? expected)
    {
        return expected is null ? [] : [expected];
    }

    private List<string> Reported(Constructor constructor)
    {
        return Reported(constructor.Body!, constructor);
    }

    private List<string> Reported(object body, object member)
    {
        return model.Analyze(new ReadonlyAnalyzer(), body, owner: box, member: member)
            .Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}")
            .ToList();
    }
}