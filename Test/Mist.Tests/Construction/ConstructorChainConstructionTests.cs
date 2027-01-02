using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ConstructorChainConstructionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("static Holder() { }", true, ConstructorChainKind.None)]
    [InlineData("Holder() : this(1) { }", false, ConstructorChainKind.This)]
    [InlineData("Holder() : base(1) { }", false, ConstructorChainKind.Base)]
    public void TheDeclarationKeepsItsScopeNodeAndUnboundChain(string text, bool isStatic, ConstructorChainKind kind)
    {
        var host = Holder();
        var node = Parse(text);

        var constructor = Declare(host, node);

        Assert.Empty(f.Diagnostics.Admitted);
        var scope = Assert.IsType<MethodScope>(constructor.Scope);
        Assert.Same(host.Scope, scope.Parent);
        Assert.Equal(isStatic, scope.IsStatic);
        Assert.Same(host, constructor.DeclaringType);
        Assert.Same(node, constructor.DeclarationNode);
        Assert.Equal(kind, constructor.ChainKind);
        Assert.Same(node.Chain, constructor.ChainNode);
        Assert.Empty(constructor.ChainArgumentsList);
    }

    [Fact]
    public void ARefusedConstructorIsPublishedWithItsConstraintsContextsAndAttributes()
    {
        var mark = new ClassType("MarkAttribute", "Probe", new Scope(null), null, null)
        {
            BaseType = new ClassType("Attribute", "System", new Scope(null), null, null),
        };
        f.Types.DeclareTopLevelType(mark.Name, mark);
        var clause = BindingFragments.At<AdhocRefinementConstraintWhereClauseNode>(60);
        clause.Name = BindingFragments.Token("size");
        clause.Predicate = BindingFragments.At<AndPatternNode>(62);
        var node = Parse("[Mark] async Holder(Int32 size) with borrowed with Int32 clock : this() { }");
        node.Constraints = [clause];

        var constructor = Declare(Holder(), node);

        Assert.Equal(["MIST0323", "MIST0341"], f.Diagnostics.ToImmutableArray().Select(finding => finding.Number.Value));
        Assert.Same(clause.Predicate, Assert.IsType<RefinedType>(Assert.Single(constructor.ParametersList).Type).PredicateNode);
        Assert.Equal("clock", Assert.Single(constructor.ContextBindingsList).Identifier);
        Assert.Same(mark, Assert.Single(constructor.DeclaredAttributesList).AttributeType);
        Assert.Equal(ConstructorChainKind.This, constructor.ChainKind);
        Assert.NotNull(constructor.Body);
    }

    [Fact]
    public void AChainToAClosedBaseReadsItsParametersAndContextsThroughTheClosing()
    {
        var integer = f.Built.Type("Int32");
        var parent = HandBuiltModel.Class("Base");
        var slot = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var target = Target(parent, new Parameter("value", slot));
        target.ContextBindingsList.Add(new ContextBinding(slot, "ambient"));
        var host = Holder();
        host.BaseType = new ConstructedType(parent, [integer]);
        _ = Target(host, new Parameter("value", integer));
        var constructor = Declare(host, Parse("Holder(Int32 value) : base(value) { }"));

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(target, constructor.ChainedConstructor);
        Assert.Same(integer, Assert.Single(constructor.ChainParameterTypes!));
        Assert.Same(integer, Assert.Single(constructor.ChainContextTypes!));
        Assert.Equal([false], constructor.ChainWrittenRef);
        _ = Assert.NotNull(constructor.ChainForm);
        var argument = Assert.IsType<LocalReferenceExpression>(Assert.Single(constructor.ChainArgumentsList));
        Assert.Same(constructor.ParametersList[0], argument.Local.Parameter);
    }

    [Fact]
    public void AnArgumentConvertsToTheSelectedParameter()
    {
        var host = Holder();
        var integer = f.Built.Type("Int32");
        var meters = HandBuiltModel.Class("Meters");
        var conversion = HandBuiltModel.Conversion(meters, integer, meters);
        var target = Target(host, new Parameter("plain", integer), new Parameter("length", meters));
        var constructor = Declare(host, Parse("Holder(Int32 value) : this(value, value) { }"));

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(target, constructor.ChainedConstructor);
        Assert.Equal(2, constructor.ChainArgumentsList.Count);
        _ = Assert.IsType<LocalReferenceExpression>(constructor.ChainArgumentsList[0]);
        Assert.Same(conversion, Assert.IsType<ImplicitConversionExpression>(constructor.ChainArgumentsList[1]).Operator);
    }

    [Fact]
    public void AWrittenRefReachesTheChain()
    {
        var host = Holder();
        var integer = f.Built.Type("Int32");
        var target = Target(
            host, new Parameter("plain", integer), new Parameter("place", integer, new ParameterModifier(true, false, OwnershipKind.Unrestricted, ByRefDirection.Ref, false)));
        var constructor = Declare(host, Parse("Holder(Int32 value) : this(value, ref value) { }"));

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Same(target, constructor.ChainedConstructor);
        Assert.Equal([false, true], constructor.ChainWrittenRef);
    }

    [Fact]
    public void ARefusedSelectionLeavesOneFailureInPlaceOfItsArguments()
    {
        var host = Holder();
        _ = Target(host);
        var node = Parse("Holder(Int32 value) : this(value, value) { }");
        var constructor = Declare(host, node);

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Equal("MIST0385", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        Assert.True(Assert.IsType<ErrorExpression>(Assert.Single(constructor.ChainArgumentsList)).IsReported);
        Assert.Null(constructor.ChainedConstructor);
        Assert.Null(constructor.ChainParameterTypes);
        Assert.Empty(constructor.ChainContextTypes!);
    }

    [Theory]
    [InlineData("value", null)]
    [InlineData("missing", "MIST0296")]
    public void AChainToAMissingBaseBindsItsArgumentsWithoutAFindingOfItsOwn(string argument, string? finding)
    {
        var constructor = Declare(Holder(), Parse($"Holder(Int32 value) : base({argument}) {{ }}"));

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Equal(finding, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
        _ = Assert.Single(constructor.ChainArgumentsList);
        Assert.Null(constructor.ChainedConstructor);
        Assert.Null(constructor.ChainParameterTypes);
        Assert.Null(constructor.ChainContextTypes);
        Assert.Null(constructor.ChainForm);
        Assert.Empty(constructor.ChainWrittenRef);
    }

    private static ConstructorDeclarationNode Parse(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseConstructorDeclaration);
    }

    private static Constructor Target(ClassType owner, params Parameter[] parameters)
    {
        var target = new Constructor(owner.Name, owner, [.. parameters], DeclarationFragments.Public) { DeclaringType = owner };
        owner.ConstructorsList.Add(target);
        return target;
    }

    private Constructor Declare(ClassType host, ConstructorDeclarationNode node)
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new ConstructorBuilder(f.Builder, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver))
            .Resolve(node, host);
        return host.ConstructorsList[^1];
    }

    private ClassType Holder()
    {
        return new ClassType("Holder", "Probe", f.Types, null, null);
    }
}