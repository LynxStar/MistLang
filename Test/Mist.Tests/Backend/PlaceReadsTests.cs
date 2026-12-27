using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PlaceReadsTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType node = HandBuiltModel.Class("Node");
    private readonly ClassType owner = HandBuiltModel.Class("Owner");
    private readonly Field count;
    private readonly Field held;
    private readonly Field nodes;

    public PlaceReadsTests()
    {
        count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = node };
        held = new Field("Held", node, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        nodes = new Field("Nodes", SizedSequenceTypes.ArrayOf(node, null), OwnershipKind.Unrestricted, default) { DeclaringType = owner };
    }

    [Theory]
    [InlineData("field of this", 0)]
    [InlineData("field of a field that holds an object", 1)]
    [InlineData("field of a readonly field that holds an object", 0)]
    [InlineData("field of a field that holds a struct", 0)]
    [InlineData("field of an object a struct in a field holds", 2)]
    [InlineData("field of an element", 2)]
    [InlineData("element of a field", 1)]
    public void OnlyStorageThatDecidesWhichPlaceIsMeantIsRead(string shape, int expected)
    {
        var pair = HandBuiltModel.Struct("Pair");
        var paired = new Field("Paired", pair, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        var left = new Field("Left", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = pair };
        var inner = new Field("Inner", node, OwnershipKind.Unrestricted, default) { DeclaringType = pair };
        var kept = new Field("Kept", node, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        Expression place = shape switch
        {
            "field of this" => Ref(held),
            "field of a field that holds an object" => On(Ref(held), count),
            "field of a readonly field that holds an object" => On(Ref(kept), count),
            "field of a field that holds a struct" => On(Ref(paired), left),
            "field of an object a struct in a field holds" => On(On(Ref(paired), inner), count),
            "field of an element" => On(Element(), count),
            _ => Element(),
        };

        Assert.Equal(expected, PlaceReads.Before(place).Count());
    }

    [Theory]
    [InlineData("nothing", false)]
    [InlineData("a store", true)]
    [InlineData("a store to another field", false)]
    [InlineData("a store a called method makes", true)]
    [InlineData("a store two calls away", true)]
    [InlineData("a store a slot may reach", true)]
    [InlineData("a store a function value may reach", true)]
    [InlineData("a store to an element", true)]
    [InlineData("a store to a reference parameter of the type", true)]
    [InlineData("a store to a value parameter of the type", false)]
    [InlineData("a constructor's store to the object it makes", false)]
    [InlineData("a constructor's store to another object", true)]
    public void AReadChangesOnlyWhereCodeTheValueRunsStoresToIt(string code, bool expected)
    {
        var made = Made(node);
        var other = new Parameter("other", owner);
        var given = new Parameter("given", node, code.Contains("reference") ? new ParameterModifier(false, true, default, ByRefDirection.Ref) : default);
        var store = code switch
        {
            "nothing" => HandBuiltModel.Literal(f.Int32, 1L),
            "a store to another field" => Store(count, HandBuiltModel.Literal(f.Int32, 1L)),
            "a store to an element" => new AssignmentExpression(HandBuiltModel.Node(), Element(), made, node),
            "a constructor's store to another object" => new AssignmentExpression(HandBuiltModel.Node(), On(Ref(other), held), made, node),
            _ when code.EndsWith("parameter of the type") => new AssignmentExpression(HandBuiltModel.Node(), Ref(given), made, node),
            _ => (Expression)Store(held, made),
        };
        var stores = Method("Stores", store, given);
        var relays = Method("Relays", f.Call(stores, Ref(f.Local("n", node))));
        var contract = new AbstractType("IStores", "", null, null, null);
        var slot = new Method("Stores", f.Void, [given], default) { DeclaringType = contract };
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], store, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void));
        var keeps = Method("Keeps", lambda);
        var constructor = new Constructor("Owner", owner, [other], default) { DeclaringType = owner, Body = HandBuiltModel.Block(Run(store)) };
        owner.MethodsList.AddRange([stores, relays, keeps]);
        f.AddSourceTypes(owner);
        var value = code switch
        {
            "nothing" or "a store" or "a store to another field" or "a store to an element" => store,
            "a store two calls away" => f.Call(relays),
            "a store a slot may reach" => f.Call(slot, Ref(f.Local("n", node))),
            "a store a function value may reach" => new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("run", lambda.Type)), [], f.Void, null, []),
            _ when code.StartsWith("a constructor") => new NewExpression(HandBuiltModel.Node(), owner, [Ref(f.Local("o", owner))], constructor, [], [owner]),
            _ => f.Call(stores, Ref(f.Local("n", node))),
        };
        using var graphs = EmissionFlow.Enter(new FlowGraphs(f.Model.Model));

        Assert.Equal(expected, PlaceReads.MayChange([.. PlaceReads.Before(On(Element(), count)), Ref(held)], value));
    }

    private IndexExpression Element()
    {
        return new IndexExpression(HandBuiltModel.Node(), Ref(nodes), HandBuiltModel.Literal(f.Int32, 0L), node);
    }

    private Method Method(string name, Expression runs, params Parameter[] parameters)
    {
        return new Method(name, f.Void, [.. parameters], default) { DeclaringType = owner, Body = HandBuiltModel.Block(Run(runs)) };
    }

    private static MemberAccessExpression On(Expression holder, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, field.Type, member: new FieldResult(field, holder.Type, []));
    }
}