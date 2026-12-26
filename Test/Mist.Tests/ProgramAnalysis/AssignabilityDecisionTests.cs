using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AssignabilityDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionToOrFromARejectedNewtypeNeedsNoFurtherDiagnostic(bool rejected)
    {
        var source = HandBuiltModel.Struct("Source");
        var wrapper = HandBuiltModel.Newtype("Wrapper", source);
        wrapper.SourceRejected = rejected;
        var interner = new TypeInterner();
        var expected = rejected ? null : ProgramAnalysisDiagnostics.CastRequired;

        Assert.Same(expected, Assignability.JudgeSlot(new ValueTarget(null, source, wrapper, null, []), interner));
        Assert.Same(expected, Assignability.JudgeSlot(new ValueTarget(null, wrapper, source, null, []), interner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnonymousTypeRefusesANamesakeMemberType(bool tupleMember)
    {
        var interner = new TypeInterner();
        var alpha = new ClassType("Point", "Alpha", new Scope(null), null, null);
        var beta = new ClassType("Point", "Beta", new Scope(null), null, null);
        var first = interner.GetOrCreateAnonymousType(["P"], [tupleMember ? interner.GetOrCreateTupleType([alpha, alpha]) : alpha]);
        var second = interner.GetOrCreateAnonymousType(["P"], [tupleMember ? interner.GetOrCreateTupleType([beta, alpha]) : beta]);

        var diagnostic = Assignability.Judge(first, second, interner);

        Assert.Same(ProgramAnalysisDiagnostics.NoImplicitConversion, diagnostic);
    }

    [Theory]
    [InlineData("integer", true)]
    [InlineData("optional", true)]
    [InlineData("type-parameter", true)]
    [InlineData("void", false)]
    [InlineData("error", false)]
    public void ABareReturnIsRefusedUnlessTheResultIsVoid(string result, bool refused)
    {
        var input = new HandBuiltModel();
        var type = result switch
        {
            "integer" => input.Type("Int32"),
            "optional" => input.Interner.GetOrCreateUnionType([input.Type("Int32"), input.Type("Void")]),
            "type-parameter" => new TypeParameter("T", 0, new Scope(null), null),
            "void" => input.Type("Void"),
            _ => ErrorType.Instance,
        };

        Assert.Same(refused ? ProgramAnalysisDiagnostics.ReturnNeedsValue : null, Assignability.JudgeBareReturn(type));
    }

    [Theory]
    [InlineData("element", "spread", true)]
    [InlineData("spread", "element", true)]
    [InlineData("spread", "spread", true)]
    [InlineData("other spread", "element", false)]
    [InlineData("other spread", "spread", false)]
    [InlineData("integer", "spread", false)]
    public void ASwapTakesOneElementOfAPackHoweverItsTypeIsWritten(string left, string right, bool admitted)
    {
        var pack = new TypeParameter("Us", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var other = new TypeParameter("Ts", 1, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var types = new Dictionary<string, IMistType>
        {
            ["element"] = pack.ElementAt(0),
            ["spread"] = new SpreadType(pack),
            ["other spread"] = new SpreadType(other),
            ["integer"] = HandBuiltModel.Struct("Number"),
        };

        Assert.Same(admitted ? null : ProgramAnalysisDiagnostics.SwapTypesDiffer, Assignability.JudgeSwap(types[left], types[right]));
    }

    [Fact]
    public void AnAnonymousTypeAcceptsACopyOfItsShapeCreatedWithoutAnInterner()
    {
        var interner = new TypeInterner();
        var point = new ClassType("Point", "Alpha", new Scope(null), null, null);
        var original = interner.GetOrCreateAnonymousType(["P"], [interner.GetOrCreateTupleType([point, point])]);
        var other = new AnonymousType(["P"], [new TupleType([point, point])]);

        var diagnostic = Assignability.Judge(original, other, interner);

        Assert.Null(diagnostic);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAssociatedTypeOnlyAgreesWithTheSameReceiver(bool sameReceiver)
    {
        var scope = new Scope(null);
        var contract = new AbstractType("IProducer", "Probe", scope, null, null);
        var declaration = new TypeSlot("Output", 0, contract.Scope, contract);
        var first = new TypeParameter("T", 0, scope, null);
        var second = sameReceiver ? first : new TypeParameter("T", 0, new Scope(null), null);
        var from = new AssociatedType(first, declaration, contract, []);
        var to = new AssociatedType(second, declaration, contract, []);

        Assert.Equal(sameReceiver ? null : ProgramAnalysisDiagnostics.NoImplicitConversion,
            Assignability.Judge(from, to, new HandBuiltModel().Interner));
    }

    [Theory]
    [InlineData("byte b = 1;", "Int32", "Byte", 1L)]
    [InlineData("sbyte s = -1;", "Int32", "SByte", -1L)]
    [InlineData("short sh = -1;", "Int32", "Int16", -1L)]
    [InlineData("ushort us = 1;", "Int32", "UInt16", 1L)]
    [InlineData("uint u = 1;", "Int32", "UInt32", 1L)]
    [InlineData("ulong ul = 1;", "Int32", "UInt64", 1L)]
    [InlineData("ulong big = 1L;", "Int64", "UInt64", 1L)]
    [InlineData("long l = 1;", "Int32", "Int64", null)]
    [InlineData("double d = 1;", "Int32", "Double", null)]
    [InlineData("float f = 1;", "Int32", "Single", null)]
    [InlineData("decimal m = 1;", "Int32", "Decimal", null)]
    [InlineData("int c = 'a';", "Char", "Int32", null)]
    [InlineData("double fd = 1.5f;", "Single", "Double", null)]
    [InlineData("int | string | bool wider = mixed;", "IntOrString", "IntStringBool", null)]
    [InlineData("int | void o = 5;", "Int32", "Int32?", 5L)]
    [InlineData("int | void o2 = void;", "Void", "Int32?", null)]
    [InlineData("int? o4 = void;", "Void", "Int32?", null)]
    [InlineData("Priority? pq = priority;", "Priority", "Priority?", null)]
    [InlineData("unknown any = box;", "Box<Int32>", "unknown", null)]
    [InlineData("int c1 = opt ?? 0;", "Int32", "Int32", null)]
    [InlineData("int c2 = opt ?? o3 ?? 0;", "Int32", "Int32", null)]
    [InlineData("o3 ??= 1;", "Int32", "Int32", null)]
    [InlineData("o3 ??= 1; int n = o3;", "Int32", "Int32", null)]
    [InlineData("o3 ??= 1; { int n = o3; }", "Int32", "Int32", null)]
    [InlineData("o3 ??= 1; o3 = 5; int n = o3;", "Int32", "Int32", null)]
    [InlineData("byte? ob = 2;", "Int32", "Byte?", 2L)]
    [InlineData("sbyte? os = -2;", "Int32", "SByte?", -2L)]
    [InlineData("ulong? oul = 2L;", "Int64", "UInt64?", 2L)]
    [InlineData("byte | string bs = 2;", "Int32", "ByteOrString", 2L)]
    [InlineData("SmallAdult? osa = 20;", "Int32", "SmallAdult?", 20L)]
    [InlineData("Helpers.TakeOptional(2);", "Int32", "Byte?", 2L)]
    [InlineData("byte? later = void; later = 2;", "Int32", "Byte?", 2L)]
    [InlineData("var bytes = new Bytes(); int ib = bytes[2]; bytes[3] = ib;", "Int32", "Byte", 2L)]
    [InlineData("var keyed = new Keyed<byte>(); string ik = keyed[2];", "Int32", "Byte", 2L)]
    [InlineData("var overloaded = new Overloaded(); string io = overloaded[\"a\"];", "String", "String", null)]
    [InlineData("var differing = new Differing(); string ds = differing[\"a\"]; int di = differing[1]; differing[\"b\"] = ds; differing[2] = di;", "String", "String", null)]
    [InlineData("Animal a = dog;", "Dog", "Animal", null)]
    [InlineData("IBox<int> ib = box;", "Box<Int32>", "IBox<Int32>", null)]
    [InlineData("byte cb = color;", "Color", "Byte", null)]
    [InlineData("int ci = color;", "Color", "Int32", null)]
    [InlineData("long cl = color;", "Color", "Int64", null)]
    [InlineData("Helpers.Take(color);", "Color", "Int32", null)]
    [InlineData("var idv = Helpers.Id(1);", "Int32", "Int32", 1L)]
    [InlineData("Animal up = Helpers.Up(dog);", "Dog", "Animal", null)]
    [InlineData("int df = default;", "Int32", "Int32", null)]
    [InlineData("Box<int> tn = new();", "Box<Int32>", "Box<Int32>", null)]
    [InlineData("Box<int> ini = new Box<int> { Count = 1 };", "Int32", "Int32", 1L)]
    [InlineData("var anon = new { A = 1 }; var anon2 = new { A = 2 }; anon = anon2;", "Anonymous", "Anonymous", null)]
    [InlineData("bool cmp = x > 0;", "Boolean", "Boolean", null)]
    [InlineData("string cat = \"a\" + x;", "String", "String", null)]
    [InlineData("long prod = x * 2L;", "Int64", "Int64", null)]
    [InlineData("double avg = x / 2.0;", "Double", "Double", null)]
    [InlineData("Level declared = priority;", "Priority", "Level", null)]
    [InlineData("Level.Take(priority);", "Priority", "Level", null)]
    [InlineData("Level[] levels = [priority];", "Priority", "Level", null)]
    [InlineData("Level chosen = flag switch { true => priority, false => Priority.High };", "Priority", "Level", null)]
    [InlineData("Priority[] priorities = [priority]; foreach(Level each in priorities) { }", "Priority", "Level", null)]
    [InlineData("(Priority, int) pairOfPriority = (priority, 1); (Level first, int second) = pairOfPriority;", "Priority", "Level", null)]
    [InlineData("long exact = new Tally();", "Tally", "Int64", null)]
    [InlineData("int | string reachedByOne = new Tally();", "Tally", "IntOrString", null)]
    [InlineData("double chosen = (long)new Tally();", "Int64", "Double", null)]
    [InlineData("AdultAge age = 20;", "Int32", "AdultAge", 20L)]
    [InlineData("AdultAge | void maybe = 20;", "Int32", "AdultAge?", 20L)]
    [InlineData("int back = adult;", "AdultAge", "Int32", null)]
    [InlineData("AdultAge fromDrinking = drinking;", "DrinkingAge", "AdultAge", null)]
    [InlineData("var keyed = new Keyed<int>(); int within = keyed.Ne(3);", "Int32", "Ne<Int32>", 3L)]
    [InlineData("var keyed = new Keyed<int>(); int violating = keyed.Ne(18);", "Int32", "Ne<Int32>", 18L)]
    [InlineData("var keyed = new Keyed<byte>(); int narrower = keyed.Ne(2);", "Int32", "SubstitutedByte", 2L)]
    [InlineData("Ne<int> counted = 3;", "Int32", "Ne<Int32>", 3L)]
    [InlineData("Ne<int> counted = 3; Ne<long> wider = counted;", "Ne<Int32>", "Ne<Int64>", null)]
    [InlineData("func<int, int> f2 = y => y + 1;", "Function", "Function", null)]
    [InlineData("func<int, int> mg = Helpers.Twice;", "Function", "Function", null)]
    [InlineData("func<int, int> same = fn;", "Function", "Function", null)]
    [InlineData("Helpers.TakeFn(y => y * 2);", "Function", "Function", null)]
    [InlineData("Helpers.TakeFn(Helpers.Twice);", "Function", "Function", null)]
    [InlineData("Helpers.TakeFn(fn);", "Function", "Function", null)]
    [InlineData("int awaited = Helpers.Async();", "Int32", "Int32", null)]
    [InlineData("Task<int> t = Helpers.Async();", "Task<Int32>", "Task<Int32>", null)]
    [InlineData("(int, int) unnamed = named;", "NamedTuple", "Tuple", null)]
    [InlineData("(int qa, int qb) renamed = named;", "NamedTuple", "RenamedTuple", null)]
    [InlineData("named = pair;", "Tuple", "NamedTuple", null)]
    [InlineData("(long la, long lb) = pair;", "Int32", "Int64", null)]
    [InlineData("var (da, db) = named;", "NamedTuple", "Tuple", null)]
    [InlineData("int[] xs = [1, 2];", "Int32", "Int32", 1L)]
    [InlineData("long[] ls = [1, 2];", "Int32", "Int64", 1L)]
    [InlineData("int[] fromNew = new int[3];", "SizedArray", "Array", null)]
    [InlineData("int[3] sized = new int[3];", "SizedArray", "SizedArray", null)]
    [InlineData("int[] resized = new int[x];", "Array", "Array", null)]
    [InlineData("foreach(int e in arr) { }", "Int32", "Int32", null)]
    [InlineData("foreach(long lw in arr) { }", "Int32", "Int64", null)]
    [InlineData("long rl = flag switch { true => 1, false => 0 };", "Int32", "Int64", 1L)]
    [InlineData("int | string ru = flag switch { true => 1, false => \"a\" };", "Int32", "IntOrString", 1L)]
    [InlineData("unknown rk = flag switch { true => 1, false => \"a\" };", "String", "unknown", null)]
    [InlineData("int z = neverDeclared;", "error", "Int32", null)]
    [InlineData("Nope n = 1;", "Int32", "error", 1L)]
    [InlineData("Helpers.Take(neverDeclared);", "error", "Int32", null)]
    [InlineData("long l = new Counter();", "Counter", "Int64", null)]
    [InlineData("return void; in a void body", "Void", "Void", null)]
    [InlineData("return Log(); in a void body", "Void", "Void", null)]
    [InlineData("return Missing(); in a void body", "error", "Void", null)]
    [InlineData("return 0; at top level", "Int32", "Int32", 0L)]
    [InlineData("return small; at top level", "Byte", "Int32", null)]
    public void AdmittedSlotRemainsSilent(string caseName, string from, string to, long? constant)
    {
        var input = new AssignabilityTypes();
        var diagnostic = Assignability.Judge(input[from], input[to], input.Model.Interner, constant);

        Assert.True(diagnostic is null, $"{caseName}: got {diagnostic?.Number.Value}");
    }
}