using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EnumMemberEmissionTests
{
    private const string Box = "System.Runtime.CompilerServices.StrongBox<int>";

    private readonly ClassType integer = new HandBuiltModel().Type("Int32");

    [Fact]
    public void AMemberNamingALaterOneIsInitializedAfterItAndStillComparedInDeclaredOrder()
    {
        var type = Enum(MistAssemblyKind.Self);
        var later = new EnumMember("B", false, HandBuiltModel.Literal(integer, 3));
        type.MembersList.Add(new EnumMember("A", false, Read(type, later)));
        type.MembersList.Add(later);

        var emitted = Emit(type);

        Assert.True(Position(emitted, "B\u03bbHeld = 3") < Position(emitted, "A\u03bbHeld = "), emitted);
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
        Assert.Contains("P\u03bbHeld = ((int)(Probe.Words.R));", emitted, StringComparison.Ordinal);
        Assert.True(Position(emitted, "R\u03bbHeld = 5") < Position(emitted, "P\u03bbHeld = "), emitted);
    }

    [Fact]
    public void AWrittenOutMemberThatNamesAClrEnumsMemberIsStillConvertedToItsNumber()
    {
        var (words, other, foreign) = (Enum(MistAssemblyKind.Self), Enum(MistAssemblyKind.Self, "Other"), Enum(MistAssemblyKind.Ambient, "Foreign"));
        var last = new EnumMember("R", false, Read(foreign, new EnumMember("One", false, HandBuiltModel.Literal(integer, 1))));
        var between = new EnumMember("Q", false, Read(foreign, new EnumMember("Two", false, HandBuiltModel.Literal(integer, 2))));
        words.MembersList.Add(new EnumMember("P", false, Read(other, between)));
        words.MembersList.Add(last);
        other.MembersList.Add(between);
        other.MembersList.Add(new EnumMember("S", false, Read(words, last)));

        var emitted = Emit(words);

        Assert.Contains("P\u03bbHeld = ((int)(((int)Probe.Foreign.Two)));", emitted, StringComparison.Ordinal);
        Assert.Contains("R\u03bbHeld = ((int)Probe.Foreign.One);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberNamingAnotherEnumsMemberEntersAUnionThroughItsUnderlyingType()
    {
        var other = Enum(MistAssemblyKind.Self, "Other");
        var named = new EnumMember("Q", false, HandBuiltModel.Literal(integer, 5));
        other.MembersList.Add(named);
        var words = Enum(MistAssemblyKind.Self);
        words.UnderlyingType = new UnionType([integer, new HandBuiltModel().Type("String")]);
        words.MembersList.Add(new EnumMember("P", false, Read(other, named)));

        Assert.Contains("P\u03bbHeld = ((int)Probe.Other.Q);", Emit(words), StringComparison.Ordinal);
    }

    [Fact]
    public void AValueOfEnumsThatBothComputeMakesAMemberItFindsUnset()
    {
        var (words, other) = EnumsThatNeedEachOther();

        var emitted = Emit(words);

        Assert.Contains("P\u03bbHeld = Probe.Words.P\u03bbMade();", emitted, StringComparison.Ordinal);
        Assert.Contains("(Probe.Other.Q\u03bbTaken())", emitted, StringComparison.Ordinal);
        Assert.Contains("(Probe.Words.R\u03bbTaken())", Emit(other), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberThatCallsIsNotMadeAgainWhileItIsBeingMade()
    {
        var (words, _) = EnumsThatNeedEachOther();

        var emitted = Emit(words);

        Assert.Contains("if(Probe.Words.\u03bbDemand.R\u03bbBusy)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("P\u03bbBusy", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberWaitsForAMemberItConvertsWhileThatIsBeingMadeAndIsMadeOnceThatIs()
    {
        var (words, other) = EnumsThatNeedEachOther();

        var made = Emit(words);
        var released = Emit(other);

        Assert.Contains("if((Probe.Other.\u03bbDemand.Q\u03bbBlocks(walked\u03bb) && Probe.Other.Q\u03bbHeld is null))", made, StringComparison.Ordinal);
        Assert.Contains("Probe.Words.\u03bbDemand.P\u03bbWaits = true;", made, StringComparison.Ordinal);
        Assert.Contains("[System.ThreadStatic] internal static bool P\u03bbWaits;", made, StringComparison.Ordinal);
        Assert.True(
            Position(released, "Probe.Other.\u03bbDemand.Q\u03bbBusy = false;") < Position(released, "Probe.Words.\u03bbDemand.P\u03bbWaits = false;"));
        Assert.True(Position(released, "Probe.Words.\u03bbDemand.P\u03bbWaits = false;") < Position(released, "_ = Probe.Words.P\u03bbMade();"));
    }

    [Fact]
    public void AMemberThatHasNotAskedToWaitYetBlocksWhereAMemberItConvertsDoes()
    {
        var (words, other) = EnumsThatNeedEachOther();
        var last = new EnumMember("T", false, Call(Read(other, other.MembersList[1])));
        other.MembersList[1].Value = Call(Read(other, other.MembersList[0]));
        words.MembersList.Add(last);
        other.MembersList[0].Value = Call(Read(words, words.MembersList[1]));

        var emitted = Emit(other);

        Assert.Contains("Probe.Other.\u03bbDemand.S\u03bbBlocks(walked\u03bb) && Probe.Other.S\u03bbHeld is null", Emit(words), StringComparison.Ordinal);
        Assert.Contains("if(S\u03bbBusy) return Probe.Other.S\u03bbHeld is null;", emitted, StringComparison.Ordinal);
        Assert.Contains("return walked\u03bb.Add(\"Probe.Other.S\u03bbHeld\") && (Probe.Other.\u03bbDemand.Q\u03bbBlocks(walked\u03bb));", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberKeptByAValueIsWaitedForOnlyWhileItCannotBeMade()
    {
        var (words, other) = EnumsThatNeedEachOther();
        words.MembersList.Add(new EnumMember("T", false, Keep(Read(words, words.MembersList[0]))));
        words.MembersList.Add(new EnumMember("U", false, Keep(Read(other, other.MembersList[0]))));

        var emitted = Emit(words);

        Assert.Contains("if((Probe.Words.P\u03bbHeld is null && Probe.Words.\u03bbDemand.P\u03bbBlocks(walked\u03bb)))", Maker(emitted, "T"), StringComparison.Ordinal);
        Assert.Contains("if(!reads\u03bb && Probe.Other.\u03bbDemand.Waited\u03bb)", Maker(emitted, "U"), StringComparison.Ordinal);
    }

    [Fact]
    public void AValueWaitsBeforeAnotherEnumIsInitializedAheadOfIt()
    {
        var (words, other) = EnumsThatNeedEachOther();
        words.MembersList.Add(new EnumMember("T", false, Call(Read(other, other.MembersList[0]))));

        var made = Maker(Emit(words), "T");

        Assert.True(Position(made, "T\u03bbWaits = true;") < Position(made, "RunClassConstructor"), made);
    }

    [Fact]
    public void AMemberReadWhileItIsBeingMadeStopsTheReaderOnceAnyValueHasWaited()
    {
        var (words, _) = EnumsThatNeedEachOther();

        var made = Maker(Emit(words), "R");

        Assert.Contains("if(reads\u03bb && Probe.Other.\u03bbDemand.Waited\u03bb) throw new System.InvalidOperationException(", made, StringComparison.Ordinal);
        Assert.Contains("if(reads\u03bb) Probe.Other.\u03bbDemand.Passed\u03bb = true;", made, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOrdinaryReadOfAMemberThatMayBeLeftWaitingAsksForItWhereItIsUnset()
    {
        var (words, other) = EnumsThatNeedEachOther();

        Assert.Equal("Probe.Words.P\u03bbRead()", BodyEmitter.Render(Read(words, words.MembersList[0]), new DiagnosticBag()));
        Assert.Equal("Probe.Words.R", BodyEmitter.Render(Read(words, words.MembersList[1]), new DiagnosticBag()));
        Assert.Equal("Probe.Other.Q", BodyEmitter.Render(Read(other, other.MembersList[0]), new DiagnosticBag()));
    }

    [Fact]
    public void AnotherThreadWaitsForTheThreadThatLeftAMemberWaitingBeforeItMakesIt()
    {
        var (words, _) = EnumsThatNeedEachOther();

        var emitted = Emit(words);
        var read = Reader(emitted, "P");

        Assert.Contains("internal static volatile System.Action? P\u03bbLeft;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("R\u03bbRead", emitted, StringComparison.Ordinal);
        Assert.True(Position(read, "if(Probe.Words.\u03bbDemand.P\u03bbLeft is null || Probe.Words.\u03bbDemand.P\u03bbWaits) return Probe.Words.P\u03bbHeld!;")
            < Position(read, "Probe.Words.\u03bbDemand.P\u03bbLeft();"));
        Assert.True(Position(read, "Probe.Words.\u03bbDemand.P\u03bbLeft();") < Position(read, "return Probe.Words.P\u03bbMade();"));
    }

    [Fact]
    public void AMemberThatWaitsOnlyForAPossibleReadIsWaitedForByAnotherThreadToo()
    {
        var (words, other) = EnumsThatNeedEachOther();
        var above = new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 3));
        words.MembersList.Add(new EnumMember("T", false, Call(new SwitchExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 5), [new SwitchArm(HandBuiltModel.Node(), above, null, Read(other, other.MembersList[0]))], integer))));

        var emitted = Emit(words);
        var read = Reader(emitted, "T");

        Assert.Contains("if(!reads\u03bb && Probe.Other.\u03bbDemand.Waited\u03bb)", Maker(emitted, "T"), StringComparison.Ordinal);
        Assert.True(Position(read, "Probe.Words.\u03bbDemand.T\u03bbLeft();") < Position(read, "return Probe.Words.T\u03bbMade();"));
    }

    [Fact]
    public void AMemberIsLeftWaitingForTheFirstOfTheseEnumsItsThreadInitializes()
    {
        var (words, other) = EnumsThatNeedEachOther();

        var made = Maker(Emit(words), "P");

        Assert.True(Position(made, "Probe.Other.\u03bbDemand.First\u03bb ??= Probe.Words.\u03bbDemand.\u03bbStart;")
            < Position(made, "Probe.Words.\u03bbDemand.P\u03bbLeft = Probe.Other.\u03bbDemand.First\u03bb;"));
        Assert.Contains("[System.ThreadStatic] internal static System.Action? First\u03bb;", Emit(other), StringComparison.Ordinal);
        Assert.Contains("RunClassConstructor(typeof(Probe.Other).TypeHandle);", Emit(other), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberItsThreadNeverCameBackToIsMadeWhereItIsReadAndAFailedOneIsNot()
    {
        var (words, other) = EnumsThatNeedEachOther();

        var emitted = Emit(words);
        var released = Emit(other);

        Assert.Contains("when(!Probe.Words.\u03bbDemand.P\u03bbReleased || Probe.Words.P\u03bbHeld is not null)", Reader(emitted, "P"), StringComparison.Ordinal);
        Assert.Contains("Probe.Words.\u03bbDemand.P\u03bbReleased = false;", Maker(emitted, "P"), StringComparison.Ordinal);
        Assert.True(Position(released, "Probe.Words.\u03bbDemand.P\u03bbReleased = true;") < Position(released, "_ = Probe.Words.P\u03bbMade();"));
    }

    [Fact]
    public void ADefaultThatMayBeLeftWaitingIsAskedForToo()
    {
        var (words, _) = EnumsThatNeedEachOther();
        words.MembersList[0] = new EnumMember("P", true, words.MembersList[0].Value);

        Assert.Contains("__CreateDefault() => Probe.Words.P\u03bbRead();", Emit(words), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberLeftToItsOwnInitializerIsMadeOnceThatHasPassedItBy()
    {
        var (words, other) = EnumsThatNeedEachOther();
        words.MembersList[0].Value = Call(Lookup(other));
        other.MembersList[0].Value = Call(Read(words, words.MembersList[1]));
        other.MembersList[1].Value = Call(Read(words, words.MembersList[0]));

        var made = Maker(Emit(words), "P");

        Assert.Contains("(reads\u03bb && !Probe.Other.\u03bbDemand.Waited\u03bb && Probe.Words.\u03bbDemand.P\u03bbLeft is null)", made, StringComparison.Ordinal);
        Assert.Contains("if(reads\u03bb && Probe.Words.\u03bbDemand.P\u03bbLeft is not null && !Probe.Words.\u03bbDemand.P\u03bbWaits)", made, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueIsPutInItsFieldWhenItIsMade()
    {
        var (words, _) = EnumsThatNeedEachOther();

        Assert.Contains("CompareExchange(ref System.Runtime.CompilerServices.Unsafe.AsRef(in Probe.Words.P\u03bbHeld), ", Emit(words), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Value")]
    [InlineData("Equals")]
    [InlineData("ToString")]
    [InlineData("GetHashCode")]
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
        Assert.Contains($"_ => \"{name}\",", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Self", "Plain", "Plain")]
    [InlineData("Self", "event", "@event")]
    [InlineData("Self", "Clone", "Clone")]
    [InlineData("Ambient", "Value", "Value")]
    public void AnyOtherMemberKeepsItsSpelling(string declaredIn, string name, string spelled)
    {
        Assert.Equal(spelled, EnumMemberSpelling.Of(Enum(System.Enum.Parse<MistAssemblyKind>(declaredIn)), name));
    }

    private (EnumType Words, EnumType Other) EnumsThatNeedEachOther()
    {
        var (words, other) = (Enum(MistAssemblyKind.Self), Enum(MistAssemblyKind.Self, "Other"));
        var (computed, last) = (new EnumMember("Q", false, Call()), new EnumMember("R", false, Call()));
        words.MembersList.AddRange([new EnumMember("P", false, Read(other, computed)), last]);
        other.MembersList.AddRange([computed, new EnumMember("S", false, Read(words, last))]);
        return (words, other);
    }

    private InvocationExpression Call(params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), integer), arguments, integer, method: null, [.. arguments.Select(_ => integer)]);
    }

    private CastExpression Lookup(EnumType type)
    {
        return new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 5), type, [], integer);
    }

    private InvocationExpression Keep(MemberAccessExpression read)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), integer), [read], integer, method: null, [read.Type]);
    }

    private static string Maker(string emitted, string member)
    {
        var from = emitted[Position(emitted, $"internal static {Box} {member}\u03bbMade(")..];
        return from[..Position(from, $"new {Box}(")];
    }

    private static string Reader(string emitted, string member)
    {
        var from = emitted[Position(emitted, $"internal static {Box} {member}\u03bbAwaited()")..];
        return from[..Position(from, $"{member}\u03bbMade(bool")];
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