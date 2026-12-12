using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Construction;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ClrCatchEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InvocationAndCompletionShareOneCatchWithPreparedArgumentsOutside(bool task, bool unit)
    {
        var shapes = new ResultModel();
        var success = unit ? shapes.Void : shapes.Integer;
        var returned = task ? shapes.Built.Interner.GetOrCreateConstructedType(shapes.Built.Type("Task<>"), [success]) : success;
        var function = new FunctionType([shapes.Text], returned);
        var result = shapes.Result(success, shapes.Text);
        var type = task ? shapes.Built.Interner.GetOrCreateConstructedType(shapes.Built.Type("Task<>"), [result]) : result;
        var method = ClrCatchBindingTests.Catch(shapes);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [Call("PrepareCallable", function), Call("PrepareArgument", shapes.Text)], type, method, [function, shapes.Text])
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(result, success, shapes.Text), task),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(call, writer, diagnostics);
        var text = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(1, text.Split("catch (global::System.Exception ").Length - 1);
        Assert.Equal(1, text.Split("PrepareCallable(").Length - 1);
        Assert.Equal(1, text.Split("PrepareArgument(").Length - 1);
        Assert.True(text.IndexOf("catch (", StringComparison.Ordinal) < text.IndexOf("PrepareCallable(", StringComparison.Ordinal));
        Assert.True(text.IndexOf("PrepareCallable(", StringComparison.Ordinal) < text.IndexOf("PrepareArgument(", StringComparison.Ordinal));
        Assert.Contains(".Failure(__", text);
        Assert.DoesNotContain("new global::System.Exception", text);
        Assert.Equal(task, text.Contains("await ", StringComparison.Ordinal));
        Assert.Equal(unit, text.Contains(".Success(global::Standard.Void.Instance)", StringComparison.Ordinal));
        if(task)
        {
            Assert.True(text.IndexOf("try", StringComparison.Ordinal) < text.IndexOf("await ", StringComparison.Ordinal));
            Assert.True(text.IndexOf("await ", StringComparison.Ordinal) < text.IndexOf("catch (", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public void AwaitsProjectedResultlessTaskInsideTheCatch(string name)
    {
        var shapes = new ResultModel();
        var interner = shapes.Built.Interner;
        var projected = new TypeAlias(name, "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = interner.GetOrCreateConstructedType(shapes.Built.Type($"{name}<>"), [shapes.Void]),
        };
        var operation = new FunctionType([], projected);
        var result = shapes.Result(shapes.Void, shapes.Text);
        var type = interner.GetOrCreateConstructedType(shapes.Built.Type("Task<>"), [result]);
        var method = ClrCatchBindingTests.Catch(shapes);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [Call("CompleteLater", operation)], type, method, [operation])
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(result, shapes.Void, shapes.Text), Awaits: true),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(call, writer, diagnostics);

        var text = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("async ", text);
        Assert.Matches(@"try\s*\{\s*await __\w+\(\);\s*return [^\r\n]+\.Success\(global::Standard\.Void\.Instance\);\s*\}\s*catch \(global::System\.Exception ", text);
    }

    [Fact]
    public void CatchWithoutBoundAdapterReportsAnUnsupportedExpression()
    {
        var shapes = new ResultModel();
        var operation = new FunctionType([], shapes.Integer);
        var method = ClrCatchBindingTests.Catch(shapes);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [Call("Compute", operation)], shapes.Result(shapes.Integer, shapes.Text), method, [operation]);
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(call, new CSharpWriter(), diagnostics);

        Assert.Equal(BackendDiagnostics.UnsupportedExpression.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    public void ExpandedSpreadPreparesItsEffectfulTupleOnce()
    {
        var shapes = new ResultModel();
        var tuple = new TupleType([shapes.Text, shapes.Text]);
        var source = Call("ReadPack", tuple);
        var function = new FunctionType([shapes.Text, shapes.Text], shapes.Integer);
        var method = ClrCatchBindingTests.Catch(shapes);
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [Call("PrepareCallable", function), new MemberAccessExpression(Node(), source, "Item1", shapes.Text),
                new MemberAccessExpression(Node(), source, "Item2", shapes.Text)],
            result, method, null)
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(result, shapes.Integer, shapes.Text), Awaits: false),
        };
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(call, writer, new DiagnosticBag());
        Assert.Equal(1, writer.ToString().Split("ReadPack(").Length - 1);
        Assert.Contains(".Item2.Item1,", writer.ToString());
        Assert.Contains(".Item2.Item2)", writer.ToString());
    }

    [Fact]
    public void RawTaskInvocationHasNoInterception()
    {
        var shapes = new ResultModel();
        var task = shapes.Built.Interner.GetOrCreateConstructedType(shapes.Built.Type("Task<>"), [shapes.Integer]);
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(Call("RawTask", task), writer, new DiagnosticBag());
        Assert.Equal("RawTask()", writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TakenAsAValueTheBoundaryStillWrapsItsCallInOneCatch(bool task)
    {
        var shapes = new ResultModel();
        IMistType taskOf(IMistType payload)
        {
            return shapes.Built.Interner.GetOrCreateConstructedType(shapes.Built.Type("Task<>"), [payload]);
        }

        var operation = new FunctionType([], task ? taskOf(shapes.Integer) : shapes.Integer);
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var delegateType = new FunctionType([operation], task ? taskOf(result) : result);
        var reference = new FunctionReferenceExpression(Node(), null, ClrCatchBindingTests.Catch(shapes), delegateType)
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(result, shapes.Integer, shapes.Text), task),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(reference, writer, diagnostics);
        var text = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.DoesNotContain("not an invocation the backend respells", text);
        Assert.Equal(1, text.Split("catch (global::System.Exception ").Length - 1);
        Assert.Contains(".Failure(__", text);
        Assert.Equal(task, text.Contains("await ", StringComparison.Ordinal));
        Assert.Equal(task, text.Contains(")(async (", StringComparison.Ordinal));
    }

    [Fact]
    public void CatchTakenAsAValueWithoutBoundAdapterReportsAnUnsupportedExpression()
    {
        var shapes = new ResultModel();
        var operation = new FunctionType([], shapes.Integer);
        var delegateType = new FunctionType([operation], shapes.Result(shapes.Integer, shapes.Text));
        var reference = new FunctionReferenceExpression(Node(), null, ClrCatchBindingTests.Catch(shapes), delegateType);
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(reference, new CSharpWriter(), diagnostics);

        Assert.Equal(BackendDiagnostics.UnsupportedExpression.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    private static InvocationExpression Call(string name, IMistType type)
    {
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), new Method(name, type, [], new MemberModifiers { IsStatic = true })), [], type, null, null);
    }
}