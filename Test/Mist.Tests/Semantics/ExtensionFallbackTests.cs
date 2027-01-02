using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionFallbackTests
{
    private const int Depth = 8;

    private readonly BindingFragments fragments = new();

    private readonly SyntaxNode[] calls = [.. Enumerable.Range(0, Depth).Select(offset => HandBuiltModel.Node(offset))];

    private int bindings;

    [Fact]
    public void ACallTheMostSpecificBlocksAnswerIsBoundOnceHoweverDeepItIsNested()
    {
        _ = Nested(0, fragments.Binding, fragments.Builder, _ => true);

        Assert.Equal(Depth, bindings);
    }

    [Fact]
    public void CallsOnlyALessSpecificBlockAnswersDoNotDoubleWithEachLevel()
    {
        _ = Nested(0, fragments.Binding, fragments.Builder, widened => widened);

        Assert.InRange(bindings, 2 * Depth, Depth * Depth);
    }

    [Fact]
    public void CallsNothingAnswersDoNotDoubleWithEachLevel()
    {
        _ = Nested(0, fragments.Binding, fragments.Builder, _ => false);

        Assert.InRange(bindings, 2 * Depth, Depth * Depth);
    }

    [Fact]
    public void AnAnswerIsKeptApartForEachTypeALocalAroundTheCallHas()
    {
        var number = fragments.Built.Type("Int32");
        var text = fragments.Built.Type("String");

        Assert.Equal([false, true, false, true], new[] { number, text, number, text }.Select(answeredByLessSpecific));
        Assert.Equal(5, bindings);

        bool answeredByLessSpecific(IMistType type)
        {
            var enclosing = fragments.Binding.Scope;
            var scope = new BodyScope(enclosing);
            scope.DeclareLocal(new LocalVariable("a", type), calls[0], fragments.Diagnostics);
            fragments.Binding.Scope = scope;
            var widest = 0;

            _ = Bind(0, fragments.Binding, fragments.Builder, (group, _, _) =>
            {
                widest = group.Candidates.Count;
                return ReferenceEquals(type, number) || widest > 1;
            });

            fragments.Binding.Scope = enclosing;
            return widest > 1;
        }
    }

    [Theory]
    [InlineData("d.Put()", 3)]
    [InlineData("a.Put()", 4)]
    public void ALocalTheCallDoesNotNameLeavesItsAnswerStanding(string written, int expected)
    {
        calls[0].Parent = ParsedSyntax.Postfix(written);

        foreach(var type in new[] { "Int32", "String" })
        {
            var enclosing = fragments.Binding.Scope;
            var scope = new BodyScope(enclosing);
            scope.DeclareLocal(new LocalVariable("a", fragments.Built.Type(type)), calls[0], fragments.Diagnostics);
            fragments.Binding.Scope = scope;
            _ = Bind(0, fragments.Binding, fragments.Builder, (group, _, _) => group.Candidates.Count > 1);
            fragments.Binding.Scope = enclosing;
        }

        Assert.Equal(expected, bindings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatTheDecidingAttemptReportsAndRecordsIsKeptOnce(bool lessSpecific)
    {
        var inner = fragments.Built.Type("Int32");

        _ = Bind(0, fragments.Binding, fragments.Builder, (group, _, builder) =>
        {
            builder.ProgramModel.OptionalApplications.Record(inner, calls[0]);
            builder.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.GlobalUsingUndefinedNamespace, calls[0], null, new NameValue("Missing"), new NameValue("Probe"));
            return !lessSpecific || group.Candidates.Count > 1;
        });

        _ = Assert.Single(fragments.Builder.ProgramModel.OptionalApplications.Applications);
        _ = Assert.Single(fragments.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalTheArgumentsDeclareIsDeclaredInTheEnclosingScope(bool lessSpecific)
    {
        _ = Bind(0, fragments.Binding, fragments.Builder, (group, child, builder) =>
        {
            Declare("found", child, builder);
            return !lessSpecific || group.Candidates.Count > 1;
        });

        Assert.Contains("found", fragments.Scope.Locals.Keys);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, Depth, Depth)]
    [InlineData(true, 2 * Depth, Depth * Depth)]
    public void CallsWhoseArgumentsDeclareALocalDoNotDoubleWithEachLevel(bool lessSpecific, int fewest, int most)
    {
        _ = Nested(0, fragments.Binding, fragments.Builder, widened => !lessSpecific || widened, (level, child, builder) => Declare($"a{level}", child, builder));

        Assert.InRange(bindings, fewest, most);
        Assert.Equal(Enumerable.Range(0, Depth).Select(level => $"a{level}"), fragments.Scope.Locals.Keys);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnAnswerIsFoundAgainWhicheverScopesHoldTheSameLocals()
    {
        var enclosing = fragments.Binding.Scope;

        foreach(var holders in new[] { new[] { 0, 1 }, [0, 0] })
        {
            BodyScope[] scopes = [new(enclosing), null!];
            scopes[1] = new BodyScope(scopes[0]);

            foreach(var (holder, name) in holders.Zip(["a", "b"]))
            {
                fragments.Binding.Scope = scopes[holder];
                Declare(name, fragments.Binding, fragments.Builder);
            }

            fragments.Binding.Scope = scopes[1];
            _ = Bind(0, fragments.Binding, fragments.Builder, (group, _, _) => group.Candidates.Count > 1);
        }

        Assert.Equal(3, bindings);
    }

    [Theory]
    [InlineData(true, "a1")]
    [InlineData(false, "a0")]
    public void OnlyTheAttemptThatDecidesLeavesWhatItDeclaredAndNarrowed(bool answered, string left)
    {
        var number = fragments.Built.Type("Int32");
        LocalVariable[] narrowed = [new("n0", number), new("n1", number)];

        _ = Bind(0, fragments.Binding, fragments.Builder, (group, child, builder) =>
        {
            var attempt = group.Candidates.Count - 1;
            Declare($"a{attempt}", child, builder);
            child.Scope.Narrow(narrowed[attempt], number);
            return answered && attempt == 1;
        });

        Assert.Equal([left], fragments.Scope.Locals.Keys);
        Assert.Equal([!answered, answered], narrowed.Select(local => BodyScope.NarrowedIn(fragments.Scope, local) is not null));
    }

    [Theory]
    [InlineData("value", true)]
    [InlineData("ref", true)]
    [InlineData("stray", true)]
    [InlineData("prior", true)]
    [InlineData("chain", true)]
    [InlineData("other-syntax", false)]
    public void TrialJudgmentsReachTheSelectedFallback(string refusal, bool widened)
    {
        var number = fragments.Built.Type("Int32");
        var text = fragments.Built.Type("String");
        var node = calls[0];
        var method = new Method("Put", number,
            [new Parameter("value", number, new ParameterModifier { IsRef = refusal == "ref" })], default);
        var group = new MethodGroupExpression(node, null, "Put", [method], null) { LessSpecific = [method] };
        var last = 0;
        var arguments = Assert.IsType<Generated.InvocationSuffixPostfixSuffixNode>(Assert.Single(ParsedSyntax.Postfix("Put(value)").Suffix)).Arguments;
        _ = ExtensionFallback.Bind(node, group, arguments, fragments.Binding, fragments.Builder, (candidates, _, _) =>
        {
            last = candidates.Candidates.Count;
            if(last > 1)
            {
                return HandBuiltModel.Literal(number);
            }

            if(refusal == "prior")
            {
                return new MemberAccessExpression(node, HandBuiltModel.Literal(number), "Missing", number, isFailed: true);
            }

            var bad = new InvocationExpression(refusal == "other-syntax" ? calls[1] : node, HandBuiltModel.Literal(number),
                [HandBuiltModel.Literal(refusal is "value" or "chain" or "other-syntax" ? text : number)], number, method, [number])
            {
                WrittenRef = [refusal == "stray"],
            };
            return refusal is "chain" or "other-syntax"
                ? new InvocationExpression(node, new MemberAccessExpression(node, bad, "Again", number), [], number, null, [])
                : bad;
        });

        Assert.Equal(widened ? 2 : 1, last);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumWithholdingOnlyReplaysAtTheOutermostDecision(bool enclosing)
    {
        var modes = new List<bool>();
        void run()
        {
            _ = Bind(0, fragments.Binding, fragments.Builder, (_, child, _) =>
            {
                modes.Add(child.Enums.IsWithheld);
                child.Enums.WasWanted = true;
                return !child.Enums.IsWithheld;
            });
        }

        if(enclosing)
        {
            var (_, wanted) = fragments.Binding.Enums.Withhold(() => { run(); return true; });
            Assert.True(wanted);
        }
        else
        {
            run();
        }

        Assert.Equal(enclosing ? [true, true] : new[] { true, true, false }, modes);
    }

    private void Declare(string name, BindingContext child, BuilderContext builder)
    {
        child.Scope.DeclareLocal(new LocalVariable(name, fragments.Built.Type("Int32")), calls[0], builder.Diagnostics);
    }

    private Expression Nested(int level, BindingContext ctx, BuilderContext context, Func<bool, bool> answers, Action<int, BindingContext, BuilderContext>? before = null)
    {
        return Bind(level, ctx, context, (group, child, builder) =>
        {
            before?.Invoke(level, child, builder);

            if(level + 1 < Depth)
            {
                _ = Nested(level + 1, child, builder, answers, before);
            }

            return answers(group.Candidates.Count > 1);
        });
    }

    private Expression Bind(int level, BindingContext ctx, BuilderContext context, Func<MethodGroupExpression, BindingContext, BuilderContext, bool> answers)
    {
        var number = fragments.Built.Type("Int32");
        var group = new MethodGroupExpression(calls[level], receiver: null, "Put", [new Method("Put", number, [], default)], null)
        {
            LessSpecific = [new Method("Put", number, [], default)],
        };

        return ExtensionFallback.Bind(calls[level], group, arguments: null, ctx, context, (candidates, child, builder) =>
        {
            bindings++;
            return answers(candidates, child, builder) ? HandBuiltModel.Literal(number) : new ErrorExpression(calls[level]);
        });
    }
}