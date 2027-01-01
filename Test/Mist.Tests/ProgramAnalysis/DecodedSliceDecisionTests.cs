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

public sealed class DecodedSliceDecisionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("literal slice")]
    [InlineData("stored range")]
    [InlineData("copy joined with equivalent apostrophe")]
    [InlineData("copy before reassignment")]
    public void DecodedAndCapturedLengths_ProveOnlyRuntimeCharacters(string form)
    {
        Assert.Empty(Findings(form));
    }

    [Theory]
    [Trait("Tier", "2")]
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

    [Fact]
    [Trait("Tier", "4")]
    public void StandardToCharArrayCarriesDecodedSliceLengthIntoTheIndexRule()
    {
        var model = StandardModelProbe.Build("""var slice = "a\nb"[0..3]; var last = slice.ToCharArray()[2];""", out var diagnostics);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");
        var body = Assert.IsType<Block>(run.Body);
        var slice = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var last = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);
        var at = Assert.IsType<IndexExpression>(last.Initializer);
        var call = Assert.IsType<InvocationExpression>(at.Receiver);
        var text = Assert.IsType<ClassType>(model.TypesByFQN["Standard.String"]);

        Assert.Same(Assert.Single(text.MethodsList, method => method.Name == "ToCharArray"), call.Method);
        var length = Assert.IsType<SequenceOperation.Length>(call.Sequence);
        Assert.Same(slice.Local, Assert.IsType<LocalReferenceExpression>(length.Source).Local);
        Assert.Same(text, length.Source.Type);
        var array = Assert.IsType<ConstructedType>(call.Type);
        Assert.Same(model.TypesByFQN["Standard.Char"], array.TypeArguments[0]);
        Assert.Same(model.TypesByFQN["Standard.Int32"], Assert.IsType<UnknownValueType>(array.TypeArguments[1]).Domain);
        IntrinsicIndexBounds.AssertClosedParameter(at, "ArrayBounds", model.TypesByFQN["Standard.Int32"]);
        Assert.Empty(new HandBuiltModel().Analyze(new RefinementAnalyzer(), body));
    }

    private static IReadOnlyList<Diagnostic> Findings(string form)
    {
        var h = new HandBuiltRefinements();
        var textType = h.Built.Type("String");
        textType.Modifiers = textType.Modifiers with { IsIntrinsic = true };
        var flag = Local(h.Bool, "flag");
        var statements = new List<Statement> { Give(flag, h.Literal(true)) };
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
            Expression range = new RangeExpression(HandBuiltModel.Node(40), h.Literal(0), h.Literal(pastEnd ? 4 : 3), h.Range);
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
            Assert.IsAssignableFrom<ConcreteType>(array.Definition).TypeParametersList[1].Domain = IntrinsicIndexBounds.CreateDomain(h);
            var chars = h.Built.Interner.GetOrCreateConstructedType(array.Definition,
                [h.Built.Type("Char"), h.Built.Interner.GetOrCreateUnknownValue(h.Int)]);
            var method = new Method("ToCharArray", chars, [], new MemberModifiers { IsIntrinsic = true })
            {
                DeclaringType = textType,
            };
            var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, chars, member: new MethodGroupResult([method]));
            var call = new InvocationExpression(HandBuiltModel.Node(), access, [], chars, method, []);
            receiver = new IndexExpression(HandBuiltModel.Node(40), call, h.Literal(pastEnd ? 3 : 2, offset: 40), h.Built.Type("Char"))
            {
                ParameterType = IntrinsicIndexBounds.Close(h, chars, "ArrayBounds"),
            };
        }

        var resultName = pastEnd && !form.Contains("character access", StringComparison.Ordinal) ? "slice" : "last";
        statements.Add(Give(Local(receiver.Type, resultName), receiver));
        return h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block([.. statements]));
    }
}