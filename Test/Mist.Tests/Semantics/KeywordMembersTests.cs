using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class KeywordMembersTests
{
    private static readonly ClassType Represented = HandBuiltModel.Class("Int32");

    private readonly Value literal = new(HandBuiltModel.Class("Type"));

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesTheRoute()
    {
        var target = typeof(KeywordMembersTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(KeywordTypeMemberLookup).Assembly;
        foreach(var type in new[] { typeof(KeywordMembers), typeof(KeywordMember), typeof(MemberAnswer), typeof(IKeywordMemberSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("static", false, "static named", "named static")]
    [InlineData("static", true, "static named", "named static")]
    [InlineData("instance", false, "static instance", "literal instance")]
    [InlineData("instance", true, "static instance", "literal instance")]
    [InlineData("none", false, "static instance named reported", "named reported")]
    public void TheFirstAnswerThatIsNotAMissDecidesTheReceiver(string answering, bool ambiguous, string route, string expected)
    {
        var node = ParsedSyntax.Postfix("int").Target;
        var steps = new Steps(node, literal.Type, answering, ambiguous);

        var member = Assert.NotNull(KeywordMembers.Resolve(node, literal, Represented, steps));

        Assert.Equal(route, string.Join(' ', steps.Events));
        var receiver = ReferenceEquals(member.Receiver, literal) ? "literal" : ReferenceEquals(member.Receiver, steps.Reference) ? "named" : "other";
        var answer = Assert.Single(steps.Answers, pair => ReferenceEquals(pair.Value.Found, member.Answer.Found));
        Assert.Equal(expected, $"{receiver} {answer.Key}");
        Assert.Same(answer.Value.Constructed, member.Answer.Constructed);
        Assert.Equal(answer.Value.IsReported, member.Answer.IsReported);
    }

    [Theory]
    [InlineData("int[]")]
    [InlineData("int?")]
    [InlineData("int | string")]
    [InlineData("Int32")]
    public void AnyOtherSpellingIsNotLookedUp(string written)
    {
        var node = new TypeLiteralExpressionPrimaryNode { TypeRef = ParsedSyntax.TypeReference(written) };
        var steps = new Steps(node, literal.Type, "static", ambiguous: false);

        Assert.Null(KeywordMembers.Resolve(node, literal, Represented, steps));
        Assert.Null(KeywordMembers.Resolve(HandBuiltModel.Node(), literal, Represented, steps));
        Assert.Empty(steps.Events);
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type { get; } = type;
    }

    private sealed class Steps(SyntaxNode written, IMistType metatype, string answering, bool ambiguous) : IKeywordMemberSteps
    {
        private static readonly ConstructedType Closing = new(HandBuiltModel.Class("Box<>"), [Represented]);

        public List<string> Events { get; } = [];

        public Dictionary<string, MemberAnswer> Answers { get; } = [];

        public IFailureValue Reference { get; } = new Value(Represented);

        public MemberAnswer Static(IMistType represented, bool reportMissing)
        {
            Assert.Same(Represented, represented);
            return Answer(reportMissing ? "reported" : "static", reportMissing);
        }

        public MemberAnswer Instance(IMistType subject)
        {
            Assert.Same(metatype, subject);
            return Answer("instance", isReported: false);
        }

        public IFailureValue Named(SyntaxNode node, IMistType represented)
        {
            Assert.Same(written, node);
            Assert.Same(Represented, represented);
            Events.Add("named");
            return Reference;
        }

        private MemberAnswer Answer(string route, bool isReported)
        {
            Events.Add(route);
            LookupResult found = route != answering ? new NotFoundResult() : ambiguous ? new AmbiguousResult([], 0) : new TypeResult(Represented);
            var answer = new MemberAnswer(found, Closing, isReported || (ambiguous && route == answering));
            Answers.Add(route, answer);
            return answer;
        }
    }
}