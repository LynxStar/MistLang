using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A target-dependent argument is trial-bound under each candidate's parameter, and the candidate is kept
/// only when the trial is a construction the parameter accepts (target-typed-new Requirement 3.4). A
/// construction with one constructor binds without consulting applicability, so its arguments are judged
/// here against the constructor's slots, a params list element by element (variadics Requirement 13.2).
/// </summary>
[Trait("Tier", "2")]
public sealed class ContextualExpressionTrialsDecisionTests
{
    [Theory]
    [InlineData("1", true, true)]
    [InlineData("bad", false, true)]
    [InlineData("missing", false, false)]
    public void RetryingADeferredConstructionAdmitsOnlyEarlierFailures(string argument, bool strict, bool admitted)
    {
        var f = new BindingFragments();
        _ = f.Local("bad", f.Built.Type("Int32"), failed: true);
        var target = Taking(f, "Thing", "Int32");
        var expression = New($"new({argument})");
        var trials = Trials(f);
        var retry = trials.AdmittingPriorFailures;

        Assert.Equal(strict, trials.Fits(expression, target));
        Assert.Same(retry, retry.AdmittingPriorFailures);
        Assert.Equal(admitted, retry.Fits(expression, target));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Null(f.Binding.TargetType);
        Assert.False(f.Binding.TargetTypeIsFailed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANestedConstructionThatCannotTakeItsArgumentRejectsTheOuterTrial(bool innerTakesTheArgument)
    {
        var f = new BindingFragments();
        var thing = HandBuiltModel.Class("Thing");
        var inner = HandBuiltModel.Class("Inner");
        inner.ConstructorsList.Add(Constructor(inner, new Parameter("v", f.Built.Type(innerTakesTheArgument ? "Int32" : "String"))));
        thing.ConstructorsList.Add(Constructor(thing, new Parameter("inner", inner)));

        var fits = Trials(f).Fits(New("new(new(1))"), thing);

        Assert.Equal(innerTakesTheArgument, fits);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("300", false)]
    public void AConstructionArgumentMayBeAConstantThatFitsTheNarrowerSlot(string written, bool fits)
    {
        var f = new BindingFragments();
        var thing = HandBuiltModel.Class("Thing");
        thing.ConstructorsList.Add(Constructor(thing, new Parameter("v", f.Built.Type("Byte"))));

        Assert.Equal(fits, Trials(f).Fits(New($"new({written})"), thing));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void AGenericConstructionIsJudgedAgainstTheParametersItsTargetCloses(string argument, bool fits)
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        box.ConstructorsList.Add(Constructor(box, new Parameter("value", parameter)));
        var target = f.Built.Interner.GetOrCreateConstructedType(box, [f.Built.Type(argument)]);

        Assert.Equal(fits, Trials(f).Fits(New("new(1)"), target));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "expanded", true)]
    [InlineData("String", "expanded", false)]
    [InlineData("Int32", "array", true)]
    public void AParamsConstructionJudgesSpreadArgumentsByElementAndAnArrayByTheParameter(string element, string form, bool fits)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var thing = HandBuiltModel.Class("Thing");
        var collection = f.Builder.Resolver.ConstructArray(f.Built.Type(element), null);
        thing.ConstructorsList.Add(Constructor(thing, new Parameter("values", collection) { IsFlattened = true }));
        _ = f.Local("values", f.Builder.Resolver.ConstructArray(f.Built.Type("Int32"), null));
        var creation = form == "array"
            ? New("new(values)")
            : New("new(1, 2)");

        Assert.Equal(fits, Trials(f).Fits(creation, thing));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "1", true)]
    [InlineData("Byte", "1", true)]
    [InlineData("Byte", "300", false)]
    [InlineData("String", "1", false)]
    public void ALoneArgumentToAParamsConstructionMayBeOneElementOfTheCollection(string element, string written, bool fits)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));

        Assert.Equal(fits, Trials(f).Fits(New($"new({written})"), Collecting(f, "Thing", f.Built.Type(element))));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", 1, true)]
    [InlineData("Int32", 2, true)]
    [InlineData("String", 1, false)]
    [InlineData("String", 2, false)]
    public void AGenericParamsConstructionJudgesElementsByTheTypeItsTargetCloses(string argument, int count, bool fits)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        box.ConstructorsList.Add(Constructor(box, new Parameter("values", f.Builder.Resolver.ConstructArray(parameter, null)) { IsFlattened = true }));
        var target = f.Built.Interner.GetOrCreateConstructedType(box, [f.Built.Type(argument)]);

        Assert.Equal(fits, Trials(f).Fits(New($"new({string.Join(", ", Enumerable.Repeat("1", count))})"), target));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ALoneExpandedArgumentSelectsTheOverloadWhoseConstructionCollectsIt()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var thing = Collecting(f, "Thing", f.Built.Type("Int32"));

        var bound = Pick(f, thing, Collecting(f, "Other", f.Built.Type("String")), "new(1)");

        var call = Assert.IsType<InvocationExpression>(bound);
        Assert.Same(thing, Assert.Single(call.Method!.ParametersList).Type);
        Assert.Same(thing, Assert.IsType<NewExpression>(Assert.Single(call.Arguments)).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "1", true)]
    [InlineData("String", "1", false)]
    [InlineData("Byte", "1", true)]
    [InlineData("Byte", "300", false)]
    [InlineData("Int32,String", "1,text", true)]
    [InlineData("String,Int32", "1,text", false)]
    [InlineData("Int32,String", "1", false)]
    [InlineData("Int32", "1,text", false)]
    [InlineData("", "", true)]
    [InlineData("", "1", false)]
    public void AValuePackConstructionJudgesEachArgumentByTheElementItsTargetCloses(string elements, string arguments, bool fits)
    {
        var f = new BindingFragments();

        Assert.Equal(fits, Trials(f).Fits(New($"new({Written(arguments)})"), Packing(f, Types(f, elements))));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "text,1,2", true)]
    [InlineData("String", "text,text,2", true)]
    [InlineData("String", "text,1,2", false)]
    [InlineData("Int32", "1,1,2", false)]
    [InlineData("Int32", "text,1,text", false)]
    [InlineData("", "text,2", true)]
    [InlineData("Int32,String", "text,1,text,2", true)]
    public void AValuePackConstructionStillJudgesTheFixedParametersAroundThePack(string elements, string arguments, bool fits)
    {
        var f = new BindingFragments();
        var target = Packing(f, Types(f, elements), new Parameter("head", f.Built.Type("String")), new Parameter("tail", f.Built.Type("Int32")));

        Assert.Equal(fits, Trials(f).Fits(New($"new({Written(arguments)})"), target));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "1")]
    [InlineData("Int32,String", "1,text")]
    public void AValuePackConstructionSelectsTheOverloadWhosePackTakesIt(string elements, string arguments)
    {
        var f = new BindingFragments();
        var packed = Packing(f, Types(f, elements));

        var bound = Pick(f, packed, Taking(f, "Str", "String"), $"new({Written(arguments)})");

        var call = Assert.IsType<InvocationExpression>(bound);
        Assert.Same(packed, Assert.Single(call.Method!.ParametersList).Type);
        Assert.Same(packed, Assert.IsType<NewExpression>(Assert.Single(call.Arguments)).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Int32", "String")]
    [InlineData("Int32", "Int32")]
    [InlineData("String", "String")]
    public void AConstructionOnAFailedValueAddsNoComplaintThatNoOverloadMatches(string thingTakes, string otherTakes)
    {
        var f = new BindingFragments();
        _ = f.Local("bad", f.Built.Type("Int32"), failed: true);

        var bound = Pick(f, Taking(f, "Thing", thingTakes), Taking(f, "Other", otherTakes), "new(bad)");

        Assert.True(Assert.IsType<ErrorExpression>(bound).IsReported);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("missing", false)]
    [InlineData("value", false)]
    [InlineData("bad", true)]
    public void AMistakeOfTheCallsOwnIsStillReportedAsNoMatchingOverload(string argument, bool besideAnUnfitArgument)
    {
        var f = new BindingFragments();
        _ = f.Local("bad", f.Built.Type("Int32"), failed: true);
        _ = f.Local("value", f.Built.Type("Boolean"));
        var creation = $"new({argument})";

        _ = besideAnUnfitArgument
            ? Pick(f, Taking(f, "Thing", "Int32"), Taking(f, "Other", "String"), creation, "value")
            : Pick(f, Taking(f, "Thing", "Int32"), Taking(f, "Other", "String"), creation);

        Assert.Equal("MIST0390", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("x", true)]
    [InlineData("bogus", false)]
    public void AConstructionWhoseLambdaBodyReportsAnErrorDoesNotFitEvenThoughItsTypesDo(string body, bool fits)
    {
        var f = new BindingFragments();
        var thing = HandBuiltModel.Class("Thing");
        var int32 = f.Built.Type("Int32");
        thing.ConstructorsList.Add(Constructor(thing, new Parameter("f", f.Built.Interner.GetOrCreateFunctionType([int32], int32))));

        Assert.Equal(fits, Trials(f).Fits(New($"new(x => {body})"), thing));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettlingAgainstAFailedParameterAddsNoComplaintAboutItsMissingTarget(bool targetIsFailed)
    {
        var f = new BindingFragments();

        var bound = ContextualExpressionTrials.BindAgainst(New("new()"), ErrorType.Instance, f.Binding, f.Builder, targetIsFailed);

        _ = Assert.IsType<ErrorExpression>(bound);
        if(targetIsFailed)
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            Assert.Equal(ProgramModelDiagnostics.TargetTypedNewNeedsTargetType.Number, Assert.Single(f.Diagnostics.ToImmutableArray()).Number);
        }

        Assert.Null(f.Binding.TargetType);
        Assert.False(f.Binding.TargetTypeIsFailed);
    }

    private static Expression Pick(
        BindingFragments f, IMistType first, IMistType second, string creation, params string[] rest)
    {
        var owner = HandBuiltModel.Class("Api");
        IMistType[] trailing = [.. rest.Select(_ => f.Built.Type("String"))];
        _ = BindingFragments.Member(owner, "Pick", f.Built.Type("Int32"), [first, .. trailing]);
        _ = BindingFragments.Member(owner, "Pick", f.Built.Type("Int32"), [second, .. trailing]);
        _ = f.Local("api", owner);
        return f.BindPostfix($"api.Pick({string.Join(", ", new[] { creation }.Concat(rest))})", f.Binding);
    }

    private static ClassType Taking(BindingFragments f, string name, string parameter)
    {
        var type = HandBuiltModel.Class(name);
        type.ConstructorsList.Add(Constructor(type, new Parameter("v", f.Built.Type(parameter))));
        return type;
    }

    private static ClassType Collecting(BindingFragments f, string name, IMistType element)
    {
        var type = HandBuiltModel.Class(name);
        type.ConstructorsList.Add(Constructor(type, new Parameter("values", f.Builder.Resolver.ConstructArray(element, null)) { IsFlattened = true }));
        return type;
    }

    private static ConstructedType Packing(BindingFragments f, IMistType[] elements, Parameter? head = null, Parameter? tail = null)
    {
        var type = HandBuiltModel.Class("Pk<>");
        var domain = HandBuiltModel.Class("TypeArray");
        var pack = new TypeParameter("TArgs", 0, type.Scope, type) { PackKind = TypePackKind.Unbracketed, Domain = domain };
        type.TypeParametersList.Add(pack);
        var values = new Parameter("values", f.Built.Interner.GetOrCreateTupleType([new SpreadType(pack)])) { IsFlattened = true };
        type.ConstructorsList.Add(Constructor(type, [.. new[] { head, values, tail }.OfType<Parameter>()]));
        return f.Built.Interner.GetOrCreateConstructedType(type, [f.Built.Interner.LiftPack(domain, new TypePackValue(elements))]);
    }

    private static IMistType[] Types(BindingFragments f, string names)
    {
        return [.. names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(f.Built.Type)];
    }

    private static string Written(string arguments)
    {
        return string.Join(", ", arguments.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(argument => argument == "text" ? "\"text\"" : argument));
    }

    private static ContextualExpressionTrials Trials(BindingFragments f)
    {
        return new ContextualExpressionTrials(f.Binding, f.Builder);
    }

    private static Constructor Constructor(ClassType owner, params Parameter[] parameters)
    {
        return new Constructor(owner.Name, owner, [.. parameters], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        };
    }
    private static UnboundContextualExpression New(string text)
    {
        return new UnboundContextualExpression(ParsedSyntax.Expression(text));
    }
}