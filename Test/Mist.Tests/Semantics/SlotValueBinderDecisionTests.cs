using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A value written in a dependent slot becomes a capture: a local typed by the slot's contract and
/// initialized by the value as bound (runtime-dependent-values Requirements 4.1, 5.1 and 5.5).
/// </summary>
public sealed class SlotValueBinderDecisionTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void ADottedPathIsReadMemberByMemberAndTheCaptureIsNamedAndPlacedAsWritten()
    {
        var f = new BindingFragments();
        var holder = HandBuiltModel.Class("Holder");
        var size = new Field("Size", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder };
        holder.FieldsList.Add(size);
        f.Register(holder);
        _ = f.Local("source", holder);
        var name = ParsedSyntax.Parse("source.Size", MistParser.WithPositions.ParseQualifiedIdentifier);
        var values = new SlotValueBinder(f.Binding, f.Builder);

        var bound = values.Bind(name, Slot(f.Built.Type("Int32")));

        var capture = Assert.Single(values.Captures);
        Assert.Same(capture.Value, bound);
        Assert.Equal("source.Size", capture.Name);
        Assert.EndsWith("@0", capture.Value.Name, StringComparison.Ordinal);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);
        Assert.Same(size, Assert.IsType<FieldResult>(read.Member).Field);
        Assert.Equal("source", Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Name);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("error-typed")]
    [InlineData("failed")]
    [InlineData("missing member")]
    [InlineData("no domain")]
    public void AValueThatAlreadyFailedOrASlotWithNoDomainIsAnErrorWithNoCaptureAndNoSecondComplaint(string form)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        _ = f.Local("n", form == "error-typed" ? ErrorType.Instance : integer, failed: form == "failed");
        var name = ParsedSyntax.Parse(form == "missing member" ? "n.Nope" : "n", MistParser.WithPositions.ParseQualifiedIdentifier);

        var values = new SlotValueBinder(f.Binding, f.Builder);

        var bound = values.Bind(name, Slot(form == "no domain" ? null : integer));

        Assert.Same(ErrorType.Instance, bound);
        Assert.Empty(values.Captures);
        Assert.Equal(form == "missing member" ? 1 : 0, f.Diagnostics.ToImmutableArray().Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AForkKeepsItsCapturesAndFailuresSeparateFromTheOriginalUse()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        _ = f.Local("n", integer);
        var name = ParsedSyntax.Parse("n", MistParser.WithPositions.ParseQualifiedIdentifier);
        var slot = Slot(integer);
        var original = new SlotValueBinder(f.Binding, f.Builder);
        var first = original.Bind(name, slot);
        var trial = new BuilderContext(f.Builder, null);
        var fork = Assert.IsType<SlotValueBinder>(original.Fork(trial));

        var second = fork.Bind(name, slot);
        var failed = fork.Bind(ParsedSyntax.Parse("n.Nope", MistParser.WithPositions.ParseQualifiedIdentifier), slot);

        Assert.NotSame(first, second);
        Assert.Same(first, Assert.Single(original.Captures).Value);
        Assert.Same(second, Assert.Single(fork.Captures).Value);
        Assert.Same(ErrorType.Instance, failed);
        _ = Assert.Single(trial.Diagnostics.ToImmutableArray());
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABoundValueIsConvertedToTheSlotsContractThatTypesTheCapture()
    {
        var f = new BindingFragments();
        var narrow = HandBuiltModel.Class("Narrow");
        var wide = HandBuiltModel.Class("Wide");
        var conversion = HandBuiltModel.Conversion(wide, narrow, wide);
        _ = f.Local("n", narrow);
        var values = new SlotValueBinder(f.Binding, f.Builder);

        _ = values.Bind(ParsedSyntax.Parse("n", MistParser.WithPositions.ParseQualifiedIdentifier), Slot(wide));

        var capture = Assert.Single(values.Captures);
        Assert.Same(wide, capture.Type);
        var converted = Assert.IsType<ImplicitConversionExpression>(capture.Initializer);
        Assert.Same(conversion, converted.Operator);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(converted.Operand).Local.Name);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheCapturedValueLivesInTheDomainWithItsRefinementRemoved()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var zeroOrPositive = HandBuiltModel.Refined(integer, "ZeroOrPositiveInt");
        _ = f.Local("n", zeroOrPositive);
        var values = new SlotValueBinder(f.Binding, f.Builder);

        var bound = Assert.IsType<CapturedValue>(values.Bind(ParsedSyntax.Parse("n", MistParser.WithPositions.ParseQualifiedIdentifier), Slot(zeroOrPositive)));

        Assert.Same(integer, bound.Domain);
        Assert.Same(zeroOrPositive, bound.Capture.Type);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueAlreadyConvertedByItsCallerIsCapturedAsGiven(bool converted)
    {
        var built = new HandBuiltModel();
        var narrow = HandBuiltModel.Class("Narrow");
        var wide = HandBuiltModel.Class("Wide");
        var conversion = HandBuiltModel.Conversion(wide, narrow, wide);
        var value = HandBuiltRefinements.Local(narrow, "n", offset: 4);

        var capture = SlotValueBinder.Capture(value, Slot(wide), "written", built.Interner, converted);

        Assert.NotNull(capture);
        Assert.Equal("written", capture.Name);
        Assert.Equal("written@4", capture.Value.Name);
        if(converted)
        {
            Assert.Same(value, capture.Initializer);
        }
        else
        {
            Assert.Same(conversion, Assert.IsType<ImplicitConversionExpression>(capture.Initializer).Operator);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("parsed", "source.Length")]
    [InlineData("past the source", "fallback")]
    [InlineData("unparsed", "fallback")]
    public void TheWrittenSpellingIsTheTrimmedSourceTextOrTheFallback(string origin, string expected)
    {
        var text = "x =  source.Length ;";
        var node = new TrueLiteralExpressionPrimaryNode
        {
            Span = origin == "past the source" ? new Storm.Runtime.SourceSpan(4, text.Length) : new Storm.Runtime.SourceSpan(3, 16),
            Origin = origin == "unparsed" ? TestOrigin.Instance : new ParsedOrigin(new SourceText("hand-built.mist", text)),
        };

        Assert.Equal(expected, SlotValues.Written(origin == "unparsed" ? null : text, node.Span.Start, node.Span.End, "fallback"));
        Assert.Equal(expected, SlotValueBinder.Written(node, "fallback"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("dependent")]
    [InlineData("missing")]
    [InlineData("not dependent")]
    [InlineData("extra parameter")]
    public void ALengthIsCapturedOnlyWhenTheDefinitionsSecondParameterIsDependent(string shape)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        if(shape != "missing")
        {
            var array = f.Built.Type("Array<,>");
            array.TypeParametersList.Add(new TypeParameter("Element", 0, array.Scope, array));
            array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = shape != "not dependent", Domain = integer });
            if(shape == "extra parameter")
            {
                array.TypeParametersList.Add(new TypeParameter("Extra", 2, array.Scope, array));
            }

            _ = f.Built.Model.RegisterType(array);
        }

        var size = f.Local("n", integer);

        var capture = SlotValueBinder.CaptureLength(size, ParsedSyntax.Expression("n"), WellKnownTypes.Array, f.Builder);

        if(shape == "dependent")
        {
            Assert.NotNull(capture);
            Assert.Same(size, capture.Initializer);
            Assert.Same(integer, capture.Type);
        }
        else
        {
            Assert.Null(capture);
        }
    }

    private static TypeParameter Slot(IMistType? domain)
    {
        return new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType?)domain };
    }
}