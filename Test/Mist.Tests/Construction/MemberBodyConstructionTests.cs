using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The intrinsic-or-body contract a callable member is built against (standard-library spec
/// Requirements 5.1-5.4 and 5.15, abstract-type-unification's slots), the 'with' tier a
/// constructor may not choose (MIST0341) and the 'with ref' clause that names no tier (MIST0561).
/// A refused member is still recorded, so nothing downstream cascades from it.
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberBodyConstructionTests
{
    private const int MemberOffset = 40;
    private const int ClauseOffset = 60;

    private readonly BindingFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIntrinsicMemberOfAnAbstractTypeIsRefusedOnceForThat(bool withBody)
    {
        var method = Build(new AbstractType("Shape", "Probe", f.Types, null, null), Method(intrinsic: true, withBody));

        var diagnostic = AssertRefusedOnce("MIST0324");
        Assert.Equal("The 'intrinsic' modifier is not valid on abstract members.", diagnostic.Message);
        Assert.True(method.Modifiers.IsIntrinsic);
    }

    [Fact]
    public void ABodyOnAnIntrinsicMemberOfAnIntrinsicTypeIsRefused()
    {
        var method = Build(Class(intrinsic: true), Method(intrinsic: true, withBody: true));

        var diagnostic = AssertRefusedOnce("MIST0326");
        Assert.Equal("Intrinsic member 'Compute' must not have a body; use ';' to mark it as backend-provided.", diagnostic.Message);
        Assert.NotNull(method.Body);
    }

    [Fact]
    public void AnIntrinsicMemberOfAnOrdinaryTypeIsRefused()
    {
        _ = Build(Class(intrinsic: false), Method(intrinsic: true, withBody: false));

        var diagnostic = AssertRefusedOnce("MIST0328");
        Assert.Equal("Member-level 'intrinsic' is only permitted inside a type that is itself declared 'intrinsic'. Type 'Holder' is not intrinsic.", diagnostic.Message);
    }

    [Fact]
    public void ABodiedIntrinsicMemberOfAnOrdinaryTypeIsRefusedForBoth()
    {
        _ = Build(Class(intrinsic: false), Method(intrinsic: true, withBody: true));

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0326", "MIST0328"], refusals.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refusals, diagnostic => Assert.Equal(MemberOffset + 1, diagnostic.Position().Start.Column));
    }

    [Fact]
    public void AnOrdinaryMemberWithoutABodyOnAConcreteTypeIsRefused()
    {
        var method = Build(Class(intrinsic: true), Method(intrinsic: false, withBody: false));

        var diagnostic = AssertRefusedOnce("MIST0325");
        Assert.Equal("Method 'Compute' must have a body unless it is declared 'intrinsic' or is on an abstract type.", diagnostic.Message);
        Assert.Null(method.Body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIntrinsicMemberOfAnOrdinaryStandardTypeIsAdmittedWithOrWithoutABody(bool withBody)
    {
        var host = new ClassType("Holder", "Standard", OwnedBy(MistAssemblyKind.Standard), null, null);

        var method = Build(host, Method(intrinsic: true, withBody));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal((true, withBody, !withBody), (method.Modifiers.IsIntrinsic, method.Body is not null, method.IsSupplied));
    }

    [Fact]
    public void AnIntrinsicMemberWithoutABodyInAnIntrinsicTypeIsAdmitted()
    {
        var method = Build(Class(intrinsic: true), Method(intrinsic: true, withBody: false));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(method.Modifiers.IsIntrinsic);
        Assert.Null(method.Body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrdinaryMemberOfAnAbstractTypeIsAdmittedAsASlotOrADefault(bool withBody)
    {
        var method = Build(new AbstractType("Shape", "Probe", f.Types, null, null), Method(intrinsic: false, withBody));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(withBody, method.Body is not null);
    }

    [Fact]
    public void TheStandardCatchIntrinsicOnAnExtensionIsAdmitted()
    {
        _ = Build(ExceptionExtension(MistAssemblyKind.Standard), Method(intrinsic: true, withBody: false, name: "Catch"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AUserCatchIntrinsicOnAnExtensionIsRefused()
    {
        _ = Build(ExceptionExtension(MistAssemblyKind.Self), Method(intrinsic: true, withBody: false, name: "Catch"));

        var diagnostic = AssertRefusedOnce("MIST0328");
        Assert.Contains("Type 'extension(self)' is not intrinsic.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned")]
    [InlineData("borrowed")]
    [InlineData("frozen")]
    [InlineData("readonly ref")]
    public void AConstructorThatChoosesTheTierOfThisIsRefusedAndStillRecorded(string tier)
    {
        var constructor = BuildConstructor([], new ThisTierWithClauseWithClauseNode { Tier = Tier(tier) });

        _ = AssertRefusedOnce("MIST0341");
        Assert.NotNull(constructor.Body);
    }

    [Theory]
    [InlineData("an owned class", "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause")]
    [InlineData("an ordinary class", "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'")]
    [InlineData("an extension of an owned class", "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause")]
    [InlineData("an extension of an ordinary class", "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'")]
    public void AWithRefClauseIsRefusedWithTheTiersItsReceiverTypeTakesAndTheMethodIsStillRecorded(string host, string remedy)
    {
        IMethodHost resolved = host switch
        {
            "an owned class" => Class(intrinsic: false, owned: true),
            "an ordinary class" => Class(intrinsic: false),
            _ => new ExtensionBlock("self", "Probe", new ExtensionScope(f.Types), null)
            {
                ResolvedReceiverType = Class(intrinsic: false, owned: host == "an extension of an owned class"),
            },
        };
        var declaration = Method(intrinsic: false, withBody: true);
        declaration.WithClauses = [RefClause()];

        var method = Build(resolved, declaration);

        var diagnostic = AssertRefusedOnce("MIST0561", ClauseOffset);
        Assert.Equal($"A 'with ref' clause gives 'this' no tier; {remedy}.", diagnostic.Message);
        Assert.Null(method.DeclaredThisTier);
    }

    [Fact]
    public void AConstructorWithARefClauseIsRefusedOnceAsGivingNoTier()
    {
        var constructor = BuildConstructor([], RefClause());

        _ = AssertRefusedOnce("MIST0561", ClauseOffset);
        Assert.NotNull(constructor.Body);
    }

    [Fact]
    public void AnAsyncConstructorThatChoosesTheTierOfThisIsRefusedForBoth()
    {
        _ = BuildConstructor(
            [new AsyncModifierModifierNode()],
            new ThisTierWithClauseWithClauseNode { Tier = new BorrowedSpecifierOwnershipSpecifierNode() });

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0323", "MIST0341"], refusals.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refusals, diagnostic => Assert.Equal(MemberOffset + 1, diagnostic.Position().Start.Column));
    }

    [Fact]
    public void AConstructorThatRequiresAContextIsAdmitted()
    {
        var constructor = BuildConstructor(
            [],
            new ContextWithClauseWithClauseNode { Type = BindingFragments.TypeName("Int32"), Name = BindingFragments.Token("clock") });

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal("clock", Assert.Single(constructor.ContextBindingsList).Identifier);
    }

    [Theory]
    [InlineData("ComputeAsync", "Int32", true)]
    [InlineData("LogAsync", "Void", true)]
    [InlineData("ComputeSync", "Int32", false)]
    public void OnlyAsyncReturnsWrapTheResultInTask(string name, string result, bool asyncMethod)
    {
        var task = f.Built.Type("Task<>");
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));
        f.Register(task);
        var declaration = Method(false, true, name);
        declaration.ReturnType = new TypeReferenceNode
        {
            First = result == "Void" ? new VoidSingleTypeRefSingleTypeRefNode()
                : new PrimitiveSingleTypeRefSingleTypeRefNode { PrimitiveType = new IntTypePrimitiveTypeNode() },
        };
        declaration.Modifiers = asyncMethod
            ? [new PublicModifierModifierNode(), new StaticModifierModifierNode(), new AsyncModifierModifierNode()]
            : [new PublicModifierModifierNode(), new StaticModifierModifierNode()];

        var method = Build(Class(false), declaration);

        Assert.Empty(f.Diagnostics.Admitted);
        if(asyncMethod)
        {
            var returned = Assert.IsType<ConstructedType>(method.ReturnType);
            Assert.Same(task, returned.Definition);
            Assert.Same(f.Built.Type(result), Assert.Single(returned.TypeArguments));
        }
        else
        {
            Assert.Same(f.Built.Type(result), method.ReturnType);
        }
    }

    [Fact]
    public void OwnedModifierMarksTheMethodResult()
    {
        var declaration = Method(false, true, "Produce");
        f.Register(HandBuiltModel.Class("Config"));
        declaration.ReturnType = BindingFragments.TypeName("Config");
        declaration.Modifiers = [new PublicModifierModifierNode(), new StaticModifierModifierNode(), new OwnedModifierModifierNode()];

        var method = Build(Class(false), declaration);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.True(method.Modifiers.IsOwned);
    }

    [Theory]
    [InlineData("TakesOwned", OwnershipKind.Owned)]
    [InlineData("Vault", OwnershipKind.Owned)]
    [InlineData("TakesPlain", OwnershipKind.Unrestricted)]
    public void AValueParameterRetainsItsWrittenOwnership(string name, OwnershipKind expected)
    {
        var config = HandBuiltModel.Class("Config");
        f.Register(config);
        var parameter = new ParameterNode
        {
            Name = BindingFragments.Token("c"),
            Type = BindingFragments.TypeName("Config"),
            OwnershipSpecifier = expected == OwnershipKind.Owned ? new WrittenOwnershipSpecifierParameterOwnershipSpecifierNode
            {
                Specifier = new OwnedSpecifierOwnershipSpecifierNode(),
            } : null,
        };
        var parameters = new ParameterListNode { Parameter = parameter };
        Method member;
        if(name == "Vault")
        {
            member = BuildConstructor([new PublicModifierModifierNode()], parameterList: parameters);
        }
        else
        {
            var declaration = Method(false, true, name);
            declaration.Modifiers = [new PublicModifierModifierNode(), new StaticModifierModifierNode()];
            declaration.Parameters = parameters;
            member = Build(Class(false), declaration);
        }

        var result = Assert.Single(member.ParametersList);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(config, result.Type);
        Assert.Equal(expected, result.Modifier.Ownership);
        Assert.False(result.Modifier.IsRef);
    }

    private Diagnostic AssertRefusedOnce(string number, int offset = MemberOffset)
    {
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(number, diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(offset + 1, diagnostic.Position().Start.Column);
        return diagnostic;
    }

    private Method Build(IMethodHost host, MethodDeclarationNode declaration)
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver))
            .Resolve(declaration, host);
        return Assert.Single(host.MethodsList);
    }

    private Constructor BuildConstructor(ModifierNode[] modifiers, WithClauseNode? clause = null, ParameterListNode? parameterList = null)
    {
        var declaration = BindingFragments.At<ConstructorDeclarationNode>(MemberOffset);
        declaration.Modifiers = [.. modifiers];
        declaration.Name = BindingFragments.Token("Holder");
        declaration.WithClauses = clause is null ? [] : [clause];
        declaration.Parameters = parameterList;
        declaration.Body = new CallableBlockBodyCallableBodyNode { Block = new BlockNode() };

        var host = Class(intrinsic: false);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        var constraints = new ConstraintResolver(f.Builder, resolver);
        new ConstructorBuilder(f.Builder, new DelegateResolver(f.Builder, parameters, resolver), constraints).Resolve(declaration, host);
        return Assert.Single(host.ConstructorsList);
    }

    private ClassType Class(bool intrinsic, bool owned = false)
    {
        return new ClassType("Holder", "Probe", f.Types, null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = intrinsic, IsOwned = owned },
        };
    }

    private ExtensionBlock ExceptionExtension(MistAssemblyKind kind)
    {
        return new ExtensionBlock("self", "Standard", new ExtensionScope(OwnedBy(kind)), null)
        {
            ResolvedReceiverType = new ClassType("Exception", "System", null, null, null),
        };
    }

    private FileScope OwnedBy(MistAssemblyKind kind)
    {
        var assembly = new AssemblyScope(new ProgramScope(f.Built.Model), new MistAssembly("Owner", kind), f.Built.Model, new DiagnosticBag());
        var file = new FileScope(assembly, f.Built.Model, new DiagnosticBag());
        file.DeclareTopLevelType("Int32", f.Built.Type("Int32"));
        return file;
    }

    private static MethodDeclarationNode Method(bool intrinsic, bool withBody, string name = "Compute")
    {
        var method = BindingFragments.At<MethodDeclarationNode>(MemberOffset);
        method.Modifiers = intrinsic
            ? [new PublicModifierModifierNode(), new IntrinsicModifierModifierNode()]
            : [new PublicModifierModifierNode()];
        method.ReturnType = BindingFragments.TypeName("Int32");
        method.Name = BindingFragments.Token(name);
        method.Body = withBody
            ? new CallableBlockBodyCallableBodyNode { Block = new BlockNode() }
            : new CallableNoBodyCallableBodyNode();
        return method;
    }

    private static ThisTierWithClauseWithClauseNode RefClause()
    {
        var clause = BindingFragments.At<ThisTierWithClauseWithClauseNode>(ClauseOffset);
        clause.Tier = new RefSpecifierOwnershipSpecifierNode();
        return clause;
    }

    private static OwnershipSpecifierNode Tier(string tier)
    {
        return tier switch
        {
            "owned" => new OwnedSpecifierOwnershipSpecifierNode(),
            "borrowed" => new BorrowedSpecifierOwnershipSpecifierNode(),
            "frozen" => new FrozenSpecifierOwnershipSpecifierNode(),
            _ => new ReadonlyRefSpecifierOwnershipSpecifierNode(),
        };
    }
}