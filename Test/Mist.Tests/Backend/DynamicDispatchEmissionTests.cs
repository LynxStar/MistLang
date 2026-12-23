using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DynamicDispatchEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly IMistType held;

    public DynamicDispatchEmissionTests()
    {
        box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        held = slots.Closed(box, UnknownType.Instance);
    }

    [Theory]
    [InlineData(true, "b.Make<int>((System.Func<int>)(() => new int()))")]
    [InlineData(false, "b.Make<int>(() => new int())")]
    public void AHiddenFactoryIsGivenItsDelegateTypeOnlyWhereTheCallIsDispatchedAtRunTime(bool unknown, string expected)
    {
        var made = new TypeParameter("K", 0, new Scope(null), null);
        made.ConstraintsList.Add(new ConstructorConstraint([]));
        var make = new Method("Make", slots.Int, [], default) { DeclaringType = box, Scope = new Scope(null) };
        make.TypeParametersList.Add(made);
        made.DeclaringMethod = make;
        var receiver = HandBuiltRefinements.Local(unknown ? held : slots.Closed(box, slots.Int), "b");

        Assert.Equal(expected, Emit(ValueRouteProbes.Through(receiver, make, [slots.Int], [], [])));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}