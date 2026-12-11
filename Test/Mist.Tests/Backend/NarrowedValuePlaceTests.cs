using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A narrowed optional of a struct is the receiver of its member in place, so a write through it is kept, and in a
/// statement that awaits it stays the read of its value, since C# keeps no reference across an await.
/// </summary>
[Trait("Tier", "2")]
public sealed class NarrowedValuePlaceTests
{
    private const string InPlace = "System.Runtime.CompilerServices.Unsafe.AsRef(in System.Nullable.GetValueRefOrDefaultRef(ref s))";

    private readonly HandBuiltModel built = new();
    private readonly StructType point = HandBuiltModel.Struct("Point");
    private readonly LocalVariable local;

    public NarrowedValuePlaceTests()
    {
        local = new LocalVariable("s", built.Interner.GetOrCreateUnionType([point, built.Type("Void")]));
    }

    [Fact]
    public void AMemberOfANarrowedStructOptionalIsReachedInPlace()
    {
        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Equal($"{InPlace}.Set(5);", Emit(Set(HandBuiltModel.Literal(built.Type("Int32"), 5))));
    }

    [Fact]
    public void AMemberOfANarrowedStructOptionalInAStatementThatAwaitsIsReachedThroughItsValue()
    {
        var read = new Method("Read", built.Type("Int32"), [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], read.ReturnType, read, []);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Equal("s.Value.Set(await Read());", Emit(Set(awaited)));
    }

    private ExpressionStatement Set(Expression argument)
    {
        var set = new Method("Set", built.Type("Void"), [new Parameter("v", built.Type("Int32"))], new MemberModifiers());
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), local, point);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Set", built.Type("Void"));
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), access, [argument], built.Type("Void"), set, []));
    }

    private static string Emit(Statement statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}