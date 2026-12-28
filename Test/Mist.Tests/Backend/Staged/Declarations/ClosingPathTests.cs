using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Declarations;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Declarations;

[Trait("Tier", "2")]
public sealed class ClosingPathTests
{
    private readonly ClassType host = HandBuiltModel.Class("Host");
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly Method main;
    private readonly Method grow;

    public ClosingPathTests()
    {
        host.Assembly = box.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        main = new Method("Main", host, [], default) { DeclaringType = host };
        grow = Generic("Grow");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrowthThroughOneOrTwoMethodsEndsAtTheRepeatedUse(bool mutual)
    {
        var other = mutual ? Generic("More") : grow;
        var closure = Queue(key => key.Declaration == main ? [new(grow, host, [host])]
            : [new(key.Declaration == grow ? other : grow, host, [Box(key.Arguments[0])])]);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => closure.From(main, [host, box]));

        Assert.Contains("Grow", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IncreasingWidthIsGrowthEvenWhenNoElementIsNested()
    {
        grow.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
        var width = 0;
        var closure = Queue(_ => [new(grow, host, [new LiftedType(host, new TypePackValue([.. Enumerable.Repeat(host, width++)]))])]);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => closure.From(main, [host, box]));

        Assert.Contains("Grow", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessorCopiesRetainTheIdentityOfTheProperty()
    {
        var property = new Property("Next", host, default) { DeclaringType = box };
        var closure = Queue(key => [new(new MemberBody(property, "Next", host, default) { DeclaringType = box }, Box(key.Owner), [])]);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => closure.From(main, [host, box]));

        Assert.Contains("Next", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARecursiveFieldIsCheckedEvenBeforeAnyBodyIsQueued()
    {
        var parameter = box.TypeParametersList[0];
        box.FieldsList.Add(new Field("Next", Box(Box(parameter)), default, default) { DeclaringType = box });
        host.FieldsList.Add(new Field("First", Box(host), default, default) { DeclaringType = host });
        var closure = Queue(_ => []);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => closure.From(null, [host, box]));

        Assert.Contains("Box", refusal.Message, StringComparison.Ordinal);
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
        var method = new Method(name, host, [], default) { DeclaringType = host };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new(null), host));
        return method;
    }

    private ConstructedType Box(IMistType argument)
    {
        return new ConstructedType(box, [argument]);
    }

    private static CloseDeclarations Queue(Func<MethodKey, MethodKey[]> calls)
    {
        var visits = 0;
        return new CloseDeclarations(signature =>
        {
            Assert.True(++visits <= 6);
            var references = new BodyReferences([], [.. calls(signature.Key)], []);
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), references);
        });
    }
}