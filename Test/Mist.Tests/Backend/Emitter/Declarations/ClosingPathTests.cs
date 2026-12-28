using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SourceSpan = Storm.Runtime.SourceSpan;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "2")]
public sealed class ClosingPathTests
{
    private readonly ClassType host = HandBuiltModel.Class("Host");
    private readonly ClassType box;
    private readonly TypeBodyDeclarationNode boxDeclaration = new()
    {
        Origin = new ParsedOrigin(new SourceText("box.mist", "class Box<T> {}")),
        Span = new SourceSpan(0, 15),
    };
    private readonly Method main;
    private readonly Method grow;

    public ClosingPathTests()
    {
        box = new ClassType("Box<>", "Probe", null, null, new BodyTypeTypeDeclarationNode { TypeBody = boxDeclaration });
        host.Assembly = box.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        main = new Method("Main", host, [], default) { DeclaringType = host };
        grow = Generic("Grow");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DistinctCallersReachOneOwnerAndOneMethodAcrossRefinements(bool refinedFirst)
    {
        var other = new Method("Other", host, [], default) { DeclaringType = host };
        var use = new Method("Use", host, [], default) { DeclaringType = box };
        use.TypeParametersList.Add(new TypeParameter("T", 0, new(null), null));
        use.TypeParametersList.Add(new TypeParameter("U", 1, new(null), null));
        var refined = HandBuiltModel.Refined(host, "Checked");
        var plain = new MethodKey(use, Box(host), [host, Box(host)]);
        var written = new MethodKey(use, Box(refined), [refined, Box(refined)]);
        var closure = Queue(key => key.Declaration == main
            ? [MethodKey.Plain(other), refinedFirst ? written : plain]
            : key.Declaration == other ? [refinedFirst ? plain : written] : []);

        var program = closure.From(main, [host, box]);

        var owner = Assert.Single(program.Declarations, type => type.Declaration == box);
        Assert.Equal(plain, Assert.Single(owner.Members).Signature.Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefinementCannotHideGrowthFromDiscoveryOrTheCensus(bool census)
    {
        var closure = Queue(key => key.Declaration == main ? [new(grow, host, [host])]
            : [new(grow, host, [HandBuiltModel.Refined(Box(key.Arguments[0]))])], census ? new EmitterCensus() : null);

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedSpecialization, refusal.Descriptor);
        Assert.Equal("Host.Grow", Assert.IsType<SymbolValue>(refusal.Arguments[0]).Spelling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentExpansionsStopAtTheirOwnLimitsAndReportTheLastInQueueOrder(bool census)
    {
        var next = Generic("Next");
        var closure = Queue(key => key.Declaration == main
            ? [new(grow, host, [host]), new(next, host, [host])]
            : [new(key.Declaration, host, [Box(key.Arguments[0])])], census ? new EmitterCensus() : null);

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Equal("Host.Next", Assert.IsType<SymbolValue>(refusal.Arguments[0]).Spelling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrowthThroughOneOrTwoMethodsEndsAtTheRepeatedUse(bool mutual)
    {
        var other = mutual ? Generic("More") : grow;
        var source = new SourceText("call.mist", "box.Grow<Box<T>>(n)");
        var site = new MethodCallSuffixPostfixSuffixNode
        {
            Origin = new ParsedOrigin(source),
            Span = new SourceSpan(3, source.Contents.Length - 3),
            Name = new Storm.Runtime.Token((int)TokenKind.IDENTIFIER, new SourceSpan(4, 4), default, default, Storm.Runtime.TokenChannel.Default, "Grow"),
            TypeArgs = new TypeArgumentListNode { Span = new SourceSpan(8, 8) },
        };
        var closure = Queue(key => key.Declaration == main ? [new(grow, host, [host])]
            : [new(key.Declaration == grow ? other : grow, host, [Box(key.Arguments[0])])], site: site);

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedSpecialization, refusal.Descriptor);
        Assert.Equal(new NameValue("Grow<Box<T>>"), refusal.Arguments[1]);
        Assert.Equal(new SourceRange(new SourceIdentity(source), 4, 12), refusal.Location);
        Assert.Equal(new RelatedLocation(RelatedRole.PreviousDeclaration, DiagnosticHelper.ResolveLocation(grow.DeclarationNode!).Location),
            Assert.Single(refusal.Related));
    }

    [Fact]
    public void IncreasingWidthIsGrowthEvenWhenNoElementIsNested()
    {
        grow.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
        var site = Use("Grow<Host, T...>");
        var width = 0;
        var closure = Queue(_ => [new(grow, host, [new LiftedType(host, new TypePackValue([.. Enumerable.Repeat(host, width++)]))])], site: site);

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedPackSpecialization, refusal.Descriptor);
        Assert.Equal("Host.Grow", Assert.IsType<SymbolValue>(refusal.Arguments[0]).Spelling);
        Assert.Equal(new NameValue("Grow<Host, T...>"), refusal.Arguments[1]);
        Assert.Equal(new NameValue("T"), refusal.Arguments[2]);
        Assert.Equal(DiagnosticHelper.ResolveLocation(site).Location, refusal.Location);
    }

    [Fact]
    public void NestingInsideAPackAfterItsWidthSettlesIsTypeGrowth()
    {
        grow.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
        IMistType element = host;
        var closure = Queue(key =>
        {
            var pack = new TypePackValue(key.Declaration == main ? [] : [element]);
            element = Box(element);
            return [new(grow, host, [new LiftedType(host, pack)])];
        });

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedSpecialization, refusal.Descriptor);
    }

    [Fact]
    public void AccessorCopiesRetainTheIdentityOfTheProperty()
    {
        var property = new Property("Next", host, default) { DeclaringType = box };
        var closure = Queue(key => [new(new MemberBody(property, "Next", host, default) { DeclaringType = box }, Box(key.Owner), [])]);

        var refusal = Refusal(() => closure.From(main, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedSpecialization, refusal.Descriptor);
        Assert.Equal("Box.Next", Assert.IsType<SymbolValue>(refusal.Arguments[0]).Spelling);
    }

    [Fact]
    public void ARecursiveFieldIsCheckedEvenBeforeAnyBodyIsQueued()
    {
        var parameter = box.TypeParametersList[0];
        var site = Use("Box<Box<T>>");
        box.FieldsList.Add(new Field("Next", Box(Box(parameter)), default, default)
        {
            DeclaringType = box,
            DeclarationNode = new FieldDeclarationNode { Type = site },
        });
        host.FieldsList.Add(new Field("First", Box(host), default, default) { DeclaringType = host });
        var closure = Queue(_ => []);

        var refusal = Refusal(() => closure.From(null, [host, box]));

        Assert.Same(BackendDiagnostics.UnboundedSpecialization, refusal.Descriptor);
        Assert.Equal("Box", Assert.IsType<SymbolValue>(refusal.Arguments[0]).Spelling);
        Assert.Equal(new NameValue("Box<Box<T>>"), refusal.Arguments[1]);
        Assert.Equal(DiagnosticHelper.ResolveLocation(site).Location, refusal.Location);
        Assert.Equal(DiagnosticHelper.ResolveLocation(boxDeclaration).Location, Assert.Single(refusal.Related).Location);
    }

    [Fact]
    public void SiblingsAndARecursiveCallWithAFixedArgumentRemainFinite()
    {
        var closure = Queue(key => key.Declaration == main
            ? [new(grow, host, [host]), new(grow, host, [Box(Box(host))])]
            : [new(grow, host, [Box(host)])]);

        var program = closure.From(main, [host, box]);

        Assert.Equal(4, program.Declarations.Single(type => type.Declaration == host).Members.Length);
    }

    [Fact]
    public void AFixedArgumentCanMoveThroughAnotherPositionBeforeTheCycleSettles()
    {
        grow.TypeParametersList.Add(new TypeParameter("U", 1, new(null), host));
        var closure = Queue(key => key.Declaration == main
            ? [new(grow, host, [host, host])]
            : [new(grow, host, [Box(key.Arguments[1]), Box(host)])]);

        var program = closure.From(main, [host, box]);

        Assert.Equal(4, program.Declarations.Single(type => type.Declaration == host).Members.Length);
    }

    private Method Generic(string name)
    {
        var method = new Method(name, host, [], default) { DeclaringType = host, DeclarationNode = HandBuiltModel.Node(12, "host.mist") };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new(null), host));
        return method;
    }

    private ConstructedType Box(IMistType argument)
    {
        return new ConstructedType(box, [argument]);
    }

    private static Diagnostic Refusal(Action discover)
    {
        var refusal = Assert.Throws<UnsupportedConstructException>(discover);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        refusal.Report(diagnostics);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal(PipelineStage.Backend, finding.Stage);
        return finding;
    }

    private static TypeReferenceNode Use(string spelling)
    {
        return new TypeReferenceNode
        {
            Origin = new ParsedOrigin(new SourceText("call.mist", $"    {spelling};")),
            Span = new SourceSpan(4, spelling.Length),
        };
    }

    private static CloseDeclarations Queue(Func<MethodKey, MethodKey[]> calls, EmitterCensus? census = null, SyntaxNode? site = null)
    {
        var visits = 0;
        return new CloseDeclarations(signature =>
        {
            Assert.True(++visits <= 6);
            var use = visits == 1 ? null : site;
            var references = new BodyReferences([], [.. calls(signature.Key).Select(target => (target, use))], []);
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), references);
        }, census);
    }
}