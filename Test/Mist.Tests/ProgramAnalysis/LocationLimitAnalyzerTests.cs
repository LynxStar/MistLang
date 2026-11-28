using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="LocationLimitAnalyzer"/> refuses, once and where it is written, a context value of a <c>linear</c> or
/// <c>affine</c> struct the C# backend cannot hold by location, and a ref struct local async code would hold across an
/// await; code the backend completes synchronously holds no ref struct across one.
/// </summary>
[Trait("Tier", "2")]
public sealed class LocationLimitAnalyzerTests
{
    private static readonly IMistType Void = HandBuiltModel.Struct("Void");

    [Theory]
    [InlineData("an async member", new[] { "MIST0581" })]
    [InlineData("a synchronous member", new string[0])]
    [InlineData("an async lambda in a synchronous member", new[] { "MIST0581" })]
    [InlineData("a synchronous lambda in an async member", new string[0])]
    [InlineData("an async member releasing it before the await", new string[0])]
    public void ARefStructLocalUsedAfterAnAwaitIsRefusedInAsyncCode(string site, string[] expected)
    {
        var lease = Disciplined(HandBuiltModel.Struct("Lease"), isRef: true);
        var l = Local("l", lease);
        var work = new Method("Work", Void, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = true });
        var look = Static("Look", Void, Parameter("l", lease, OwnershipKind.Unrestricted));
        Statement[] held = site == "an async member releasing it before the await"
            ? [Declare(l, New(lease)), Run(Call(look, Ref(l))), Run(Call(work))]
            : [Declare(l, New(lease)), Run(Call(work)), Run(Call(look, Ref(l)))];
        var body = site.Contains("lambda", StringComparison.Ordinal)
            ? HandBuiltModel.Block(Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(held), false, Void) { IsAsync = site == "an async lambda in a synchronous member" }))
            : HandBuiltModel.Block(held);
        var asynchronous = site is "an async member" or "a synchronous lambda in an async member" or "an async member releasing it before the await";
        var member = new Method("Run", Void, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous }) { Body = body };

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), body, member: member)));
    }

    [Theory]
    [InlineData("a construction", "linear struct", new string[0])]
    [InlineData("a local", "linear struct", new[] { "MIST0582" })]
    [InlineData("a local", "owned struct", new string[0])]
    [InlineData("a construction", "linear ref struct", new[] { "MIST0582" })]
    public void AWithIsRefusedWhereTheBackendCannotInstallItsValueByLocation(string value, string type, string[] expected)
    {
        var installed = type switch
        {
            "linear struct" => Disciplined(HandBuiltModel.Struct("Grip"), isRef: false),
            "linear ref struct" => Disciplined(HandBuiltModel.Struct("Lease"), isRef: true),
            _ => HandBuiltModel.OwnedStruct("Gauge"),
        };
        var q = Local("q", installed);
        var body = value == "a local"
            ? HandBuiltModel.Block(Declare(q, New(installed)), new WithBlockStatement(Ref(q), HandBuiltModel.Block()))
            : HandBuiltModel.Block(new WithBlockStatement(New(installed), HandBuiltModel.Block()));

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), body)));
    }

    [Theory]
    [InlineData(true, new[] { "MIST0582" })]
    [InlineData(false, new string[0])]
    public void AContextClauseOfALinearRefStructIsRefusedWhereItIsDeclared(bool isRef, string[] expected)
    {
        var holder = Class("Program", new MemberModifiers { Accessibility = Accessibility.Public });
        var read = new Method("Read", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        read.ContextBindingsList.Add(new ContextBinding(Disciplined(HandBuiltModel.Struct("Lease"), isRef), "g"));
        holder.MethodsList.Add(read);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), types: [holder])));
    }

    private static StructType Disciplined(StructType type, bool isRef)
    {
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsRef = isRef };
        return type;
    }

    private static string[] Numbers(IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> found)
    {
        return [.. found.Select(diagnostic => diagnostic.Number.Value)];
    }
}