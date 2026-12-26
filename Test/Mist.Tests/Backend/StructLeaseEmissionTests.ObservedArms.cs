using System.Text.RegularExpressions;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Fact]
    public void ASwitchUsedAsAValueReusesTheReadOfAnArmWhoseGuardFailed()
    {
        var structure = Affine();
        var source = HandBuiltModel.Class("Source");
        var held = new Property("Held", source, Public) { DeclaringType = structure };
        var next = Next(source);
        var whole = Whole(structure);
        var choice = Choose(Ref(new LocalVariable("lender", structure)),
            Arm(path(null), Number(1), Ref(new LocalVariable("ready", model.Type("Boolean")))), Arm(path(whole), Peek(whole)), Fallback(structure, Number(3)));

        var code = EmitValue(choice);

        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = \w+\.(?<member>Held|Next)\)");
        Assert.Equal(["Held", "Next", "Held", "Next"], reads.Select(read => read.Groups["member"].Value));
        Assert.Equal(reads.Take(2).Select(read => read.Value), reads.Skip(2).Select(read => read.Value));
        Assert.Contains("&& ready => 1, ", code, StringComparison.Ordinal);
        Assert.Contains(" => Peek(ref lender), var _ when true is var _ => 3, ", code, StringComparison.Ordinal);

        PropertyPattern path(LocalVariable? binding)
        {
            return Tests(structure, held, Tests(source, next, Equal(1)), binding);
        }
    }

    [Theory]
    [InlineData("", false, ".Held.Next")]
    [InlineData("", true, ".Held.Next")]
    [InlineData("optional", false, ".Held.GetValueOrDefault().Next")]
    [InlineData("optional", true, ".Held.GetValueOrDefault().Next")]
    [InlineData("union", false, ".Held.AsChitOrNull.GetValueOrDefault().Next")]
    [InlineData("union", true, ".Held.AsChitOrNull.GetValueOrDefault().Next")]
    public void ASwitchOverAClassFieldReadsATestedPropertyOnceForAllItsArms(string carrier, bool located, string read)
    {
        var (structure, next) = Computed(Number(1));
        var whole = Whole(structure);
        var choice = FieldChoice(structure, carrier, whole, next, located ? Ref(whole) : Peek(whole),
            located ? Ref(new LocalVariable("other", structure)) : Number(3));

        var code = located
            ? Emitted(new ExpressionStatement(Call(Bump(structure), null, 0, choice)))
            : EmitValue(choice);

        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = __e\d+(?<read>[\w.()]*\.Next)\)");
        Assert.Equal([read, read], reads.Select(found => found.Groups["read"].Value));
        _ = Assert.Single(reads.Select(found => found.Value).Distinct());
    }

    [Theory]
    [InlineData("assignment", true)]
    [InlineData("call", true)]
    [InlineData("read", false)]
    public void AGetterThatWritesItsStructRunsOnTheCopyEachArmTests(string body, bool writes)
    {
        var structure = Affine();
        var count = IntegerField(structure);
        var self = new ThisExpression(HandBuiltModel.Node(), structure);
        var up = new Method("Up", model.Type("Int32"), [], Public) { DeclaringType = structure, Body = HandBuiltModel.Block(Write(self, count), Return(Number(1))) };
        var next = Computed(structure, body switch
        {
            "assignment" => HandBuiltModel.Block(Write(self, count), Return(Number(1))),
            "call" => HandBuiltModel.Block(Return(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), up), [], up.ReturnType, up, []))),
            _ => HandBuiltModel.Block(Return(Access(self, count))),
        });
        var whole = Whole(structure);

        var code = EmitValue(FieldChoice(structure, "", whole, next, Peek(whole), Number(3)));

        Assert.Equal(writes, code.Contains(".Held is { Next: 1 }", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWritingGetterOfAnOptionalMemberSharesOneCopyWithTheMembersBesideIt(bool optional)
    {
        var inner = HandBuiltModel.Struct("Inner");
        var count = IntegerField(inner);
        var next = Computed(inner, HandBuiltModel.Block(Write(new ThisExpression(HandBuiltModel.Node(), inner), count), Return(Number(1))));
        var structure = Affine();
        var part = new Property("Part", optional ? new UnionType([inner, model.Type("Void")]) : inner, Public) { DeclaringType = structure, Getter = new PropertyAccessor { IsAuto = true } };
        var holder = HandBuiltModel.Class("Holder");
        var field = new Field("Held", structure, default, Public) { DeclaringType = holder };
        var whole = Whole(structure);
        var choice = Choose(Access(Ref(new LocalVariable("holder", holder)), field),
            Arm(Tests(structure, part, Tests(inner, next, Equal(2))), Number(3)), Arm(Tests(structure, part, Tests(inner, next, Equal(1)), whole), Peek(whole)), Fallback(structure, Number(3)));

        Assert.Equal(optional, EmitValue(choice).Contains(".Held is { Part: { Next: 1 } }", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, ".Held.Next")]
    [InlineData(true, ".Held.Inner.Next")]
    public void AStructThatOwesADropRunsItsGetterOnceInItsOwnStorage(bool nested, string read)
    {
        var (structure, next) = WritesAndDrops();
        var box = nested ? HandBuiltModel.OwnedStruct("Box") : structure;
        var inner = new Field("Inner", structure, default, Public) { DeclaringType = box };
        var whole = Whole(box);

        var code = EmitHeld(nested ? [structure, box] : [structure], box, Arm(tested(2, null), Number(3)), Arm(tested(1, whole), Peek(whole)));

        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = \w+(?<read>[\w.()]*\.Next)\)");
        Assert.Equal([read, read], reads.Select(found => found.Groups["read"].Value));
        _ = Assert.Single(reads.Select(found => found.Value).Distinct());

        Pattern tested(int value, LocalVariable? binding)
        {
            return nested ? Holding(box, inner, Tests(structure, next, Equal(value)), binding) : Tests(structure, next, Equal(value), binding);
        }
    }

    [Theory]
    [InlineData(false, ".Held.Inner")]
    [InlineData(true, ".Held.Inner.Item1")]
    public void AStructOneArmWritesInPlaceIsReadInPlaceByEveryArm(bool element, string location)
    {
        var (structure, next) = WritesAndDrops();
        var kept = new Field("Kept", model.Type("Int32"), default, Public) { DeclaringType = structure };
        var box = HandBuiltModel.OwnedStruct("Box");
        var pair = new TupleType([structure, model.Type("Int32")]);
        var inner = new Field("Inner", element ? pair : structure, default, Public) { DeclaringType = box };
        var whole = Whole(box);

        var code = EmitHeld([structure, box], box, Arm(tested(Holding(structure, kept, Equal(0), null), null), Number(3), Ref(new LocalVariable("ready", model.Type("Boolean")))),
            Arm(tested(Tests(structure, next, Equal(5)), null), Number(3)), Arm(tested(Holding(structure, IntegerField(structure), Equal(1), null), whole), Peek(whole)));

        var reads = Regex.Matches(code, @"\(\(__e\d+ = \w+(?<read>[\w.()]*)\)");
        Assert.Equal([$"{location}.Kept", $"{location}.Next", $"{location}.N"], reads.Select(found => found.Groups["read"].Value));

        Pattern tested(Pattern test, LocalVariable? binding)
        {
            return Holding(box, inner, element ? Holding(pair, pair.PositionalFields[0], test, null) : test, binding);
        }
    }

    [Theory]
    [InlineData("optional", @"MistOwnership\.NarrowedPayload\(in \w+\.Held\)\.Inner")]
    [InlineData("union", @"\w+\.Held\.StoredBox\.Inner")]
    public void AStructWrittenInsideAnOptionalOrAUnionIsReadInItsOwnStorageByEveryArm(string carrier, string location)
    {
        var (structure, next) = WritesAndDrops();
        var box = HandBuiltModel.OwnedStruct("Box");
        var inner = new Field("Inner", structure, default, Public) { DeclaringType = box };
        var held = Carried(box, carrier);
        var whole = Whole(box);

        var code = EmitHeld([structure, box], held, Arm(tested(Tests(structure, next, Equal(2)), null), Number(3)),
            Arm(tested(new ConjunctionPattern(HandBuiltModel.Node(), structure, [Tests(structure, next, Equal(1)), Holding(structure, IntegerField(structure), Equal(1), null)]), whole), Peek(whole)));

        var reads = Regex.Matches(code, $@"\(\((?<cell>__e\d+) = {location}\.(?<member>Next|N)\)");
        Assert.Equal(["Next", "Next", "N"], reads.Select(found => found.Groups["member"].Value));
        Assert.Equal(reads[0].Groups["cell"].Value, reads[1].Groups["cell"].Value);
        Assert.DoesNotMatch(@"__e\d+ = [^=]*\.Inner\)", code);

        PropertyPattern tested(Pattern test, LocalVariable? binding)
        {
            return new PropertyPattern(HandBuiltModel.Node(), box, Holding(box, inner, test, null).Subpatterns, binding, Tested(held, box, carrier));
        }
    }

    [Fact]
    public void AGuardMakesARepeatedAutoPropertyOnALiveLocationObservable()
    {
        var structure = Affine();
        var whole = Whole(structure);
        var count = new Property("Count", model.Type("Int32"), Public) { DeclaringType = structure, Getter = new PropertyAccessor { IsAuto = true } };
        var ready = Ref(new LocalVariable("ready", model.Type("Boolean")));
        var choice = Choose(Ref(new LocalVariable("lender", structure)),
            Arm(Tests(structure, count, Equal(2)), Number(3), ready),
            Arm(Tests(structure, count, Equal(1), whole), Peek(whole)), Fallback(structure, Number(3)));

        var code = EmitValue(choice);

        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = lender\.Count\)");
        Assert.Equal(2, reads.Count);
        Assert.Equal(reads[0].Value, reads[1].Value);
        Assert.Contains("&& ready => 3", code[reads[0].Index..reads[1].Index], StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldNoGuardCanChangeKeepsOneNativeTestForEachArm()
    {
        var structure = Affine();
        var whole = Whole(structure);
        var held = new Property("Count", model.Type("Int32"), Public) { DeclaringType = structure, Getter = new PropertyAccessor { IsAuto = true } };

        var code = EmitValue(FieldChoice(structure, "", whole, held, Peek(whole), Number(3)));

        Assert.Contains(".Held is { Count: 2 } => 3, ", code, StringComparison.Ordinal);
        Assert.Contains(".Held is { Count: 1 } => Peek(", code, StringComparison.Ordinal);
    }

    private SwitchExpression FieldChoice(StructType structure, string carrier, LocalVariable whole, Property next, Expression matched, Expression other)
    {
        var held = Carried(structure, carrier);
        var holder = HandBuiltModel.Class("Holder");
        var field = new Field("Held", held, default, Public) { DeclaringType = holder };
        return Choose(Access(Ref(new LocalVariable("holder", holder)), field), Arm(tested(2, null), other), Arm(tested(1, whole), matched), Fallback(held, other));

        PropertyPattern tested(int value, LocalVariable? binding)
        {
            return new PropertyPattern(HandBuiltModel.Node(), structure, Tests(structure, next, Equal(value)).Subpatterns, binding, Tested(held, structure, carrier));
        }
    }

    private IMistType Carried(StructType structure, string carrier)
    {
        return carrier switch
        {
            "optional" => new UnionType([structure, model.Type("Void")]),
            "union" => new UnionType([structure, model.Type("String")]),
            _ => structure,
        };
    }

    private static TypeTestPattern? Tested(IMistType held, StructType structure, string carrier)
    {
        return carrier == "union" ? new TypeTestPattern(HandBuiltModel.Node(), structure, null, structure) { UnionInput = (UnionType)held } : null;
    }

    private (StructType Structure, Property Next) WritesAndDrops()
    {
        var (structure, next) = Computed(Number(1));
        structure.PropertiesList.Add(next);
        structure.MethodsList.Add(new Method("Drop", model.Type("Void"), [], Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        next.Getter!.Body!.Statements = [Write(new ThisExpression(HandBuiltModel.Node(), structure), IntegerField(structure)), .. next.Getter.Body.Statements];
        return (structure, next);
    }

    private string EmitHeld(StructType[] structures, IMistType held, params SwitchArm[] arms)
    {
        var holder = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("Held", held, default, Public) { DeclaringType = holder };
        var lender = new LocalVariable("holder", holder) { Ownership = OwnershipKind.Borrowed, Parameter = new Parameter("holder", holder, new ParameterModifier(false, false, OwnershipKind.Borrowed)) };
        var choice = Choose(Access(Ref(lender), field), [.. arms, Fallback(held, Number(3))]);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("result", choice.Type), choice));
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        model.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        unit.Types.AddRange([.. structures, holder]);
        holder.MethodsList.Add(new Method("Run", model.Type("Void"), [lender.Parameter], Public with { IsStatic = true }) { DeclaringType = holder, Body = body });

        using var graphs = FlowGraphs.Enter(model.Model);
        var (code, diagnostics) = Emit(body, LocalTiers.Declared);
        Assert.Empty(diagnostics);
        return code;
    }

    private static PropertyPattern Holding(IMistType owner, Field field, Pattern pattern, LocalVariable? binding)
    {
        var part = new PropertySubpattern(HandBuiltModel.Node(), field.Name, pattern, field.Type, new FieldResult(field, owner, []));
        return new PropertyPattern(HandBuiltModel.Node(), owner, [part], binding);
    }

    private (StructType Structure, Property Next) Computed(Expression value)
    {
        var structure = Affine();
        return (structure, Computed(structure, HandBuiltModel.Block(Return(value))));
    }

    private Property Computed(StructType structure, Block body)
    {
        return new Property("Next", model.Type("Int32"), Public) { DeclaringType = structure, Getter = new PropertyAccessor { Body = body } };
    }

    private static LocalVariable Whole(StructType structure)
    {
        return new LocalVariable("whole", structure) { Ownership = OwnershipKind.Borrowed };
    }

    private LiteralExpression Number(int value)
    {
        return HandBuiltModel.Literal(model.Type("Int32"), value);
    }

    private InvocationExpression Peek(LocalVariable whole)
    {
        return Call(Static("Peek", model.Type("Int32"), Borrowed("value", whole.Type)), null, 0, Ref(whole));
    }

    private static string EmitValue(SwitchExpression choice)
    {
        return Emitted(new LocalDeclarationStatement(new LocalVariable("result", choice.Type), choice));
    }

    private static string Emitted(Statement statement)
    {
        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), LocalTiers.Declared);
        Assert.Empty(diagnostics);
        return code;
    }
}