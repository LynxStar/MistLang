// PurityJudge.ChainedOf names the Implicit_Constructor of a base that declares no constructor by the base type itself.
// A defaultable base's Field_Initializers are pure expressions (defaultability Requirement 6.1), so a pure constructor
// may chain to it. Nothing holds those of a base over an intrinsic base pure (defaultability Requirement 9.8), so one
// that keeps no pure promise makes the chain a refused call.
//
// A method that is pure only while its receiver is frozen is admitted on a frozen receiver in a pure scope but not in a
// local one, which may not read a frozen input's state (purity Requirement 5.2). The refusal says what the call would
// need (purity Requirement 10.2), so it never tells a local scope that a frozen receiver would do.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityJudgeCallDecisionTests
{
    private const string CallsImpure = "MIST0139";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    private static readonly MemberModifiers Local = Public with { IsLocal = true };
    private static readonly MemberModifiers LocalReadonly = Local with { IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;

    public PurityJudgeCallDecisionTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
    }

    [Theory]
    [InlineData("closed", true)]
    [InlineData("missing", false)]
    [InlineData("different open parameter", false)]
    public void AGenericCallRequiresTheInputBoundAtTheCall(string inputKind, bool admitted)
    {
        var host = HandBuiltModel.Class("Host");
        var input = new TypeParameter("T", 0, new Scope(null), null);
        var callee = new Method("Get", input, [], Pure with { IsStatic = true }) { DeclaringType = host };
        callee.TypeParametersList.Add(input);
        callee.ContextBindingsList.Add(new ContextBinding(input, "x"));

        IMistType required = inputKind == "different open parameter" ? input : integer;
        var call = new InvocationExpression(
            HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [], integer, callee, [])
        {
            ContextTypes = [required],
        };
        var caller = new Method("Read", integer, [], Pure with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        if(inputKind == "closed")
        {
            caller.ContextBindingsList.Add(new ContextBinding(integer, "n"));
        }
        else if(inputKind == "different open parameter")
        {
            var other = new TypeParameter("T", 0, new Scope(null), null);
            caller.TypeParametersList.Add(other);
            caller.ContextBindingsList.Add(new ContextBinding(other, "n"));
        }

        host.MethodsList.AddRange([callee, caller]);
        var findings = model.Analyze(new PurityAnalyzer(), caller.Body, [host], host, caller);

        if(admitted)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0138", finding.Number.Value);
        Assert.Contains($"the ambient '{TypeDisplay.Mist(required)}' through 'Get'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APureAllocationUsesItsBoundConstructorInputs()
    {
        var host = HandBuiltModel.Class("Host");
        var box = HandBuiltModel.Class("Box<>");
        var input = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(input);
        var closed = new ConstructedType(box, [integer]);
        var constructor = new Constructor("Box", box, [], Pure) { DeclaringType = box };
        constructor.ContextBindingsList.Add(new ContextBinding(input, "x"));
        box.ConstructorsList.Add(constructor);
        var allocation = new NewExpression(HandBuiltModel.Node(37), closed, [], constructor, [], []) { ContextTypes = [integer] };
        var caller = new Method("Make", closed, [], Pure with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(allocation, closed)),
        };
        caller.ContextBindingsList.Add(new ContextBinding(integer, "n"));
        host.MethodsList.Add(caller);

        Assert.Empty(model.Analyze(new PurityAnalyzer(), caller.Body, [host, box], host, caller));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APureBaseChainUsesTheInputForItsClosedBase(bool written)
    {
        var root = HandBuiltModel.Class("Base<>");
        var input = new TypeParameter("T", 0, root.Scope, root);
        root.TypeParametersList.Add(input);
        var target = new Constructor("Base", root, [], Pure) { DeclaringType = root };
        target.ContextBindingsList.Add(new ContextBinding(input, "x"));
        root.ConstructorsList.Add(target);
        var derived = HandBuiltModel.Class("Derived", new ConstructedType(root, [integer]));
        var constructor = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(),
            ChainKind = written ? ConstructorChainKind.Base : ConstructorChainKind.None,
            ChainedConstructor = written ? target : null,
            ChainContextTypes = written ? [integer] : null,
        };
        constructor.ContextBindingsList.Add(new ContextBinding(integer, "n"));
        derived.ConstructorsList.Add(constructor);

        Assert.Empty(model.Analyze(new PurityAnalyzer(), constructor.Body, [root, derived], derived, constructor));
    }

    [Fact]
    public void APureSliceUsesTheInputBoundForTheSliceMethod()
    {
        var strip = HandBuiltModel.Class("Strip<>");
        var input = new TypeParameter("T", 0, strip.Scope, strip);
        strip.TypeParametersList.Add(input);
        var closed = new ConstructedType(strip, [integer]);
        var count = new Property("Count", integer, Pure) { DeclaringType = strip, Getter = new PropertyAccessor { IsAuto = true } };
        var slice = new Method("Slice", integer, [new Parameter("start", integer), new Parameter("length", integer)], Pure)
        {
            DeclaringType = strip,
        };
        slice.ContextBindingsList.Add(new ContextBinding(input, "x"));
        strip.PropertiesList.Add(count);
        strip.MethodsList.Add(slice);
        var range = new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 0L), HandBuiltModel.Literal(integer, 1L), model.Type("Range"));
        var read = new IndexExpression(HandBuiltModel.Node(37), HandBuiltModel.Literal(closed), range, integer)
        {
            Slice = new CountedSlice(count, null, slice) { ContextTypes = [integer] },
        };
        var host = HandBuiltModel.Class("Host");
        var caller = new Method("Read", integer, [], Pure with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(read, integer)),
        };
        caller.ContextBindingsList.Add(new ContextBinding(integer, "n"));
        host.MethodsList.Add(caller);

        Assert.Empty(model.Analyze(new PurityAnalyzer(), caller.Body, [strip, host], host, caller));
    }

    [Fact]
    public void APureConstructorChainingToABaseWithNoDeclaredConstructor_IsAdmitted()
    {
        var root = HandBuiltModel.Class("Base");
        root.FieldsList.Add(new Field("Stamp", integer, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = root,
            Initializer = HandBuiltModel.Literal(integer, 1L),
        });
        var derived = HandBuiltModel.Class("Derived", root);
        var constructor = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(),
        };
        derived.ConstructorsList.Add(constructor);

        var findings = model.Analyze(new PurityAnalyzer(), constructor.Body, [], derived, constructor);

        Assert.Same(root, PurityJudge.ChainedOf(constructor));
        Assert.True(findings.Count == 0, string.Join("; ", findings.Select(finding => finding.Message)));
    }

    [Fact]
    public void APureConstructorChainingToANonDefaultableBaseWithNoDeclaredConstructor_IsRefusedNamingTheBase()
    {
        var clr = HandBuiltModel.Class("Clr");
        clr.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var tick = new Method("Tick", integer, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = clr,
        };
        clr.MethodsList.Add(tick);
        var root = HandBuiltModel.Class("Base", clr);
        root.FieldsList.Add(new Field("Stamp", integer, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = root,
            Initializer = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), tick), [], integer, tick, []),
        });
        var derived = HandBuiltModel.Class("Derived", root);
        var constructor = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(),
        };
        derived.ConstructorsList.Add(constructor);

        var finding = Assert.Single(model.Analyze(new PurityAnalyzer(), constructor.Body, [], derived, constructor));

        Assert.Same(root, PurityJudge.ChainedOf(constructor));
        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("chain to the constructor of 'Base'", finding.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Theory]
    [InlineData("pure", OwnershipKind.Unrestricted, "; an owned or frozen receiver would be needed")]
    [InlineData("local", OwnershipKind.Frozen, "; an owned receiver would be needed")]
    [InlineData("local readonly", OwnershipKind.Frozen, "; an owned receiver would be needed")]
    public void AFrozenReceiverCallRefusalNamesTheReceiverTheScopeKindNeeds(string scope, OwnershipKind receiver, string needed)
    {
        var store = HandBuiltModel.OwnedClass("Store");
        var level = new Field("Level", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = store };
        store.FieldsList.Add(level);
        var peek = new Method("Peek", integer, [], Pure)
        {
            DeclaringType = store,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), level), integer)),
        };
        store.MethodsList.Add(peek);
        var host = HandBuiltModel.Class("Host");
        var s = new LocalVariable("s", store)
        {
            Ownership = receiver,
            Parameter = new Parameter("s", store, new ParameterModifier(false, false, receiver)),
        };
        var call = new InvocationExpression(
            HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), s), peek.Name, integer),
            [], integer, peek, []);
        var modifiers = scope switch
        {
            "pure" => Pure,
            "local" => Local,
            _ => LocalReadonly,
        };
        var m = new Method("M", integer, [s.Parameter], modifiers)
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        host.MethodsList.Add(m);

        var finding = Assert.Single(model.Analyze(new PurityAnalyzer(), m.Body, [store, host], host, m));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("only while its receiver is frozen", finding.Message, StringComparison.Ordinal);
        Assert.EndsWith(needed, finding.Message.TrimEnd('.'), StringComparison.Ordinal);
    }
}