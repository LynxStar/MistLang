using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Vault</c> absorbs the bodies of <c>Account</c>, which reach members private to <c>Account</c> that await
/// (specs/struct-inheritance 3.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedSuspendingReachTests
{
    private static readonly MemberModifiers Hidden = new() { Accessibility = Accessibility.Private };

    private readonly LifetimeFragments fragments = new();
    private readonly StructType account = HandBuiltModel.Struct("Account");
    private readonly StructType vault = HandBuiltModel.Struct("Vault");
    private readonly LocalVariable other;

    public AbsorbedSuspendingReachTests()
    {
        vault.BaseType = account;
        other = new LocalVariable("other", account);
        fragments.Model.Model.TaskDrops.RecordDrop(fragments.Risky);
    }

    [Theory]
    [InlineData(Accessibility.Private, "getter", "return await __Absorbed_Probe_Account_Get_Level_0(default, other);", "Name = \"__Get_Level_0\"")]
    [InlineData(Accessibility.Private, "static getter", "return await __Absorbed_Probe_Account_Get_Level_0(default);", "Name = \"__Get_Level_0\"")]
    [InlineData(Accessibility.Private, "setter", "await __Absorbed_Probe_Account_Set_Level_0(default, ", "Name = \"__Set_Level_0\"")]
    [InlineData(Accessibility.Private, "indexer", "return await __Absorbed_Probe_Account_Get_Item_0(default, ", "Name = \"__Get_Item_0\"")]
    [InlineData(Accessibility.Private, "constructor", "return await __Absorbed_Probe_Account_new(default, 1);", "Name = \"__Create_Account_0\"")]
    [InlineData(Accessibility.Private, "writing method", "return await __Absorbed_Probe_Account_Grow(default, ", "Name = \"Grow\"")]
    [InlineData(Accessibility.Public, "getter", "return await Probe.Account.__Get_Level_0(other);", null)]
    [InlineData(Accessibility.Public, "constructor", "return await Probe.Account.__Create_Account_0(1);", null)]
    public void AnAbsorbedBody_CallsAnAwaitingMemberThroughAnAccessorOnlyWhereCSharpRefusesIt(
        Accessibility access, string member, string expected, string? accessor)
    {
        var use = Use(member, new MemberModifiers { Accessibility = access });
        var declared = LifetimeFragments.Declare(other, initializer: null);
        _ = Method("Read", DeclarationFragments.Public, use.Type, HandBuiltModel.Block(declared, new ReturnStatement(use, use.Type)));

        var text = Emit();

        Assert.Contains(expected, text, StringComparison.Ordinal);
        if(accessor is null)
        {
            Assert.DoesNotContain("__Absorbed", text, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains($"UnsafeAccessorKind.StaticMethod, {accessor}", text, StringComparison.Ordinal);
        }
    }

    private Expression Use(string member, MemberModifiers modifiers)
    {
        var node = HandBuiltModel.Node();
        var integer = fragments.Int32;
        var receiver = new LocalReferenceExpression(node, other);
        var one = HandBuiltModel.Literal(integer, 1L);
        switch(member)
        {
            case "constructor":
                var constructor = new Constructor("Account", account, [new Parameter("seed", integer)], modifiers) { DeclaringType = account, Body = Waiting() };
                var plain = new Constructor("Account", account, [], DeclarationFragments.Public) { DeclaringType = account, Body = HandBuiltModel.Block() };
                account.ConstructorsList.AddRange([plain, constructor]);
                return new NewExpression(node, account, [one], constructor, [], [integer]);

            case "indexer":
                var indexer = new Indexer(integer, [new Parameter("at", integer)], modifiers) { DeclaringType = account, Getter = new PropertyAccessor { Body = Waiting(one) } };
                account.IndexersList.Add(indexer);
                return new IndexExpression(node, receiver, one, integer) { Indexer = indexer, ParameterType = integer };

            case "writing method":
                var held = new Field("held", integer, OwnershipKind.Unrestricted, Hidden) { DeclaringType = account };
                account.FieldsList.Add(held);
                var write = new AssignmentExpression(node, new FieldReferenceExpression(node, held), one, integer);
                var grow = Method("Grow", modifiers, integer, Waiting(write));
                return new InvocationExpression(node, new MemberAccessExpression(node, receiver, grow.Name, integer), [], integer, grow, null);
        }

        var property = new Property("Level", integer, modifiers with { IsStatic = member == "static getter" })
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Body = member == "setter" ? HandBuiltModel.Block(new ReturnStatement(one, integer)) : Waiting(one) },
            Setter = member == "setter" ? new PropertyAccessor { Body = Waiting() } : null,
        };
        account.PropertiesList.Add(property);
        if(property.Modifiers.IsStatic)
        {
            return new PropertyReferenceExpression(node, property);
        }

        var access = new MemberAccessExpression(node, receiver, property.Name, integer, member: new PropertyResult(property, account, []));
        return member == "setter" ? new AssignmentExpression(node, access, one, integer) : access;
    }

    private Block Waiting(Expression? result = null)
    {
        var wait = LifetimeFragments.Run(fragments.Call(fragments.Risky));
        return result is null ? HandBuiltModel.Block(wait) : HandBuiltModel.Block(wait, new ReturnStatement(result, result.Type));
    }

    private Method Method(string name, MemberModifiers modifiers, IMistType result, Block body)
    {
        var method = new Method(name, result, [], modifiers) { DeclaringType = account, Body = body };
        account.MethodsList.Add(method);
        return method;
    }

    private string Emit()
    {
        fragments.AddSourceTypes(account, vault);
        using var promotion = AsyncPromotion.Enter(fragments.Model.Model);
        using var receivers = AsyncReceiverSignatures.Enter(fragments.Model.Model);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(vault, ConstraintClosureMap.Build(fragments.Model.Model, diagnostics), fragments.Model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}