using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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

public sealed class ReadonlyConstrainedReceiverTests
{
    private const string Value = "a value of readonly type parameter 'T'";

    private readonly HandBuiltModel model = new();
    private readonly ClassType bound = HandBuiltModel.Class("Bound");
    private readonly StructType point = HandBuiltModel.Struct("Pt");
    private readonly ClassType integer;
    private readonly Field count;
    private readonly Field inner;
    private readonly Field spot;
    private readonly Field x;
    private readonly Property level;
    private readonly Property loud;
    private readonly Property size;
    private readonly Property total;
    private readonly Indexer item;
    private readonly Method bump;
    private readonly Method peek;
    private readonly Method log;
    private readonly Property logged;
    private readonly Indexer logging;
    private readonly AbstractType shape = new("Shape", "Probe", new Scope(null), null, null);
    private readonly Method slot;
    private readonly Property slotted;

    public ReadonlyConstrainedReceiverTests()
    {
        integer = model.Type("Int32");
        count = new Field("Count", integer, default, default) { DeclaringType = bound };
        inner = new Field("Inner", bound, default, default) { DeclaringType = bound };
        spot = new Field("Spot", point, default, default) { DeclaringType = bound };
        x = new Field("X", integer, default, default) { DeclaringType = point };
        var writes = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), count))));
        level = new Property("Level", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = bound };
        loud = new Property("Loud", integer, default) { Getter = new PropertyAccessor { Body = writes }, DeclaringType = bound };
        size = new Property("Size", integer, default) { Getter = new PropertyAccessor { Body = writes }, DeclaringType = bound };
        total = new Property("Total", integer, default)
        {
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), x)))) },
            DeclaringType = point,
        };
        item = new Indexer(integer, [new Parameter("i", integer, default)], default) { Getter = new PropertyAccessor { Body = writes }, DeclaringType = bound };
        bump = new Method("Bump", integer, [], default) { Body = writes, DeclaringType = bound };
        peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = true }) { DeclaringType = bound };
        var calls = new Field("Calls", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = bound };
        var logs = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), calls))));
        log = new Method("Log", integer, [], default) { Body = logs, DeclaringType = bound };
        logged = new Property("Logged", integer, default) { Getter = new PropertyAccessor { Body = logs }, DeclaringType = bound };
        logging = new Indexer(integer, [new Parameter("i", integer, default)], default) { Getter = new PropertyAccessor { Body = logs }, DeclaringType = bound };
        slot = new Method(bump.Name, integer, [], default) { DeclaringType = shape };
        slotted = new Property(loud.Name, integer, default) { Getter = new PropertyAccessor(), DeclaringType = shape };
        shape.MethodsList.Add(slot);
        shape.PropertiesList.Add(slotted);
        bound.BaseAbstractTypes.Add(shape);
        bound.FieldsList.AddRange([count, inner, spot, calls]);
        bound.PropertiesList.AddRange([level, loud, size, logged]);
        bound.MethodsList.AddRange([bump, peek, log]);
        bound.IndexersList.Add(item);
        point.FieldsList.Add(x);
        point.PropertiesList.Add(total);
    }

    [Theory]
    [InlineData("call", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("call on an optional", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("call through the bound", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("method group", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("getter", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern naming the bound", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern on a cast", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern naming the bound in a switch", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern naming the bound on an optional", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern naming the bound in a tuple pattern", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern on a cast in a tuple literal", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern after a type test", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern on a stored struct", "MIST0253", "Cannot call 'Total' on " + Value + ": it is not readonly.")]
    [InlineData("nested pattern on a stored struct", "MIST0253", "Cannot call 'Total' on " + Value + ": it is not readonly.")]
    [InlineData("list pattern", "MIST0253", "Cannot call 'Size' on " + Value + ": it is not readonly.")]
    [InlineData("list pattern naming the bound element", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("setter", "MIST0254", "Cannot set 'Level' on " + Value + ": a readonly parameter admits no setter.")]
    [InlineData("field", "MIST0252", "Cannot assign to field 'Count' of " + Value + ".")]
    [InlineData("field of a stored struct", "MIST0252", "Cannot assign to field 'X' of " + Value + ".")]
    [InlineData("exchange", "MIST0252", "Cannot assign to field 'Count' of " + Value + ".")]
    [Trait("Tier", "2")]
    public void ANonReadonlyMemberOfAReadonlyConstrainedValueIsRefusedOnce(string form, string number, string message)
    {
        var finding = Assert.Single(Analyze(form, TypeParameterConstraintKind.Readonly));

        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(message, finding.Message);
    }

    [Theory]
    [InlineData("readonly call")]
    [InlineData("field read")]
    [InlineData("auto getter")]
    [InlineData("call on what a field refers to")]
    [InlineData("nested pattern on what a field refers to")]
    [InlineData("pattern on a field of a stored struct")]
    [InlineData("tuple pattern on a value beside the constrained one")]
    [InlineData("call that writes only a static")]
    [InlineData("getter that writes only a static")]
    [InlineData("indexer that writes only a static")]
    [InlineData("property pattern that writes only a static")]
    [InlineData("call of a member of object")]
    [InlineData("call of an abstract slot a class fills with a write")]
    [InlineData("getter of an abstract slot a class fills with a write")]
    [Trait("Tier", "2")]
    public void AReadOfAReadonlyConstrainedValueAndAUseOfWhatItRefersToAreAdmitted(string form)
    {
        Assert.Empty(Analyze(form, TypeParameterConstraintKind.Readonly));
    }

    [Theory]
    [InlineData("call", TypeParameterConstraintKind.Mutable)]
    [InlineData("getter", TypeParameterConstraintKind.Mutable)]
    [InlineData("property pattern", TypeParameterConstraintKind.Mutable)]
    [InlineData("property pattern naming the bound", TypeParameterConstraintKind.Mutable)]
    [InlineData("property pattern on a cast", TypeParameterConstraintKind.Mutable)]
    [InlineData("property pattern naming the bound in a tuple pattern", TypeParameterConstraintKind.Mutable)]
    [InlineData("list pattern", TypeParameterConstraintKind.Mutable)]
    [InlineData("setter", TypeParameterConstraintKind.Mutable)]
    [InlineData("field", TypeParameterConstraintKind.Mutable)]
    [InlineData("call", TypeParameterConstraintKind.Class)]
    [InlineData("setter", TypeParameterConstraintKind.Class)]
    [InlineData("field", TypeParameterConstraintKind.Class)]
    [Trait("Tier", "2")]
    public void AParameterWithoutTheReadonlyConstraintIsMutatedFreely(string form, TypeParameterConstraintKind constraint)
    {
        Assert.Empty(Analyze(form, constraint));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadonlyParameterOfAReadonlyConstrainedTypeIsOneComplaintNamingTheParameter()
    {
        foreach(var form in new[] { "call", "property pattern", "property pattern naming the bound", "property pattern on a stored struct", "list pattern", "field" })
        {
            var finding = Assert.Single(Analyze(form, TypeParameterConstraintKind.Readonly, readonlyParameter: true));

            Assert.Contains("readonly parameter 't'", finding.Message);
        }
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Readonly, "MIST0252")]
    [InlineData(TypeParameterConstraintKind.Mutable, null)]
    [Trait("Tier", "1")]
    public void AWritableReferenceToAFieldOfTheValueIsAWriteOfIt(TypeParameterConstraintKind constraint, string? expected)
    {
        var target = Read(Local(constraint, readonlyParameter: false), count);

        Assert.Equal(expected, ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), target, new CloneDerivation([]), writableReference: true)?.Diagnostic.Number.Value);
    }

    private IReadOnlyList<Diagnostic> Analyze(string form, TypeParameterConstraintKind constraint, bool readonlyParameter = false)
    {
        var t = Local(constraint, readonlyParameter);
        var node = HandBuiltModel.Node();
        Expression site = form switch
        {
            "call" => Call(t, bump),
            "call on an optional" => Call(new LocalReferenceExpression(node, new LocalVariable("o", new UnionType([t.Type, model.Type("Void")]))), bump),
            "call through the bound" => Call(new CastExpression(node, t, bound, [], bound), bump),
            "method group" => new FunctionReferenceExpression(node, t, bump, new FunctionType([], integer)),
            "getter" => Get(t, loud),
            "property pattern" => Test(t, new PropertyPattern(node, t.Type, [Subpattern(loud)])),
            "property pattern naming the bound" => Test(t, Bound()),
            "property pattern on a cast" => Test(new CastExpression(node, t, bound, [], bound), new PropertyPattern(node, bound, [Subpattern(loud)])),
            "property pattern naming the bound in a switch" => new SwitchExpression(node, t, [new SwitchArm(node, Bound(), null, HandBuiltModel.Literal(integer, 1L))], integer),
            "property pattern naming the bound on an optional" => Test(new LocalReferenceExpression(node, new LocalVariable("o", new UnionType([t.Type, model.Type("Void")]))), Bound()),
            "property pattern naming the bound in a tuple pattern" => TestPair(t, Bound(), Any(integer)),
            "property pattern on a cast in a tuple literal" => TestPair(new CastExpression(node, t, bound, [], bound), new PropertyPattern(node, bound, [Subpattern(loud)]), Any(integer)),
            "property pattern after a type test" => Test(new LocalReferenceExpression(node, new LocalVariable("b", bound)),
                new ConjunctionPattern(node, t.Type, [new TypeTestPattern(node, t.Type, null), Bound()])),
            "property pattern on a stored struct" => Test(Read(t, spot), new PropertyPattern(node, point, [Subpattern(total)])),
            "nested pattern on a stored struct" => Test(t, new PropertyPattern(node, t.Type, [Stored(new PropertyPattern(node, point, [Subpattern(total)]))])),
            "list pattern" => Test(t, new ListPattern(node, [new ListPatternElement(Any(integer), false, integer)], t.Type)
            { CountMember = new PropertyResult(size, bound, []), Indexer = item }),
            "list pattern naming the bound element" => Test(new LocalReferenceExpression(node, new LocalVariable("many", bound)),
                new ListPattern(node, [new ListPatternElement(Bound(), false, t.Type)], bound)),
            "pattern on a field of a stored struct" => Test(t, new PropertyPattern(node, bound,
                [Stored(new PropertyPattern(node, point, [new PropertySubpattern(node, x.Name, Any(integer), integer, new FieldResult(x, point, []))]))])),
            "tuple pattern on a value beside the constrained one" => Test(
                new TupleLiteralExpression(node, [t, new LocalReferenceExpression(node, new LocalVariable("b", bound))], [null, null], new TupleType([t.Type, bound])),
                new TuplePattern(node, [Any(t.Type), Bound()], new TupleType([t.Type, bound]), null, null)),
            "setter" => Assign(Get(t, level)),
            "field" => Assign(Read(t, count)),
            "field of a stored struct" => Assign(Read(Read(t, spot), x)),
            "exchange" => new SwapExpression(node, Read(t, count), new LocalReferenceExpression(node, new LocalVariable("other", integer)), model.Type("Void")),
            "call that writes only a static" => Call(t, log),
            "getter that writes only a static" => Get(t, logged),
            "indexer that writes only a static" => new IndexExpression(node, t, HandBuiltModel.Literal(integer, 1L), integer) { Indexer = logging },
            "property pattern that writes only a static" => Test(t, new PropertyPattern(node, t.Type, [Subpattern(logged)])),
            "call of a member of object" => Call(t, new Method("ToString", integer, [], default) { DeclaringType = model.Type("Object") }),
            "call of an abstract slot a class fills with a write" => Call(t, slot),
            "getter of an abstract slot a class fills with a write" => Get(t, slotted),
            "readonly call" => Call(t, peek),
            "field read" => Read(t, count),
            "auto getter" => Get(t, level),
            "call on what a field refers to" => Call(Read(t, inner), bump),
            "nested pattern on what a field refers to" => Test(t, new PropertyPattern(node, t.Type,
                [new PropertySubpattern(node, inner.Name, new PropertyPattern(node, bound, [Subpattern(loud)]), bound, new FieldResult(inner, bound, []))])),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        return model.Analyze(new ReadonlyAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(site)), types: [shape, bound]);
    }

    private LocalReferenceExpression Local(TypeParameterConstraintKind constraint, bool readonlyParameter)
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.AddRange([new TypeConstraint(bound), new KeywordConstraint(constraint)]);
        var modifier = new ParameterModifier(readonlyParameter, false, OwnershipKind.Unrestricted, ByRefDirection.None);
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", type) { Parameter = new Parameter("t", type, modifier) });
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, model.Type("Boolean"));
    }

    private IsPatternExpression TestPair(Expression first, Pattern firstPattern, Pattern secondPattern)
    {
        var type = new TupleType([first.Type, integer]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [first, HandBuiltModel.Literal(integer, 1L)], [null, null], type);
        return Test(literal, new TuplePattern(HandBuiltModel.Node(), [firstPattern, secondPattern], type, null, null));
    }

    private PropertyPattern Bound()
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(), bound, null);
        return new PropertyPattern(HandBuiltModel.Node(), bound, [Subpattern(loud)], typeTest: test);
    }

    private PropertySubpattern Stored(Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), spot.Name, pattern, point, new FieldResult(spot, bound, []));
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, new LocalVariable("read", type));
    }

    private PropertySubpattern Subpattern(Property property)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), property.Name, Any(integer), integer, new PropertyResult(property, property.DeclaringType!, []));
    }

    private AssignmentExpression Assign(Expression target)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer);
    }

    private static MemberAccessExpression Read(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Get(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private static InvocationExpression Call(Expression receiver, Method method)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }
}