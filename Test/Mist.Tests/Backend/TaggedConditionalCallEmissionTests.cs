using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A union of several present members and void is a tagged carrier, not a C# nullable, so <c>?.</c> on one asks the
/// tag, calls on the union without void, and answers void itself where the result is such a carrier too.
/// </summary>
[Trait("Tier", "2")]
public sealed class TaggedConditionalCallEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AValueCall_AsksTheTagAndCallsOnTheNarrowedCarrier()
    {
        Assert.Equal("(value is { IsVoid: false } __e1 ? __e1.WithoutVoid().Read() : default(string?))",
            BodyEmitter.Render(Call(model.Type("String")), Clean()));
    }

    [Fact]
    public void AStatementCall_AsksTheTagAndCallsOnTheNarrowedCarrier()
    {
        var writer = new CSharpWriter();

        BodyEmitter.EmitStatement(new ExpressionStatement(Call(model.Type("String"))), writer, Clean());

        Assert.Equal("if (value is { IsVoid: false } __e1) { __e1.WithoutVoid().Read(); }", string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public void ACallWhoseResultIsATaggedCarrier_AnswersAbsenceAsItsVoidEntry()
    {
        Assert.Equal("(value is { IsVoid: false } __e1 ? __e1.WithoutVoid().Read() : (Union_Int32_String_Void)Standard.Void.Instance)",
            BodyEmitter.Render(Call(Present()), Clean()));
    }

    private static DiagnosticBag Clean()
    {
        BodyEmitter.ResetTemporaries();
        return new DiagnosticBag();
    }

    private UnionType Present()
    {
        return new UnionType([model.Type("Int32"), model.Type("String")]);
    }

    private InvocationExpression Call(IMistType returned)
    {
        var node = HandBuiltModel.Node();
        var unit = model.Type("Void");
        var receiver = new LocalReferenceExpression(node, new LocalVariable("value",
            model.Interner.GetOrCreateUnionType([model.Type("Int32"), model.Type("String"), unit])));
        var method = new Method("Read", returned, [], new MemberModifiers()) { DeclaringType = HandBuiltModel.Class("Reader") };
        var result = model.Interner.GetOrCreateUnionType([returned, unit]);
        var access = new MemberAccessExpression(node, receiver, method.Name, result, isConditional: true) { BoundReceiverType = Present() };
        return new InvocationExpression(node, access, [], result, method, null);
    }
}