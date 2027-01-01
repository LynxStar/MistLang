using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class OverloadedSlotArgumentBindingTests
{
    private static BindingFragments Meter(bool hasPack, bool hasBoxInput)
    {
        var fixture = new RuntimeSlotFragments();
        var f = fixture.Binding;
        var meter = fixture.Class("Meter");
        var box = fixture.Class("Box<>");
        _ = fixture.Slot(box, "N");
        var integer = fixture.Int;
        var text = f.Built.Type("String");
        var types = f.Built.Type("Type");
        var packDomain = fixture.Close(fixture.Array().Type, types, new UnknownValueType(integer));

        Method member(string name, bool isStatic, params IMistType[] inputs)
        {
            return RuntimeSlotFragments.Method(meter, name, isStatic, integer, inputs);
        }

        TypeParameter dependent(string name, bool isStatic, IMistType input)
        {
            return fixture.MethodSlot(member(name, isStatic, input));
        }

        void pack(string name, bool isStatic)
        {
            var slot = Parameter(member(name, isStatic, text), "Ts", packDomain);
            slot.IsDependent = true;
            slot.PackKind = TypePackKind.Unbracketed;
        }

        _ = dependent("Foo", false, integer);
        _ = member("Foo", false, integer, integer);
        _ = dependent("Bar", true, integer);
        _ = member("Bar", true, integer, integer);
        fixture.Constrain(dependent("Pos", false, integer), ComparisonKind.GreaterThanOrEqual, 1);
        _ = member("Pos", false, integer, integer);
        fixture.Constrain(dependent("Neg", true, integer), ComparisonKind.LessThanOrEqual, -1);
        _ = member("Neg", true, integer, integer);

        foreach(var (name, isStatic) in new[] { ("Pick", false), ("Choose", true) })
        {
            var method = member(name, isStatic);
            var slot = Parameter(method, "T", types);
            method.ParametersList.Add(new Parameter("x", slot));
            _ = dependent(name, isStatic, integer);
        }

        foreach(var (name, isStatic) in new[] { ("Baz", false), ("Qux", true) })
        {
            _ = dependent(name, isStatic, integer);
            _ = dependent(name, isStatic, text);
        }

        foreach(var (name, isStatic) in new[] { ("Spread", false), ("Fan", true) })
        {
            pack(name, isStatic);
            _ = dependent(name, isStatic, integer);
        }

        foreach(var (name, isStatic) in new[] { ("Wide", false), ("Broad", true) })
        {
            _ = dependent(name, isStatic, integer);
            pack(name, isStatic);
        }

        _ = f.Local("n", integer);
        var p = BodyBinder.ParameterLocal(new Parameter("p", integer));
        f.Scope.DeclareLocal(p, HandBuiltModel.Node(), f.Diagnostics);
        _ = f.Local("s", text);
        _ = f.Local("m", meter);
        if(hasBoxInput)
        {
            _ = f.Local("q", fixture.Close(box, fixture.Literal(3)));
        }

        if(hasPack)
        {
            f.Types.DeclareTopLevelType("Ts", new TypeParameter("Ts", 0, f.Types, null)
            {
                IsDependent = true,
                PackKind = TypePackKind.Unbracketed,
                Domain = packDomain,
            });
        }

        return f;
    }

    private static TypeParameter Parameter(Method method, string name, MistType domain)
    {
        var slot = BindingFragments.Parameter(method, name);
        slot.Domain = domain;
        slot.DeclaringMethod = method;
        return slot;
    }

    [Fact]
    public void AStatedValueBindsTheSlottedOverloadBesideOneThatTakesNoList()
    {
        var calls = Calls("var a = m.Foo<n>(1); var b = Meter.Bar<n>(1); var c = m.Foo<p>(1); var d = Meter.Bar<p>(1);", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.Single(call.Method!.TypeParametersList));
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(CaptureOf(calls[0]).Initializer).Local.Name);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(CaptureOf(calls[1]).Initializer).Local.Name);
        var instanceParameter = Assert.IsType<LocalReferenceExpression>(CaptureOf(calls[2]).Initializer).Local;
        var staticParameter = Assert.IsType<LocalReferenceExpression>(CaptureOf(calls[3]).Initializer).Local;
        Assert.Equal("p", instanceParameter.Name);
        Assert.Equal("p", staticParameter.Name);
        Assert.NotNull(instanceParameter.Parameter);
        Assert.NotNull(staticParameter.Parameter);
    }

    [Fact]
    public void AnOverloadThatTakesNoListIsNeverChosenByAStatedValue()
    {
        var bound = Initializers("var a = m.Foo<n>(1, 2); var b = Meter.Bar<n>(1, 2);", out var diagnostics);

        Assert.All(bound, expression => Assert.IsType<ErrorExpression>(expression));
        Assert.Equal(
            ["MIST0393 method 'Foo'", "MIST0393 method 'Bar'"],
            Errors(diagnostics).Select(error => $"{error.Number.Value} {error.Message.Split(" states")[0]["The call to ".Length..]}"));
    }

    [Fact]
    public void EachCandidateReadsTheListByTheKindOfItsOwnSlot()
    {
        var calls = Calls("var a = m.Pick<n>(1); var b = m.Pick<int>(1); var c = Meter.Choose<n>(1); var d = Meter.Choose<int>(1);", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.True(calls[0].Method!.TypeParametersList[0].IsDependent);
        Assert.False(calls[1].Method!.TypeParametersList[0].IsDependent);
        Assert.True(calls[2].Method!.TypeParametersList[0].IsDependent);
        Assert.False(calls[3].Method!.TypeParametersList[0].IsDependent);
        Assert.Equal("n", CaptureOf(calls[0]).Name);
        Assert.Empty(calls[1].Captures);
        Assert.Equal("n", CaptureOf(calls[2]).Name);
        Assert.Empty(calls[3].Captures);
    }

    [Fact]
    public void ANameThatIsNeitherATypeNorAValueIsReportedOnceAcrossItsReadings()
    {
        _ = Initializers(
            "var a = m.Foo<zzz>(1); var b = Meter.Bar<yyy>(1); var c = m.Pick<xxx>(1); var d = Meter.Choose<www>(1);", out var diagnostics);

        Assert.Equal(
            ["MIST0298 zzz", "MIST0298 yyy", "MIST0298 xxx", "MIST0298 www"],
            Errors(diagnostics).Select(error => $"{error.Number.Value} {error.Message.Split('\'')[1]}"));
    }

    [Fact]
    public void AStatedValueNoCandidateCanTakeIsReportedOnceAndNotAsAType()
    {
        var bound = Initializers("var a = m.Pick<n>(1, 2); var b = Meter.Choose<n>(1, 2);", out var diagnostics);

        Assert.All(bound, expression => Assert.IsType<ErrorExpression>(expression));
        Assert.Equal(["MIST0385", "MIST0385"], Errors(diagnostics).Select(error => error.Number.Value));
    }

    [Fact]
    public void TheCaptureIsMadeOnceOnTheChosenInvocation()
    {
        var calls = Calls("var a = m.Baz<n>(\"t\"); var b = Meter.Qux<n>(\"t\");", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.Equal("string", call.ParameterTypes![0].Name, StringComparer.OrdinalIgnoreCase));
        Assert.Equal("n", CaptureOf(calls[0]).Name);
        Assert.Equal("n", CaptureOf(calls[1]).Name);
    }

    [Fact]
    public void AStatedPathThatDoesNotBindIsReportedOnceAcrossTheCandidatesShapes()
    {
        _ = Initializers("var a = m.Baz<s.Nope>(1); var b = Meter.Qux<s.Nope>(1);", out var diagnostics);

        Assert.Equal(2, Errors(diagnostics).Count);
        Assert.All(Errors(diagnostics), error => Assert.Contains("Nope", error.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void TheSlotsContractRidesOnTheCaptureAndALiteralBindsAsBefore()
    {
        var calls = Calls("var a = m.Pos<n>(1); var b = Meter.Neg<n>(1); var c = m.Foo<4>(1); var d = Meter.Bar<4>(1);", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.Same(calls[0].Method!.TypeParametersList[0].Refinement, Assert.IsType<RefinedType>(CaptureOf(calls[0]).Type).Predicate);
        Assert.Same(calls[1].Method!.TypeParametersList[0].Refinement, Assert.IsType<RefinedType>(CaptureOf(calls[1]).Type).Predicate);
        Assert.Equal(4, Convert.ToInt32(Assert.IsType<LiftedType>(Assert.IsType<MemberAccessExpression>(calls[2].Receiver).TypeArguments[0]).Value));
        Assert.Equal(4, Convert.ToInt32(Assert.IsType<LiftedType>(Assert.IsType<MemberAccessExpression>(calls[3].Receiver).TypeArguments[0]).Value));
        Assert.Empty(calls[2].Captures);
        Assert.Empty(calls[3].Captures);
    }

    [Fact]
    public void ASpreadBesideASlottedOverloadFillsOnlyAPackSlot()
    {
        var calls = Calls("var a = m.Spread<Ts...>(s); var b = Meter.Fan<Ts...>(s);", out var diagnostics, hasPack: true);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.True(call.Method!.TypeParametersList[0].IsPack));
        Assert.All(calls, call => Assert.Empty(call.Captures));
    }

    [Fact]
    public void ASpreadInAFixedSlotBesideASlottedOverloadIsRefusedAsWithoutIt()
    {
        var bound = Initializers("var a = m.Pick<Ts...>(1); var b = Meter.Choose<Ts...>(1);", out var diagnostics, hasPack: true);

        Assert.Equal(
            ["MIST0421 Pick", "MIST0421 Choose"],
            Errors(diagnostics).Select(error => $"{error.Number.Value} {error.Message.Split('\'')[3]}"));
        Assert.All(bound, expression => Assert.True(PriorFailure.Of(expression)));
    }

    [Fact]
    public void AnOrdinarySlotBesideASlottedOverloadReadsANestedLiteralAsAType()
    {
        var calls = Calls("var a = m.Pick<Box<3>>(q); var b = Meter.Choose<Box<3>>(q);", out var diagnostics, hasBoxInput: true);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.False(call.Method!.TypeParametersList[0].IsDependent));
        Assert.All(calls, call => Assert.Empty(call.Captures));
    }

    [Fact]
    public void AnOrdinarySlotBesideASlottedOverloadCapturesANestedValueAsWithoutIt()
    {
        var calls = Calls("var a = m.Pick<Box<n>>(q); var b = Meter.Choose<Box<n>>(q);", out var diagnostics, hasBoxInput: true);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.False(call.Method!.TypeParametersList[0].IsDependent));
        Assert.All(calls, call => Assert.Same(
            NestedCaptureOf(call).Value,
            Assert.IsType<ConstructedType>(Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments[0]).TypeArguments[0]));
    }

    [Fact]
    public void BesideAPackOverloadTheSharedReadingCapturesANestedValue()
    {
        var calls = Calls("var a = m.Wide<Box<n>>(s); var b = Meter.Broad<Box<n>>(s);", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.All(calls, call => Assert.True(call.Method!.TypeParametersList[0].IsPack));
        Assert.All(calls, call => _ = NestedCaptureOf(call));
    }

    [Fact]
    public void AStatedValueBindsTheSlottedOverloadBesideAPackOverload()
    {
        var calls = Calls("var a = m.Wide<n>(1); var b = Meter.Broad<n>(1); var c = m.Wide<int>(s); var d = Meter.Broad<int>(s);", out var diagnostics);

        Assert.Empty(Errors(diagnostics));
        Assert.Equal("n", CaptureOf(calls[0]).Name);
        Assert.Equal("n", CaptureOf(calls[1]).Name);
        Assert.All(calls[2..], call => Assert.True(call.Method!.TypeParametersList[0].IsPack));
        Assert.All(calls[2..], call => Assert.Empty(call.Captures));
    }

    [Fact]
    public void BesideAPackOverloadANameThatIsNeitherIsReportedOnceAndAValueNoneTakesNotAsAType()
    {
        var bound = Initializers(
            "var a = m.Wide<zzz>(1); var b = Meter.Broad<yyy>(1); var c = m.Wide<n>(1, 2); var d = Meter.Broad<n>(1, 2); var e = m.Wide<n>(s); var f = Meter.Broad<n>(s);",
            out var diagnostics);

        Assert.Equal(
            ["MIST0298 zzz", "MIST0298 yyy", "MIST0385", "MIST0385"],
            Errors(diagnostics).Select(error => error.Number.Value == "MIST0298" ? $"{error.Number.Value} {error.Message.Split('\'')[1]}" : error.Number.Value));
        Assert.All(bound[2..4], expression => Assert.IsType<ErrorExpression>(expression));
        Assert.All(bound[4..], expression => Assert.True(Assert.IsType<InvocationExpression>(expression).Method!.TypeParametersList[0].IsDependent));
    }

    private static List<InvocationExpression> Calls(string statements, out ImmutableArray<Diagnostic> diagnostics, bool hasPack = false, bool hasBoxInput = false)
    {
        return [.. Initializers(statements, out diagnostics, hasPack, hasBoxInput).Select(Assert.IsType<InvocationExpression>)];
    }

    private static List<Expression> Initializers(string statements, out ImmutableArray<Diagnostic> diagnostics, bool hasPack = false, bool hasBoxInput = false)
    {
        var fragments = Meter(hasPack, hasBoxInput);
        var bound = fragments.BindStatements(statements);
        diagnostics = fragments.Diagnostics.ToImmutableArray();
        return [.. bound.Statements.Cast<LocalDeclarationStatement>().Select(declaration => declaration.Initializer!)];
    }

    private static SlotCapture CaptureOf(InvocationExpression call)
    {
        var capture = Assert.Single(call.Captures);
        Assert.Same(capture.Value, Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments[0]);
        return capture;
    }

    private static SlotCapture NestedCaptureOf(InvocationExpression call)
    {
        var capture = Assert.Single(call.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        return capture;
    }

    private static List<Diagnostic> Errors(ImmutableArray<Diagnostic> diagnostics)
    {
        return [.. diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
    }
}