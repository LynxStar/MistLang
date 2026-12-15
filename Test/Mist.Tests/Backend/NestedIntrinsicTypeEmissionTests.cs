using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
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
    [InlineData("Span", "System.Span<int>.Enumerator")]
    [InlineData("ReadOnlySpan", "System.ReadOnlySpan<int>.Enumerator")]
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, "MistArrayEnumerator<int> e = new MistArrayEnumerator<int>(xs);")]
    [InlineData(true, false, "MistArrayEnumerator<int>? e = xs?.__MistGetArray\u03bbEnumerator();")]
    [InlineData(true, true, "bool? e = xs?.__MistGetArray\u03bbEnumerator()?.MoveNext();")]
    public void AnArrayEnumeratorLocalPreservesConditionalAccess(bool conditional, bool chained, string expected)
    {
        ArrayEnumeration.Reset();
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var absence = model.Type("Void");
        var array = new ClassType("Array<,>", "Standard", null, null, null);
        var enumerator = new StructType("Enumerator", "Standard", null, array, null);
        var closedArray = new ConstructedType(array, [integer, new UnknownValueType(integer)]);
        var closedEnumerator = new ConstructedType(enumerator, [], closedArray);
        var getEnumerator = new Method("GetEnumerator", closedEnumerator, [], new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = array,
        };
        IMistType receiverType = conditional ? new UnionType([closedArray, absence]) : closedArray;
        IMistType resultType = conditional ? new UnionType([closedEnumerator, absence]) : closedEnumerator;
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("xs", receiverType));
        var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, getEnumerator.Name, resultType, isConditional: conditional)
        {
            BoundReceiverType = closedArray,
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [], resultType, getEnumerator, []);
        if(chained)
        {
            var boolean = model.Type("Boolean");
            var moveNext = new Method("MoveNext", boolean, [], new MemberModifiers { IsIntrinsic = true })
            {
                DeclaringType = enumerator,
            };
            resultType = new UnionType([boolean, absence]);
            var next = new MemberAccessExpression(HandBuiltModel.Node(), call, moveNext.Name, resultType, isConditional: true)
            {
                BoundReceiverType = closedEnumerator,
            };
            call = new InvocationExpression(HandBuiltModel.Node(), next, [], resultType, moveNext, []);
        }

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("e", resultType), call), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
        Assert.True(ArrayEnumeration.Used());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheGeneratedStructHasTheDeclaredShape()
    {
        var writer = new CSharpWriter();
        ArrayEnumeration.Emit(writer);
        var runtime = writer.ToString();

        Assert.Contains("internal struct MistArrayEnumerator<T> : System.Collections.Generic.IEnumerator<T>", runtime, StringComparison.Ordinal);
        Assert.Contains("public bool MoveNext()", runtime, StringComparison.Ordinal);
        Assert.Contains("public T Current", runtime, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheGeneratedFactoryHasAReservedNameAndReturnsAnOptionalEnumerator()
    {
        var writer = new CSharpWriter();
        ArrayEnumeration.Emit(writer);
        var runtime = writer.ToString();

        Assert.Contains("internal static class __MistArray\u03bbEnumeratorExtensions", runtime, StringComparison.Ordinal);
        Assert.Contains("internal static MistArrayEnumerator<T>? __MistGetArray\u03bbEnumerator<T>(this T[] array)", runtime, StringComparison.Ordinal);
    }
}