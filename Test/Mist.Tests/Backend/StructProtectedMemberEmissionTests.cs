using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
/// Protected members of a struct (full-accessibility-model Requirements 13.1 and 15.4), which C# refuses to declare.
/// </summary>
public sealed class StructProtectedMemberEmissionTests
{
    private static readonly MemberModifiers Protected = new() { Accessibility = Accessibility.Protected };
    private readonly HandBuiltModel model = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Protected, true, Accessibility.Internal)]
    [InlineData(Accessibility.Public, true, Accessibility.Public)]
    [InlineData(Accessibility.Private, true, Accessibility.Private)]
    [InlineData(Accessibility.Internal, true, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, false, Accessibility.Protected)]
    public void OnlyAStructsProtectedMemberIsRespelled(Accessibility declared, bool inStruct, Accessibility emitted)
    {
        IMistType holder = inStruct ? HandBuiltModel.Struct("Account") : HandBuiltModel.Class("Account");

        Assert.Equal(emitted, StructAccessibility.Of(declared, holder));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EveryKindOfProtectedMemberIsInternalOnTheStructThatDeclaresIt()
    {
        var code = Emit(Declare(HandBuiltModel.Struct("Account")));

        Assert.DoesNotContain("protected", code, StringComparison.Ordinal);
        Assert.Contains("internal Account(int level)", code, StringComparison.Ordinal);
        Assert.Contains("internal readonly int Doubled()", code, StringComparison.Ordinal);
        Assert.Contains("internal static int Shared()", code, StringComparison.Ordinal);
        Assert.Contains("internal int Level ", code, StringComparison.Ordinal);
        Assert.Contains("internal readonly int this[int index]", code, StringComparison.Ordinal);
        Assert.Contains("internal class Note", code, StringComparison.Ordinal);
        Assert.Contains("internal int held;", code, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheMembersADerivedStructAbsorbsAreInternalThereToo()
    {
        var vault = HandBuiltModel.Struct("Vault");
        vault.BaseType = Declare(HandBuiltModel.Struct("Account"));

        var code = Emit(vault);

        Assert.DoesNotContain("protected", code, StringComparison.Ordinal);
        Assert.Contains("internal readonly int Doubled()", code, StringComparison.Ordinal);
        Assert.Contains("internal int Level ", code, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClassKeepsItsProtectedMembers()
    {
        var account = HandBuiltModel.Class("Account");
        _ = AddMethod(account, "Doubled", Protected);

        Assert.Contains("protected int Doubled()", Emit(account), StringComparison.Ordinal);
    }

    private StructType Declare(StructType account)
    {
        var integer = model.Type("Int32");
        account.FieldsList.Add(new Field("held", integer, OwnershipKind.Unrestricted, Protected) { DeclaringType = account });
        account.ConstructorsList.Add(new Constructor("Account", account, [new Parameter("level", integer)], Protected)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(),
        });
        _ = AddMethod(account, "Doubled", Protected);
        _ = AddMethod(account, "Shared", Protected with { IsStatic = true });
        account.PropertiesList.Add(new Property("Level", integer, Protected)
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Public },
        });
        account.IndexersList.Add(new Indexer(integer, [new Parameter("index", integer)], Protected)
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public, Body = Returning() },
        });
        account.NestedTypes.Add(new ClassType("Note", "Probe", account.Scope, account, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = Protected,
        });
        return account;
    }

    private Method AddMethod(ConcreteType owner, string name, MemberModifiers modifiers)
    {
        var method = new Method(name, model.Type("Int32"), [], modifiers) { DeclaringType = owner, Body = Returning() };
        owner.MethodsList.Add(method);
        return method;
    }

    private Block Returning()
    {
        return DeclarationFragments.Returning(HandBuiltModel.Literal(model.Type("Int32"), 1L));
    }

    private string Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}