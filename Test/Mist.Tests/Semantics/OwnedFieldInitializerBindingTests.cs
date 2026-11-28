using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// The binder makes no copy for an owned field's initializer or default entry: what one names is judged where it is taken
/// (ownership-v3 Requirement 9.1 refuses a move out of a field, 1.10 a static of an owned type), so <c>default</c> binds to
/// itself and never to a call of the type's <c>Clone()</c>.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnedFieldInitializerBindingTests
{
    [Fact]
    public void AnOwnedFieldsDefaultInitializerAndDefaultEntryBindToTheDefaultAndNoClone()
    {
        var f = new BindingFragments();
        var engine = HandBuiltModel.OwnedClass("Engine");
        engine.MethodsList.Add(new Method("Clone", engine, [], default) { DeclaringType = engine, ReturnOwnership = OwnershipKind.Owned, Body = HandBuiltModel.Block() });
        var car = HandBuiltModel.OwnedClass("Car");
        var spare = new Field("Spare", engine, OwnershipKind.Unrestricted, default) { DeclaringType = car, Initializer = Parked() };
        var main = new Field("Main", engine, OwnershipKind.Unrestricted, default) { DeclaringType = car };
        car.FieldsList.AddRange([spare, main]);
        var entry = new DefaultValueEntry("Main", Parked());
        car.DefaultBlock = new DefaultBlock([entry], BindingFragments.At<DefaultBlockDeclarationNode>());
        _ = f.Built.Model.RegisterType(engine);
        _ = f.Built.Model.RegisterType(car);

        MemberBinder.BindAll([engine, car], f.Builder);

        _ = Assert.IsType<DefaultExpression>(spare.Initializer);
        _ = Assert.IsType<DefaultExpression>(entry.Value);
    }

    private static UnresolvedExpression Parked()
    {
        return new UnresolvedExpression(BindingFragments.Expression(BindingFragments.At<DefaultLiteralExpressionPrimaryNode>()));
    }
}