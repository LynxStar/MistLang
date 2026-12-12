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

public sealed class NestedIntrinsicTypeEmissionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Span", "global::System.Span<int>.Enumerator")]
    [InlineData("ReadOnlySpan", "global::System.ReadOnlySpan<int>.Enumerator")]
    public void AnIntrinsicEnumeratorIsSpelledThroughItsInstantiation(string name, string expected)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var span = new StructType($"{name}<,>", "Standard", null, null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
        var enumerator = new StructType("Enumerator", "Standard", null, span, null);
        var closedSpan = new ConstructedType(span, [integer, new UnknownValueType(integer)]);
        var closedEnumerator = new ConstructedType(enumerator, [], closedSpan);

        Assert.Equal(expected, TypeNameEmitter.Emit(closedEnumerator));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnArrayEnumeratorLocalIsTheBackendsStruct()
    {
        ArrayEnumeration.Reset();
        var integer = new HandBuiltModel().Type("Int32");
        var array = new ClassType("Array<,>", "Standard", null, null, null);
        var enumerator = new StructType("Enumerator", "Standard", null, array, null);
        var closedArray = new ConstructedType(array, [integer, new UnknownValueType(integer)]);
        var closedEnumerator = new ConstructedType(enumerator, [], closedArray);
        var getEnumerator = new Method("GetEnumerator", closedEnumerator, [], new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = array,
        };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("xs", closedArray));
        var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, getEnumerator.Name, closedEnumerator);
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [], closedEnumerator, getEnumerator, []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("e", closedEnumerator), call), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistArrayEnumerator<int> e = new MistArrayEnumerator<int>(xs);", writer.ToString(), StringComparison.Ordinal);
        Assert.True(ArrayEnumeration.Used());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheGeneratedStructHasTheDeclaredShape()
    {
        var writer = new CSharpWriter();
        ArrayEnumeration.Emit(writer);
        var runtime = writer.ToString();

        Assert.Contains("internal struct MistArrayEnumerator<T> : global::System.Collections.Generic.IEnumerator<T>", runtime, StringComparison.Ordinal);
        Assert.Contains("public bool MoveNext()", runtime, StringComparison.Ordinal);
        Assert.Contains("public T Current", runtime, StringComparison.Ordinal);
    }
}