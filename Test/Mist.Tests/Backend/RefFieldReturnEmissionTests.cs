using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RefFieldReturnEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(false, "Box<T>")]
    [InlineData(true, "Outer<K>.Box<T>")]
    public void AGenericClassReturningItsOwnFieldByRefNamesItselfWithItsParameters(bool nested, string self)
    {
        var outer = nested ? Generic("Outer<>", "K", null) : null;
        var box = Generic("Box<>", "T", outer);
        var held = box.TypeParametersList[0];
        var field = new Field("V", held, OwnershipKind.Unrestricted, Public) { DeclaringType = box };
        box.FieldsList.Add(field);
        var slot = new Method("Slot", held, [], Public with { IsRef = true })
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), field), held, isRef: true)),
        };
        box.MethodsList.Add(slot);
        _ = built.Model.RegisterType(box);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(box, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Contains($"TrackClassField<{self}>(this, static ({self} ", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static ClassType Generic(string name, string parameter, ClassType? outer)
    {
        var type = new ClassType(name, "", new Scope(outer?.Scope), outer, null);
        type.TypeParametersList.Add(new TypeParameter(parameter, 0, type.Scope, type));
        return type;
    }
}