using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DeclarationPlacementTests
{
    private static MemberModifiers Static => DeclarationFragments.Public with { IsStatic = true };

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("bodiless-method", "method", "Make")]
    [InlineData("bodied-method", "method", "Make")]
    [InlineData("property", "property", "Count")]
    [InlineData("indexer", "indexer", "this[]")]
    public void AStaticMemberOfAnAbstractIsRefused(string member, string kind, string name)
    {
        var fragment = new DeclarationFragments();
        var abstraction = fragment.Abstract("IMake");
        Declare(fragment, abstraction, member, Static);

        var refused = Assert.Single(DeclarationPlacementAnalyzer.StaticMembers(abstraction));

        Assert.Equal(kind, refused.Kind);
        Assert.Equal(name, refused.Name);
        Assert.NotNull(refused.Declaration);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("bodiless-method")]
    [InlineData("bodied-method")]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AnInstanceMemberOfAnAbstractIsAdmitted(string member)
    {
        var fragment = new DeclarationFragments();
        var abstraction = fragment.Abstract("IMake");
        Declare(fragment, abstraction, member, DeclarationFragments.Public);

        Assert.Empty(DeclarationPlacementAnalyzer.StaticMembers(abstraction));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStaticMemberOfAProjectedClrInterfaceIsAdmitted()
    {
        var fragment = new DeclarationFragments();
        var projected = fragment.Abstract("IParsable");
        projected.Modifiers = projected.Modifiers with { IsClrProjected = true };
        Declare(fragment, projected, "bodiless-method", Static);

        Assert.Empty(DeclarationPlacementAnalyzer.StaticMembers(projected));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachStaticMemberOfAnAbstractIsReportedOnceAtItsDeclaration()
    {
        var fragment = new DeclarationFragments();
        var abstraction = fragment.Abstract("IMake");
        Declare(fragment, abstraction, "bodied-method", Static, offset: 30);
        Declare(fragment, abstraction, "property", Static, offset: 50);
        Declare(fragment, abstraction, "bodiless-method", DeclarationFragments.Public, offset: 70);

        var diagnostics = fragment.Run(new DeclarationPlacementAnalyzer());

        Assert.Equal(["MIST0048", "MIST0048"], diagnostics.Select(d => d.Number.Value));
        Assert.Equal([31, 51], diagnostics.Select(d => d.Position().Start.Column).Order());
        Assert.Contains(diagnostics, d => d.Message.Contains("method 'Make' of abstract type 'IMake'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Message.Contains("property 'Count' of abstract type 'IMake'", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("binary-first", "a")]
    [InlineData("binary-second", "b")]
    [InlineData("binary-both", "a,b")]
    [InlineData("unary", "a")]
    [InlineData("implicit-cast", "a")]
    [InlineData("explicit-cast", "a")]
    public void ABareRefOperatorParameterIsRefused(string callable, string refused)
    {
        var vec = HandBuiltModel.Struct("Vec");

        var parameters = DeclarationPlacementAnalyzer.RefParameters(Callable(vec, callable, ByRef));

        Assert.Equal(refused.Split(','), parameters.Select(parameter => parameter.Name));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("binary-first")]
    [InlineData("unary")]
    [InlineData("implicit-cast")]
    public void AByValueOperatorParameterIsAdmitted(string callable)
    {
        var vec = HandBuiltModel.Struct("Vec");

        Assert.Empty(DeclarationPlacementAnalyzer.RefParameters(Callable(vec, callable, default)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReadonlyRefOperatorParameterIsRefused()
    {
        var vec = HandBuiltModel.Struct("Vec");

        var refused = Assert.Single(DeclarationPlacementAnalyzer.RefParameters(Callable(vec, "binary-first", ReadonlyRef)));

        Assert.Equal("a", refused.Name);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadonlyRefOperatorParameterIsReportedWithItsOwnDiagnostic()
    {
        var fragment = new DeclarationFragments();
        var vec = HandBuiltModel.Struct("Vec");
        fragment.Types.Add(vec);
        _ = Callable(vec, "implicit-cast", ReadonlyRef, offset: 30);

        var diagnostic = Assert.Single(fragment.Run(new DeclarationPlacementAnalyzer()));

        Assert.Equal("MIST0042", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
        Assert.Contains("parameter 'a' of the implicit cast operator to 'int'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ARefMethodParameterIsAdmitted()
    {
        var vec = HandBuiltModel.Struct("Vec");
        var bump = new Method("Bump", vec, [new Parameter("v", vec, ByRef)], Static) { DeclaringType = vec };

        Assert.Empty(DeclarationPlacementAnalyzer.RefParameters(bump));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachRefOperatorParameterIsReportedOnceAtTheParameter()
    {
        var fragment = new DeclarationFragments();
        var vec = HandBuiltModel.Struct("Vec");
        fragment.Types.Add(vec);
        _ = Callable(vec, "binary-both", ByRef, offset: 30);
        _ = Callable(vec, "explicit-cast", ByRef, offset: 60);

        var diagnostics = fragment.Run(new DeclarationPlacementAnalyzer());

        Assert.All(diagnostics, d => Assert.Equal("MIST0041", d.Number.Value));
        Assert.Equal([31, 41, 61], diagnostics.Select(d => d.Position().Start.Column).Order());
        Assert.Contains(diagnostics, d => d.Message.Contains("parameter 'b' of operator '+'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Message.Contains("parameter 'a' of the explicit cast operator to 'int'", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, OwnershipKind.Borrowed, true)]
    [InlineData(false, OwnershipKind.Borrowed, false)]
    [InlineData(true, OwnershipKind.Frozen, false)]
    [InlineData(true, OwnershipKind.Owned, false)]
    public void OnlyRefWrittenAheadOfBorrowedIsRefused(bool refFirst, OwnershipKind ownership, bool refused)
    {
        var vec = HandBuiltModel.Struct("Vec");
        var parameter = new Parameter("v", vec, new ParameterModifier(IsReadonly: false, IsRef: true, ownership, ByRefDirection.Ref))
        {
            RefPrecedesOwnership = refFirst,
        };

        Assert.Equal(refused, DeclarationPlacementAnalyzer.WritesRefBorrowed(parameter));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RefBorrowedIsReportedOnceAtEachParameterListThatWritesIt()
    {
        var fragment = new DeclarationFragments();
        var node = fragment.Class("Node");
        var method = DeclarationFragments.Method(node, "Rotate", node);
        method.ParametersList.Add(SlotBorrow("a", node, refFirst: true, offset: 30));
        method.ParametersList.Add(SlotBorrow("b", node, refFirst: false, offset: 40));
        node.IndexersList.Add(new Indexer(node, [SlotBorrow("c", node, refFirst: true, offset: 50)], DeclarationFragments.Public) { DeclaringType = node });
        var extension = new ExtensionBlock("self", "Refusal", new Scope(null), null);
        extension.MethodsList.Add(new Method("Swap", node, [SlotBorrow("d", node, refFirst: true, offset: 60)], DeclarationFragments.Public));
        fragment.Extensions.Add(extension);
        var local = new Method("Local", node, [SlotBorrow("e", node, refFirst: true, offset: 70)], DeclarationFragments.Public);
        fragment.Root = HandBuiltModel.Block(new LocalFunctionStatement(local, []));
        fragment.Owner = node;

        var diagnostics = fragment.Run(new DeclarationPlacementAnalyzer());

        Assert.All(diagnostics, d => Assert.Equal("MIST0511", d.Number.Value));
        Assert.Equal([31, 51, 61, 71], diagnostics.Select(d => d.Position().Start.Column).Order());
        Assert.Contains(diagnostics, d => d.Message.Contains("Parameter 'a' is written 'ref borrowed'", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true, OwnershipKind.Borrowed, false, "MIST0559")]
    [InlineData(false, true, OwnershipKind.Owned, true, "MIST0560")]
    [InlineData(true, true, OwnershipKind.Owned, true, "MIST0560")]
    [InlineData(false, true, OwnershipKind.Borrowed, false, null)]
    [InlineData(true, true, OwnershipKind.Unrestricted, false, null)]
    [InlineData(false, true, OwnershipKind.Frozen, true, null)]
    public void AReadonlySlotBorrowAndRefWithOwnedAreRefusedOnce(bool isReadonly, bool isRef, OwnershipKind ownership, bool refFirst, string? refused)
    {
        var fragment = new DeclarationFragments();
        var node = fragment.Class("Node");
        var parameter = new Parameter("p", node, new ParameterModifier(isReadonly, isRef, ownership)) { RefPrecedesOwnership = refFirst, DeclarationNode = DeclarationFragments.At<ParameterNode>(30) };
        DeclarationFragments.Method(node, "Take", node).ParametersList.Add(parameter);

        var diagnostics = fragment.Run(new DeclarationPlacementAnalyzer());

        Assert.Equal(refused, diagnostics.SingleOrDefault()?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RefWithOwnedOnAnOperatorIsLeftToTheOperatorRefusal()
    {
        var fragment = new DeclarationFragments();
        var node = fragment.Class("Node");
        var parameter = new Parameter("p", node, new ParameterModifier(false, true, OwnershipKind.Owned)) { RefPrecedesOwnership = true, DeclarationNode = DeclarationFragments.At<ParameterNode>(30) };
        node.OperatorsList.Add(new Operator(OperatorKind.Minus, node, [parameter], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = node });

        Assert.Equal("MIST0041", Assert.Single(fragment.Run(new DeclarationPlacementAnalyzer())).Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANewtypeCloneDoesNotRepeatItsSourcesRefusal()
    {
        var fragment = new DeclarationFragments();
        var source = fragment.Class("Node");
        var clone = fragment.Class("Handle");
        clone.CloneSource = source;
        var written = DeclarationFragments.At<ParameterNode>(30);
        DeclarationFragments.Method(source, "Rotate", source).ParametersList.Add(SlotBorrow("a", source, refFirst: true, at: written));
        DeclarationFragments.Method(clone, "Rotate", clone).ParametersList.Add(SlotBorrow("a", clone, refFirst: true, at: written));

        var diagnostic = Assert.Single(fragment.Run(new DeclarationPlacementAnalyzer()));

        Assert.Equal("MIST0511", diagnostic.Number.Value);
    }

    private static Parameter SlotBorrow(string name, IMistType type, bool refFirst, int offset = 20, ParameterNode? at = null)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref))
        {
            RefPrecedesOwnership = refFirst,
            DeclarationNode = at ?? DeclarationFragments.At<ParameterNode>(offset),
        };
    }

    private static ParameterModifier ByRef => new(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref);

    private static ParameterModifier ReadonlyRef => new(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.In);

    private static Method Callable(StructType vec, string callable, ParameterModifier modifier, int offset = 20)
    {
        var first = callable is "binary-second" ? default : modifier;
        var second = callable is "binary-second" or "binary-both" ? modifier : default;
        var a = new Parameter("a", vec, first) { DeclarationNode = DeclarationFragments.At<ParameterNode>(offset) };
        var b = new Parameter("b", vec, second) { DeclarationNode = DeclarationFragments.At<ParameterNode>(offset + 10) };

        if(callable.EndsWith("-cast", StringComparison.Ordinal))
        {
            var cast = new CastOperator(new HandBuiltModel().Type("Int32"), a, callable == "implicit-cast", Static) { DeclaringType = vec };
            vec.CastOperatorsList.Add(cast);
            return cast;
        }

        var op = callable == "unary"
            ? new Operator(OperatorKind.Minus, vec, [a], Static) { DeclaringType = vec }
            : new Operator(OperatorKind.Plus, vec, [a, b], Static) { DeclaringType = vec };
        vec.OperatorsList.Add(op);
        return op;
    }

    private static void Declare(DeclarationFragments fragment, AbstractType owner, string member, MemberModifiers modifiers, int offset = 20)
    {
        var integer = fragment.Built.Type("Int32");

        switch(member)
        {
            case "bodiless-method":
            case "bodied-method":
                owner.MethodsList.Add(new Method("Make", integer, [], modifiers)
                {
                    DeclaringType = owner,
                    DeclarationNode = HandBuiltModel.Node(offset),
                    Body = member == "bodied-method" ? DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 5L)) : null,
                });
                break;

            case "property":
                owner.PropertiesList.Add(new Property("Count", integer, modifiers)
                {
                    DeclaringType = owner,
                    DeclarationNode = HandBuiltModel.Node(offset),
                    Getter = new PropertyAccessor(),
                });
                break;

            default:
                owner.IndexersList.Add(new Indexer(integer, [new Parameter("i", integer)], modifiers)
                {
                    DeclaringType = owner,
                    DeclarationNode = HandBuiltModel.Node(offset),
                });
                break;
        }
    }
}