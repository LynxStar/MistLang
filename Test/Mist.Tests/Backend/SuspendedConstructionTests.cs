using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SuspendedConstructionTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType pair = HandBuiltModel.Struct("Pair");

    public SuspendedConstructionTests()
    {
        pair.Modifiers = new MemberModifiers { IsRef = true };
        pair.FieldsList.Add(new Field("A", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = pair });
        pair.FieldsList.Add(new Field("B", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = pair });
    }

    [Theory]
    [InlineData("A awaits", true, 1)]
    [InlineData("A awaits", false, 0)]
    [InlineData("B, A awaits", true, 1)]
    [InlineData("A awaits, B", true, 0)]
    [InlineData("A awaits, B awaits", true, 1)]
    [InlineData("A, B, P awaits", true, 1)]
    [InlineData("A awaits ahead", true, 0)]
    [InlineData("A", true, 0)]
    public void AnEntryThatAwaitsLosesARefStructUnlessLaterEntriesAssignEveryField(string entries, bool isRef, int expected)
    {
        pair.Modifiers = new MemberModifiers { IsRef = isRef };

        var found = Emit(new NewExpression(HandBuiltModel.Node(37), pair, [], null, [.. entries.Split(", ").Select(Entry)], []));

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Equal(BackendDiagnostics.StackValueAcrossAwait.Number, diagnostic.Number));
        Assert.All(found, diagnostic => Assert.Contains("keep this 'Pair' across an await: an entry of its initializer awaits", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAwaitThatRunsAheadOfTheConstructionLosesOnlyItsRefStructArguments(bool isRef)
    {
        var argument = f.Local("s", isRef ? f.Lease : f.Int32);
        var constructor = new Constructor("Pair", pair, [new Parameter("s", argument.Type)], default) { DeclaringType = pair };
        var creation = new NewExpression(HandBuiltModel.Node(), pair,
            [new LocalReferenceExpression(HandBuiltModel.Node(37), argument)], constructor, [Entry("A awaits ahead")], [argument.Type]);

        var found = Emit(creation);

        Assert.Equal(isRef ? 1 : 0, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 's' across an await: it is evaluated before the await", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private ObjectInitializerAssignment Entry(string entry)
    {
        var name = entry[..1];
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        var pick = new Method("Pick", f.Int32, [new Parameter("u", unit)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression value = entry[1..] switch
        {
            " awaits" => Drop(f.Local("pending", f.ValueTaskOf(f.Int32))),
            " awaits ahead" => f.Call(pick, Drop(f.Local("pending", f.ValueTaskOf(unit)))),
            _ => HandBuiltModel.Literal(f.Int32, 1L),
        };
        LookupResult member = pair.FieldsList.Find(field => field.Name == name) is { } field
            ? new FieldResult(field, pair, [])
            : new PropertyResult(new Property(name, f.Int32, default) { DeclaringType = pair, Setter = new PropertyAccessor { IsAuto = true } }, pair, []);
        return new ObjectInitializerAssignment(HandBuiltModel.Node(), name, value, f.Int32, member: member);
    }

    private static IReadOnlyList<Diagnostic> Emit(NewExpression creation)
    {
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(creation, "var made = ", new CSharpWriter(), diagnostics);
        return diagnostics.ToImmutableArray();
    }
}