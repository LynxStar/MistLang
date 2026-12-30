using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// `params TArgs` is always bracket-free, but `Type[]:TArgs` only while it is the list's only pack, so
/// adding a second pack changes how the first is written at every use site.
/// </summary>
public sealed class TypePackDeclarationTests
{
    private static (TypePackKind Kind, int? Length) Pack(string parameters, int ordinal)
    {
        var diagnostics = new DiagnosticBag();
        var type = Populate(parameters, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var typeParam = type.TypeParametersList[ordinal];
        return (typeParam.PackKind, typeParam.PackLength);
    }

    private static ClassType Populate(string parameters, DiagnosticBag diagnostics)
    {
        var type = HandBuiltModel.Class("Subject");
        var syntax = ParsedSyntax.Parse(parameters, MistParser.WithPositions.ParseTypeParameterList);
        TypeParameterPopulator.Populate(type, type.Scope, type, syntax, diagnostics);
        return type;
    }

    private static void BindPackMember(TypeResolutionFragments f, string text)
    {
        _ = f.RegisterArray();
        var owner = f.Generic("Subject", "TArgs");
        var parameter = owner.TypeParametersList[0];
        TypeResolutionFragments.Pack(parameter, TypePackKind.Unbracketed,
            Assert.IsType<ConstructedType>(f.Resolver.ConstructArray(f.Binding.Built.Type("Type"), length: null)));
        f.Binding.Types.DeclareTopLevelType(parameter.Name, parameter);
        _ = PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), new BindingContext(f.Binding.Scope, owner), f.Binding.Builder);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ParamsSpelling_IsAnUnbracketedPack()
    {
        Assert.Equal(
            (TypePackKind.Unbracketed, null),
            Pack("<params TArgs, TResult>", ordinal: 0));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NonPackParameter_IsNotAPack()
    {
        Assert.Equal(
            (TypePackKind.None, null),
            Pack("<params TArgs, TResult>", ordinal: 1));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void LoneExplicitPack_IsUnbracketedToo()
    {
        Assert.Equal(
            (TypePackKind.Unbracketed, null),
            Pack("<Type[]:TArgs, TResult>", ordinal: 0));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void SecondPackDemotesBothToBracketed()
    {
        Assert.Equal(
            (TypePackKind.Bracketed, null),
            Pack("<Type[]:A, Type[]:B>", ordinal: 0));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void FixedSizeDomain_PinsTheArity()
    {
        Assert.Equal(
            (TypePackKind.Unbracketed, 3),
            Pack("<Type[3]:TArgs>", ordinal: 0));
    }

    /// <summary>
    /// A pack named in expression position is the comptime Type[] it ranges over, so the size-
    /// agnostic operations are the ARRAY's and need no rule of their own. Asserted through .Length
    /// because that is the one the sample reaches for.
    /// </summary>
    [Fact]
    [Trait("Tier", "2")]
    public void PackArity_IsReadableInExpressionPosition()
    {
        var f = new TypeResolutionFragments();
        BindPackMember(f, "TArgs.Length");

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void MemberThePackDomainDoesNotHave_IsStillRefused()
    {
        var f = new TypeResolutionFragments();
        BindPackMember(f, "TArgs.Nonsense");

        _ = Assert.Single(f.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0301" && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TwoBracketFreePacks_AreRefused()
    {
        var diagnostics = new DiagnosticBag();
        var type = Populate("<params A, params B>", diagnostics);

        var error = Assert.Single(diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0404" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("'B' is a second bracket-free pack after 'A'", error.Message);
        Assert.Equal(TypePackKind.Bracketed, type.TypeParametersList[1].PackKind);
    }
}