using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EnumMemberEmissionTests
{
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");

    [Fact]
    public void AMemberNamingALaterOneIsInitializedAfterItAndStillComparedInDeclaredOrder()
    {
        var type = Enum(MistAssemblyKind.Self);
        var later = new EnumMember("B", false, HandBuiltModel.Literal(integer, 3));
        type.MembersList.Add(new EnumMember("A", false, Read(type, later)));
        type.MembersList.Add(later);

        var emitted = Emit(type);

        Assert.True(Position(emitted, "Words B = new") < Position(emitted, "Words A = new"), emitted);
        Assert.True(Position(emitted, "return Probe.Words.A;") < Position(emitted, "return Probe.Words.B;"), emitted);
    }

    [Fact]
    public void AMemberNamingAnEnumThatNamesItsOwnIsInitializedWithoutReadingTheOther()
    {
        var (words, other) = (Enum(MistAssemblyKind.Self), Enum(MistAssemblyKind.Self, "Other"));
        var last = new EnumMember("R", false, HandBuiltModel.Literal(integer, 5));
        var between = new EnumMember("Q", false, Read(words, last));
        words.MembersList.Add(new EnumMember("P", false, Read(other, between)));
        words.MembersList.Add(last);
        other.MembersList.Add(between);

        var emitted = Emit(words);

        Assert.DoesNotContain("Other.Q", emitted, StringComparison.Ordinal);
        Assert.Contains("Words P = new Words(new Probe.Other(Probe.Words.R));", emitted, StringComparison.Ordinal);
        Assert.True(Position(emitted, "Words R = new") < Position(emitted, "Words P = new"), emitted);
    }

    [Theory]
    [InlineData("Value")]
    [InlineData("Equals")]
    [InlineData("ToString")]
    [InlineData("GetHashCode")]
    [InlineData("Clone")]
    [InlineData("PrintMembers")]
    [InlineData("op_Implicit")]
    [InlineData("__CreateDefault")]
    [InlineData("Words")]
    [InlineData("Probe")]
    [InlineData("System")]
    public void AMemberNamedAsTheLoweringIsDeclaredAndReadApartFromItAndPrintsItsOwnName(string name)
    {
        var type = Enum(MistAssemblyKind.Self);
        var member = new EnumMember(name, false, HandBuiltModel.Literal(integer, 3));
        type.MembersList.Add(member);

        var emitted = Emit(type);
        var read = BodyEmitter.Render(Read(type, member), new DiagnosticBag());

        Assert.DoesNotContain($"Words {name} = ", emitted, StringComparison.Ordinal);
        Assert.Contains($"Words {read.Split('.')[^1]} = new", emitted, StringComparison.Ordinal);
        Assert.Contains($"return \"{name}\";", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Self", "Plain", "Plain")]
    [InlineData("Self", "event", "@event")]
    [InlineData("Ambient", "Value", "Value")]
    public void AnyOtherMemberKeepsItsSpelling(string declaredIn, string name, string spelled)
    {
        Assert.Equal(spelled, EnumMemberSpelling.Of(Enum(System.Enum.Parse<MistAssemblyKind>(declaredIn)), name));
    }

    private EnumType Enum(MistAssemblyKind kind, string name = "Words")
    {
        return new EnumType(name, "Probe", null, null, null) { Assembly = new MistAssembly("Probe", kind), UnderlyingType = integer };
    }

    private static MemberAccessExpression Read(EnumType type, EnumMember member)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), member.Name, type, member: new EnumMemberResult(member, type));
    }

    private static string Emit(EnumType type)
    {
        var writer = new CSharpWriter();
        EnumEmitter.Emit(type, writer, new DiagnosticBag());
        return writer.ToString();
    }

    private static int Position(string emitted, string text)
    {
        var at = emitted.IndexOf(text, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{text}' is not in the emitted enum:\n{emitted}");
        return at;
    }
}