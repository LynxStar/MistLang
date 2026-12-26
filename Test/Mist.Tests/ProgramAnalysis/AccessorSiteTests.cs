using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AccessorSiteTests
{
    [Theory]
    [InlineData("property-read-by-name-without-a-getter")]
    [InlineData("property-written-without-a-setter")]
    [InlineData("property-reassigned-from-itself-without-a-getter")]
    [InlineData("property-coalesced-without-a-setter")]
    [InlineData("private-setter-of-a-protected-property-written-in-a-derived-type")]
    [InlineData("index-read-without-a-getter")]
    [InlineData("index-coalesced-without-a-getter")]
    [InlineData("selected-indexer-without-a-setter")]
    [InlineData("initializer-entry-with-a-private-setter")]
    [InlineData("property-pattern-without-a-getter")]
    [InlineData("get-only-auto-property-of-a-base-written-in-a-derived-constructor")]
    [InlineData("get-only-auto-property-of-another-instance-written-in-a-constructor")]
    [InlineData("get-only-auto-property-written-in-a-lambda-in-its-constructor")]
    [InlineData("get-only-auto-property-written-in-a-local-function-in-its-constructor")]
    [InlineData("static-get-only-auto-property-written-in-an-instance-constructor")]
    [InlineData("init-only-property-of-another-instance-written-in-an-init-accessor")]
    [InlineData("init-only-property-written-in-a-get-accessor-beside-an-init-one")]
    [InlineData("init-only-property-written-in-a-set-accessor")]
    [InlineData("init-only-property-written-in-a-lambda-in-an-init-accessor")]
    [InlineData("init-only-property-written-in-a-lambda-in-its-constructor")]
    [InlineData("init-only-property-written-in-a-local-function-in-its-constructor")]
    [InlineData("init-only-property-written-in-a-method-of-its-type")]
    public void RefusalUsesTheAccessorsCallSiteAndConstructionFrame(string site)
    {
        var fragment = new AccessorFragments(site);
        var expected = Assert.Single(fragment.Decide());
        var diagnostic = Assert.Single(fragment.Analyze());

        Assert.Equal(expected.Number.Value, diagnostic.Number.Value);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void AProtectedGetterReadInADerivedTypeIsJudgedByItsReceiversType(bool throughDerived, int refusals)
    {
        var model = new HandBuiltModel();
        var declaring = HandBuiltModel.Class("Counter");
        var derived = HandBuiltModel.Class("Derived", declaring);
        var integer = model.Type("Int32");
        var property = new Property("Count", integer, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = declaring,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Protected },
            Setter = new PropertyAccessor(),
        };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", throughDerived ? derived : declaring));
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), receiver, "Count", integer, member: new PropertyResult(property, declaring, []));
        var body = HandBuiltModel.Block(new ExpressionStatement(read));
        var method = new Method("Probe", integer, [], default) { Body = body, DeclaringType = derived };

        var findings = model.Analyze(new AccessorAnalyzer(), body, owner: derived, member: method);

        Assert.Equal(Enumerable.Repeat("MIST0216", refusals), findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGetOnlyAutoPropertyCanBeAssignedByItsOwnMatchingConstructor(bool isStatic)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Counter");
        var integer = model.Type("Int32");
        var property = new Property("Count", integer, new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var assigned = new AssignmentExpression(HandBuiltModel.Node(), new PropertyReferenceExpression(HandBuiltModel.Node(), property), HandBuiltModel.Literal(integer, 1L), integer);
        var body = HandBuiltModel.Block(new ExpressionStatement(assigned));
        var constructor = new Constructor("Counter", owner, [], new MemberModifiers { IsStatic = isStatic }) { Body = body, DeclaringType = owner };

        Assert.Empty(model.Analyze(new AccessorAnalyzer(), body, owner: owner, member: constructor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitSetterCanBeCalledOnThisFromAConstructorOrAnInitAccessor(bool initAccessor)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Counter");
        var integer = model.Type("Int32");
        var property = new Property("Count", integer, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsInit = true },
        };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), owner), "Count", integer,
            member: new PropertyResult(property, owner, []));
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer)));
        object member = initAccessor
            ? new Property("Depth", integer, default) { DeclaringType = owner, Setter = new PropertyAccessor { IsInit = true, Body = body } }
            : new Constructor("Counter", owner, [], default) { Body = body, DeclaringType = owner };

        Assert.Empty(model.Analyze(new AccessorAnalyzer(), body, owner: owner, member: member));
    }

    [Theory]
    [InlineData("a constructor", true, 0)]
    [InlineData("an init accessor", true, 0)]
    [InlineData("a method", true, 1)]
    [InlineData("a lambda in a constructor", true, 1)]
    [InlineData("a constructor", false, 1)]
    public void AnInitIndexerIsWrittenOnlyOnThisDuringConstruction(string site, bool onThis, int refusals)
    {
        var model = new HandBuiltModel();
        var declaring = HandBuiltModel.Class("Shelf");
        var owner = HandBuiltModel.Class("Derived", declaring);
        var integer = model.Type("Int32");
        var indexer = new Indexer(integer, [new Parameter("slot", integer)], DeclarationFragments.Public)
        {
            DeclaringType = declaring,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor { IsInit = true },
        };
        Expression receiver = onThis
            ? new ThisExpression(HandBuiltModel.Node(), owner)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", owner));
        var target = new IndexExpression(HandBuiltModel.Node(37), receiver, HandBuiltModel.Literal(integer, 0L), integer) { Indexer = indexer };
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer)));
        if(site.StartsWith("a lambda", StringComparison.Ordinal))
        {
            body = HandBuiltModel.Block(new ExpressionStatement(
                new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, model.Interner.GetOrCreateFunctionType([], integer))));
        }

        object member = site switch
        {
            "an init accessor" => new Property("Depth", integer, default) { DeclaringType = owner, Setter = new PropertyAccessor { IsInit = true, Body = body } },
            "a method" => new Method("Probe", integer, [], default) { Body = body, DeclaringType = owner },
            _ => new Constructor("Derived", owner, [], default) { Body = body, DeclaringType = owner },
        };

        var findings = model.Analyze(new AccessorAnalyzer(), body, owner: owner, member: member);

        Assert.Equal(Enumerable.Repeat("MIST0217", refusals), findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ASpreadWritesTheGetOnlyPropertyInItsConstructionFrame(bool constructing, int refusals)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Bag");
        var tuple = model.Interner.GetOrCreateTupleType([model.Type("Int32"), model.Type("String")]);
        var property = new Property("S", tuple, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var target = new SpreadExpression(HandBuiltModel.Node(), new PropertyReferenceExpression(HandBuiltModel.Node(37), property), tuple);
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("v", tuple));
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, tuple)));
        object member = constructing
            ? new Constructor("Bag", owner, [], default) { Body = body, DeclaringType = owner }
            : new Method("Fill", model.Type("Void"), [], default) { Body = body, DeclaringType = owner };

        var findings = model.Analyze(new AccessorAnalyzer(), body, owner: owner, member: member);

        Assert.Equal(Enumerable.Repeat("MIST0215", refusals), findings.Select(finding => finding.Number.Value));
    }
}