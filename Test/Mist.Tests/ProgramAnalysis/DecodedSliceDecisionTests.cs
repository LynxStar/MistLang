using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DecodedSliceDecisionTests
{
    [Theory]
    [InlineData("literal slice")]
    [InlineData("stored range")]
    [InlineData("copy joined with equivalent apostrophe")]
    [InlineData("copy before reassignment")]
    public void DecodedAndCapturedLengths_ProveOnlyRuntimeCharacters(string form)
    {
        Assert.Empty(Findings(form));
    }

    [Theory]
    [InlineData("literal slice past end")]
    [InlineData("stored range past end")]
    [InlineData("literal character access past end")]
    [InlineData("joined apostrophe character access past end")]
    public void SourceEscapeCharacters_DoNotJustifyAnExtraElement(string form)
    {
        var finding = Assert.Single(Findings(form));
        Assert.Equal("MIST0274", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    private static IReadOnlyList<Diagnostic> Findings(string form)
    {
        var h = new HandBuiltRefinements();
        var textType = h.Built.Type("String");
        textType.Modifiers = textType.Modifiers with { IsIntrinsic = true };
        var statements = new List<Statement>();
        var flag = Local(h.Bool, "flag");
        var text = Local(h.String, "text");
        var copy = Local(h.String, "copy");
        Expression receiver = h.Literal(form.Contains("apostrophe", StringComparison.Ordinal) ? @"a\'b" : @"a\nb");
        var hasLocal = form.StartsWith("stored", StringComparison.Ordinal) || form.StartsWith("copy", StringComparison.Ordinal)
            || form.StartsWith("joined", StringComparison.Ordinal);
        if(hasLocal)
        {
            statements.Add(Give(text, receiver));
            receiver = text;
        }

        if(form.StartsWith("copy", StringComparison.Ordinal))
        {
            statements.Add(Give(copy, receiver));
            receiver = copy;
        }

        if(form.Contains("apostrophe", StringComparison.Ordinal))
        {
            statements.Add(If(flag, Evaluate(Assign(receiver, h.Literal("a'b")))));
            receiver = Read(Assert.IsType<LocalReferenceExpression>(receiver).Local);
        }
        else if(form == "copy before reassignment")
        {
            statements.Add(Evaluate(Assign(text, h.Literal("x"))));
        }

        var pastEnd = form.EndsWith("past end", StringComparison.Ordinal);
        if(!form.Contains("character access", StringComparison.Ordinal))
        {
            Expression range = new RangeExpression(HandBuiltModel.Node(40), h.Literal(0L), h.Literal(pastEnd ? 4L : 3L), h.Range);
            if(form.StartsWith("stored", StringComparison.Ordinal) || form == "copy joined with equivalent apostrophe")
            {
                var window = Local(h.Range, "window", 40);
                statements.Add(Give(window, range));
                range = window;
            }

            receiver = new IndexExpression(HandBuiltModel.Node(40), receiver, range, h.String);
        }

        if(!pastEnd || form.Contains("character access", StringComparison.Ordinal))
        {
            if(form is "literal slice" or "stored range")
            {
                var slice = Local(h.String, "slice");
                statements.Add(Give(slice, receiver));
                receiver = slice;
            }

            var array = (ConstructedType)h.Sequence();
            var chars = h.Built.Interner.GetOrCreateConstructedType(array.Definition, [h.Built.Type("Char"), array.TypeArguments[1]]);
            var method = new Method("ToCharArray", chars, [], new MemberModifiers { IsIntrinsic = true })
            {
                DeclaringType = textType,
            };
            var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, chars, member: new MethodGroupResult([method]));
            var call = new InvocationExpression(HandBuiltModel.Node(), access, [], chars, method, []);
            receiver = new IndexExpression(HandBuiltModel.Node(40), call, h.Literal(pastEnd ? 3L : 2L, offset: 40), h.Built.Type("Char"))
            {
                ParameterType = h.Int,
            };
        }

        statements.Add(Evaluate(receiver));
        return h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block([.. statements]));
    }
}