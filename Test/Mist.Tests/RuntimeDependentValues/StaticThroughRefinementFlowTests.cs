using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// <see cref="StaticThroughRefinement"/> states the rule. Refusing a declaration with a static constructor, or a computed
/// property of one with a static initializer, is the owner's ruling on MIST-2249.
/// </summary>
[Trait("Tier", "2")]
public sealed class StaticThroughRefinementFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType counter;
    private readonly TypeParameter n;
    private readonly Field hits;

    public StaticThroughRefinementFlowTests()
    {
        counter = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Counter<>"), "N", slots.ZeroOrPositive);
        n = counter.TypeParametersList[0];
        hits = Static(counter, "hits");
    }

    private Field Static(ClassType owner, string name, Expression? initializer = null)
    {
        var field = new Field(name, slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Initializer = initializer
        };
        owner.FieldsList.Add(field);
        return field;
    }

    private Method Method(ClassType owner, string name, params Statement[] body)
    {
        return MethodOver(owner, name, [], body);
    }

    private Method MethodOver(ClassType owner, string name, List<Parameter> parameters, params Statement[] body)
    {
        var method = new Method(name, slots.Int, parameters, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(body),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Property Computed(ClassType owner, string name, params Statement[] body)
    {
        var property = new Property(name, slots.Int, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(body) },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private ReturnStatement Returns(Expression value)
    {
        return new ReturnStatement(value, slots.Int);
    }

    private ReturnStatement ReturnsFour()
    {
        return Returns(slots.Refinements.Literal(4L));
    }

    private ReturnStatement ReturnsN()
    {
        return Returns(new TypeReferenceExpression(HandBuiltModel.Node(), n));
    }

    private InvocationExpression Call(Method method, Expression? receiver = null)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodGroupExpression(HandBuiltModel.Node(), receiver, method.Name, [method], null), [], slots.Int, method, []);
    }

    private RefinementUse? Judge(object member)
    {
        return StaticThroughRefinement.Judge(member, [n]);
    }

    [Fact]
    public void AStaticMethodThatTouchesNeitherIsAdmitted()
    {
        Assert.Null(Judge(Method(counter, "Twice", ReturnsFour())));
    }

    [Fact]
    public void AStaticMethodThatReadsTheSlotIsRefusedNamingTheRead()
    {
        Assert.Equal(new RefinementUse("it reads", "N", null), Judge(Method(counter, "Width", ReturnsN())));
    }

    [Fact]
    public void AStaticMethodThatCallsOneThatReadsTheSlotIsRefusedNamingTheCalleesRead()
    {
        var width = Method(counter, "Width", ReturnsN());

        Assert.Equal(new RefinementUse("it reads", "N", "Width"), Judge(Method(counter, "Wider", Returns(Call(width)))));
    }

    [Fact]
    public void ACallThroughALiteralClosingOfTheDeclarationReadsThatLiteralAndIsAdmitted()
    {
        var width = Method(counter, "Width", ReturnsN());
        var literal = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(counter, slots.Literal(5)));

        Assert.Null(Judge(Method(counter, "Five", Returns(Call(width, literal)))));
    }

    [Fact]
    public void AReadOfTheSlotInsideALambdaIsRefused()
    {
        var function = slots.Refinements.Built.Interner.GetOrCreateFunctionType([], slots.Int, isPure: false);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], new TypeReferenceExpression(HandBuiltModel.Node(), n), null, isStatic: false, function);

        Assert.Equal(new RefinementUse("it reads", "N", null), Judge(Method(counter, "Lam", HandBuiltRefinements.Evaluate(lambda), ReturnsFour())));
    }

    [Fact]
    public void AReadOfTheSlotInsideALocalFunctionIsRefused()
    {
        var inner = new Method("inner", slots.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(ReturnsN()) };

        Assert.Equal(new RefinementUse("it reads", "N", null), Judge(Method(counter, "Loc", new LocalFunctionStatement(inner, []), ReturnsFour())));
    }

    [Fact]
    public void AWriteOfAStaticFieldIsRefusedAsAWrite()
    {
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), hits);
        var bump = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(
            new FieldReferenceExpression(HandBuiltModel.Node(), hits), slots.Refinements.Binary(read, BinaryOperatorKind.Add, slots.Refinements.Literal(1L))));

        Assert.Equal(new RefinementUse("it writes", "hits", null), Judge(Method(counter, "Bump", bump, ReturnsFour())));
        Assert.Equal(new RefinementUse("it reads", "hits", null), Judge(Method(counter, "Peek", Returns(new FieldReferenceExpression(HandBuiltModel.Node(), hits)))));
    }

    [Fact]
    public void ASignatureThatNamesTheSlotIsRefusedWhateverTheBody()
    {
        var sized = slots.ArrayOf(n);
        var same = MethodOver(counter, "Same", [new Parameter("a", sized), new Parameter("b", sized)], ReturnsFour());

        Assert.Equal(new RefinementUse("its signature names", "N", null), Judge(same));
    }

    [Fact]
    public void AComputedStaticPropertyIsJudgedByItsGetter()
    {
        Assert.Null(Judge(Computed(counter, "Four", ReturnsFour())));
        Assert.Equal(new RefinementUse("it reads", "N", null), Judge(Computed(counter, "Size", ReturnsN())));
    }

    [Fact]
    public void AStaticConstructorIsRunByEveryStaticMemberAndIsRefused()
    {
        var loud = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Loud<>"), "N", slots.ZeroOrPositive);
        loud.ConstructorsList.Add(new Constructor("Loud", loud, [], new MemberModifiers { IsStatic = true }) { DeclaringType = loud, Body = HandBuiltModel.Block() });
        var unnamed = loud.TypeParametersList;

        var runs = new RefinementUse("it runs the static constructor of", "Loud", null);
        Assert.Equal(runs, StaticThroughRefinement.Judge(Method(loud, "Twice", ReturnsFour()), unnamed));
        Assert.Equal(runs, StaticThroughRefinement.Judge(Computed(loud, "Four", ReturnsFour()), unnamed));
    }

    [Fact]
    public void AStaticInitializerIsRunByAComputedPropertyAndIsRefusedThereAlone()
    {
        var show = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Show<>"), "N", slots.ZeroOrPositive);
        _ = Static(show, "count", slots.Refinements.Literal(7L));
        var unnamed = show.TypeParametersList;

        Assert.Equal(new RefinementUse("it runs the initializer of", "count", null), StaticThroughRefinement.Judge(Computed(show, "Four", ReturnsFour()), unnamed));
        Assert.Null(StaticThroughRefinement.Judge(Method(show, "Twice", ReturnsFour()), unnamed));
    }

    [Fact]
    public void AComputedPropertyOnADeclarationWhoseStaticFieldsHaveNoInitializerIsAdmitted()
    {
        Assert.Null(Judge(Computed(counter, "Four", ReturnsFour())));
    }

    [Fact]
    public void TheAnalyzerReportsACallThroughTheRefinementAndNotThroughALiteral()
    {
        var width = Method(counter, "Width", ReturnsN());
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        var through = slots.Closed(counter, slots.Refinements.Built.Interner.GetOrCreateRefinement(slots.Int, range, slots.ZeroOrPositive));
        var refined = Call(width, new TypeReferenceExpression(HandBuiltModel.Node(), through));
        var literal = Call(width, new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(counter, slots.Literal(15))));

        var reported = slots.Refinements.Built.Analyze(
            new StaticThroughRefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(refined), HandBuiltRefinements.Evaluate(literal)));

        var refused = Assert.Single(reported);
        Assert.Equal("MIST0630", refused.Number.Value);
        Assert.Equal("'Width' is reached through 'Counter<Range>', which names no single value of 'N', and it reads 'N'.", refused.Message);
    }

    [Fact]
    public void AnInheritedMemberIsJudgedOverTheSlotItsBaseTakesFromTheClosing()
    {
        var get = Method(counter, "Get", Returns(new FieldReferenceExpression(HandBuiltModel.Node(), hits)));
        var same = MethodOver(counter, "Same", [new Parameter("a", slots.ArrayOf(n))], ReturnsFour());
        var twice = Method(counter, "Twice", ReturnsFour());
        var derived = Derived("Der<>", parameter => slots.Closed(counter, parameter));
        var further = Derived("Low<>", parameter => slots.Closed(derived, parameter));
        var mine = Method(derived, "Mine", Returns(Call(get)));

        foreach(var closed in new[] { derived, further })
        {
            Assert.Equal(["it reads 'hits'"], Reported(get, closed));
            Assert.Equal(["its signature names 'N'"], Reported(same, closed));
            Assert.Equal(["it reads 'hits' in 'Get'"], Reported(mine, closed));
            Assert.Empty(Reported(twice, closed));
        }
    }

    [Fact]
    public void AMemberInheritedFromABaseClosedWithALiteralIsAdmitted()
    {
        var get = Method(counter, "Get", Returns(new FieldReferenceExpression(HandBuiltModel.Node(), hits)));
        var four = HandBuiltModel.Class("Four", slots.Closed(counter, slots.Literal(4)));
        var derived = Derived("Der<>", parameter => slots.Closed(counter, parameter));
        var throughFour = Method(derived, "Four", Returns(Call(get, new TypeReferenceExpression(HandBuiltModel.Node(), four))));

        Assert.Empty(Reported(get, Derived("Fix<>", _ => slots.Closed(counter, slots.Literal(4)))));
        Assert.Empty(Reported(throughFour, derived));
    }

    [Fact]
    public void AMemberInheritedByANestedClassIsJudgedOverTheEnclosingSlotItsBaseTakes()
    {
        var get = Method(counter, "Get", Returns(ReadsHits()));
        var twice = Method(counter, "Twice", ReturnsFour());
        var outer = Derived("Out<>", _ => null);
        var inner = Nested(outer, "In", slots.Closed(counter, outer.TypeParametersList[0]));
        var sibling = Nested(outer, "Next", Within(inner, slots.Closed(outer, outer.TypeParametersList[0])));
        var mine = Method(inner, "Mine", Returns(Call(get)));

        Assert.Equal(["it reads 'hits'"], Reported(get, outer, inner));
        Assert.Equal(["it reads 'hits'"], Reported(get, outer, sibling));
        Assert.Equal(["it reads 'hits' in 'Get'"], Reported(mine, outer, inner));
        Assert.Empty(Reported(twice, outer, inner));
    }

    [Fact]
    public void AMemberInheritedFromAClassNestedInTheClosingIsJudgedOverItsEnclosingSlot()
    {
        var library = Derived("Lib<>", _ => null);
        var held = Nested(library, "Held", null);
        var count = Static(held, "count");
        var get = Method(held, "Get", Returns(new FieldReferenceExpression(HandBuiltModel.Node(), count)));
        var derived = Derived("Der<>", parameter => Within(held, slots.Closed(library, parameter)));
        var mine = Method(derived, "Mine", Returns(Call(get)));

        Assert.Equal(["it reads 'count'"], Reported(get, derived));
        Assert.Equal(["it reads 'count' in 'Get'"], Reported(mine, derived));
    }

    [Fact]
    public void ANestedClassWhoseBaseIsClosedWithALiteralIsAdmittedWhateverItsEnclosingClassInherits()
    {
        var get = Method(counter, "Get", Returns(ReadsHits()));

        foreach(var outer in new[] { Derived("Out<>", _ => null), Derived("Low<>", parameter => slots.Closed(counter, parameter)) })
        {
            var inner = Nested(outer, "In", slots.Closed(counter, slots.Literal(4)));

            Assert.Empty(Reported(get, outer, inner));
            Assert.Empty(Reported(Method(inner, "Calls", Returns(Call(get))), outer, inner));
            Assert.Empty(Reported(Method(inner, "Reads", Returns(ReadsHits())), outer, inner));
        }
    }

    private FieldReferenceExpression ReadsHits()
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), hits);
    }

    private static ClassType Nested(ClassType outer, string name, MistType? inherited)
    {
        return new ClassType(name, "Probe", new Scope(null), outer, null) { BaseType = inherited };
    }

    private ConstructedType Within(ClassType nested, ConstructedType enclosing)
    {
        return slots.Refinements.Built.Interner.GetOrCreateConstructedType(nested, [], enclosing);
    }

    private ConstructedType ThroughRange(ClassType declaration)
    {
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        return slots.Closed(declaration, slots.Refinements.Built.Interner.GetOrCreateRefinement(slots.Int, range, slots.ZeroOrPositive));
    }

    private ClassType Derived(string name, Func<TypeParameter, MistType?> inherited)
    {
        var derived = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class(name), "N", slots.ZeroOrPositive);
        derived.BaseType = inherited(derived.TypeParametersList[0]);
        return derived;
    }

    private IEnumerable<string> Reported(Method method, ClassType declaration, ClassType? nested = null)
    {
        return Reported(method, ThroughRange(declaration), nested);
    }

    private IEnumerable<string> Reported(Method method, ConstructedType closing, ClassType? nested)
    {
        var call = Call(method, new TypeReferenceExpression(HandBuiltModel.Node(), nested is null ? closing : Within(nested, closing)));

        return slots.Refinements.Built.Analyze(new StaticThroughRefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(call)))
            .Select(reported => reported.Message.Split("and ")[^1].TrimEnd('.'));
    }

    [Fact]
    public void ACallThroughASlotWrittenUnknownIsJudgedByTheSlotsOfTheTypeThatDeclaresTheMember()
    {
        var get = Method(counter, "Get", Returns(new FieldReferenceExpression(HandBuiltModel.Node(), hits)));
        var twice = Method(counter, "Twice", ReturnsFour());
        var forwarding = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Forwarding<>"), "M", slots.ZeroOrPositive);
        forwarding.BaseType = slots.Closed(counter, forwarding.TypeParametersList[0]);
        var valued = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Valued<>"), "M", slots.ZeroOrPositive);
        valued.BaseType = slots.Closed(counter, slots.Literal(4));

        var reported = slots.Refinements.Built.Analyze(new StaticThroughRefinementAnalyzer(), HandBuiltModel.Block(
            HandBuiltRefinements.Evaluate(Call(get, Unknown(counter))),
            HandBuiltRefinements.Evaluate(Call(twice, Unknown(counter))),
            HandBuiltRefinements.Evaluate(Call(get, Unknown(forwarding))),
            HandBuiltRefinements.Evaluate(Call(get, Unknown(valued)))));

        Assert.Equal(
            ["'Get' is reached through 'Counter<unknown>', which names no single value of 'N', and it reads 'hits'.",
                "'Get' is reached through 'Forwarding<unknown>', which names no single value of 'N', and it reads 'hits'."],
            reported.Select(each => each.Message));
    }

    [Fact]
    public void ASlotWrittenUnknownIsFollowedThroughBasesAndEnclosingTypes()
    {
        var get = Method(counter, "Get", Returns(ReadsHits()));
        var derived = Derived("Der<>", parameter => slots.Closed(counter, parameter));
        var outer = Derived("Out<>", parameter => slots.Closed(counter, parameter));
        var inner = Nested(outer, "In", slots.Closed(counter, outer.TypeParametersList[0]));
        var valued = Nested(outer, "Four", slots.Closed(counter, slots.Literal(4)));

        foreach(var (declaration, nested) in new[] { (derived, null), (outer, inner) })
        {
            var holder = nested ?? declaration;

            Assert.Equal(["it reads 'hits' in 'Get'"], ReportedThroughUnknown(Method(holder, "Calls", Returns(Call(get))), declaration, nested));
            Assert.Equal(["it reads 'hits'"], ReportedThroughUnknown(Method(holder, "Reads", Returns(ReadsHits())), declaration, nested));
            Assert.Empty(ReportedThroughUnknown(Method(holder, "Twice", ReturnsFour()), declaration, nested));
        }

        Assert.Empty(ReportedThroughUnknown(Method(valued, "Calls", Returns(Call(get))), outer, valued));
        Assert.Empty(ReportedThroughUnknown(Method(valued, "Reads", Returns(ReadsHits())), outer, valued));
    }

    private IEnumerable<string> ReportedThroughUnknown(Method method, ClassType declaration, ClassType? nested)
    {
        return Reported(method, slots.Closed(declaration, UnknownType.Instance), nested);
    }

    private TypeReferenceExpression Unknown(ClassType definition)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(definition, UnknownType.Instance));
    }
}