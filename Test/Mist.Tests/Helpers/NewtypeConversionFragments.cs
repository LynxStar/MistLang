using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Helpers;

internal sealed class NewtypeConversionFragments
{
    private readonly Dictionary<string, IMistType> types = new(StringComparer.Ordinal);

    public NewtypeConversionFragments()
    {
        types.Add("unknown", UnknownType.Instance);
        types.Add("int", Built.Type("Int32"));
        types.Add("long", Built.Type("Int64"));
        var point = Add(Struct("Point"));
        var money = Add(Readonly("Money"));
        Entity = Add(CloneFragments.Class("Entity"));
        var position = Copy(Struct("Position"), point, point);
        _ = Copy(Struct("Coord"), point, point);
        _ = Copy(Class("Cash"), money, money);
        _ = Copy(Class("Actor"), Entity, Entity, derived: true);
        _ = Conversion(Add(Class("Reading")), types["Reading"], point);
        _ = Conversion(Add(Class("Gauge")), types["Gauge"], position);

        var pair = Add(Struct("Pair<,>"));
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        var original = Close("Pair<int,string>", pair, types["int"], Built.Type("String"));
        _ = Close("Pair<string,int>", pair, Built.Type("String"), types["int"]);
        _ = Copy(Struct("IntPair"), pair, original);
        var swapped = Struct("Swapped<,>");
        var x = DeclarationFragments.Parameter(swapped, swapped.Scope, "X");
        var y = DeclarationFragments.Parameter(swapped, swapped.Scope, "Y");
        _ = Copy(swapped, pair, Interner.GetOrCreateConstructedType(pair, [y, x]));
        _ = Close("Swapped<int,string>", swapped, types["int"], Built.Type("String"));

        var held = Add(Readonly("Held<>"));
        _ = DeclarationFragments.Parameter(held, held.Scope, "T");
        var heldInt = Close("Held<int>", held, types["int"]);
        _ = Close("Held<string>", held, Built.Type("String"));
        var kept = Class("Kept<>");
        var k = DeclarationFragments.Parameter(kept, kept.Scope, "K");
        _ = Copy(kept, held, Interner.GetOrCreateConstructedType(held, [k]));
        var keptInt = Close("Kept<int>", kept, types["int"]);
        _ = Close("Kept<string>", kept, Built.Type("String"));
        var wrapper = Add(Class("Wrapper"));
        _ = Conversion(wrapper, heldInt, wrapper);

        Crate = Add(CloneFragments.Class("Crate<>"));
        var t = DeclarationFragments.Parameter(Crate, Crate.Scope, "T");
        Crated = CloneFragments.Class("Crated<>");
        var c = DeclarationFragments.Parameter(Crated, Crated.Scope, "C");
        _ = Copy(Crated, Crate, Interner.GetOrCreateConstructedType(Crate, [c]), derived: true);
        Crate.FieldsList.Add(new Field("Item", t, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = Crate });
        Crated.FieldsList.Add(new Field("Item", c, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = Crated });
        _ = Close("Crate<Entity>", Crate, Entity);
        _ = Close("Crated<Entity>", Crated, Entity);

        var node = Readonly("Node<>");
        _ = DeclarationFragments.Parameter(node, node.Scope, "T");
        var nodeInt = Close("Node<int>", node, types["int"]);
        var chain = Readonly("Chain<>");
        var chainT = DeclarationFragments.Parameter(chain, chain.Scope, "T");
        var chainOpen = Interner.GetOrCreateConstructedType(node, [chainT]);
        chain.CloneSource = node;
        chain.CloneSourceType = chainOpen;
        chain.UnheldCopy = new UnheldCopy("Next", Optional(Interner.GetOrCreateConstructedType(chain, [chainT])), Optional(chainOpen));
        _ = Close("Chain<int>", chain, types["int"]);
        var intChain = Add(Readonly("IntChain"));
        intChain.CloneSource = node;
        intChain.CloneSourceType = nodeInt;
        intChain.UnheldCopy = new UnheldCopy("Next", Optional(intChain), Optional(nodeInt));

        var tagged = Struct("Tagged<,>");
        var packed = Struct("Packed<,>");
        var packDomain = Class("TypeArray");
        Pack(tagged, packDomain);
        Pack(packed, packDomain);
        packed.CloneSource = tagged;
        var forwardedPack = Interner.LiftPack(packDomain, new TypePackValue([new SpreadType(packed.TypeParametersList[1])]));
        packed.CloneSourceType = Interner.GetOrCreateConstructedType(tagged, [packed.TypeParametersList[0], forwardedPack]);
        var stringPack = Interner.LiftPack(packDomain, new TypePackValue([Built.Type("String")]));
        _ = Close("Tagged<int,string>", tagged, types["int"], stringPack);
        _ = Close("Packed<int,string>", packed, types["int"], stringPack);

        types.Add("(Kept<int>,int)", Interner.GetOrCreateTupleType([keptInt, types["int"]]));
        types.Add("(Held<int>,int)", Interner.GetOrCreateTupleType([heldInt, types["int"]]));
        types.Add("Position?", Optional(position));
        types.Add("Point?", Optional(point));
        types.Add("Held<int>?", Optional(heldInt));
        types.Add("Point|Entity", Interner.GetOrCreateUnionType([point, Entity]));
        types.Add("Kept<int>|Entity", Interner.GetOrCreateUnionType([keptInt, Entity]));
        types.Add("Held<int>|Entity", Interner.GetOrCreateUnionType([heldInt, Entity]));
    }

    public HandBuiltModel Built { get; } = new();

    public TypeInterner Interner => Built.Interner;

    public ClassType Entity { get; }

    public ClassType Crate { get; }

    public ClassType Crated { get; }

    public IMistType this[string name] => types[name];

    public static ConversionFunction CopyInto(IMistType target, IMistType source)
    {
        var definition = target is ConstructedType built ? (ConcreteType)built.Definition : (ConcreteType)target;
        return new ConversionFunction(definition.CastOperatorsList[1], source, target) { Closing = TypeSubstitution.ForReceiver(target as ConstructedType) };
    }

    public ConversionFunction DerivedCopy(IMistType from, IMistType to)
    {
        var fromConstruction = (ConstructedType)from;
        var toConstruction = (ConstructedType)to;
        var enters = ReferenceEquals(toConstruction.Definition, Crated);
        var closing = TypeSubstitution.ForReceiver(enters ? toConstruction : fromConstruction);
        return new ConversionFunction(Crated.CastOperatorsList[enters ? 1 : 0], from, to) { Closing = closing };
    }

    private T Add<T>(T type) where T : ConcreteType
    {
        types.Add(type.Name, type);
        return type;
    }

    private T Copy<T>(T clone, ConcreteType root, IMistType source, bool derived = false) where T : ConcreteType
    {
        return Add(NewtypeFragments.Copy(clone, root, source, Interner, derived));
    }

    private ConstructedType Close(string name, ConcreteType definition, params IMistType[] arguments)
    {
        var instance = Interner.GetOrCreateConstructedType(definition, arguments);
        types.Add(name, instance);
        return instance;
    }

    private IMistType Optional(IMistType type)
    {
        return Interner.GetOrCreateUnionType([type, Built.Type("Void")]);
    }

    private static ClassType Readonly(string name)
    {
        var type = Class(name);
        type.Modifiers = DeclarationFragments.Public with { IsReadonly = true };
        return type;
    }

    private static void Pack(ConcreteType owner, MistType domain)
    {
        _ = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var rest = DeclarationFragments.Parameter(owner, owner.Scope, "TRest");
        rest.PackKind = TypePackKind.Unbracketed;
        rest.Domain = domain;
    }
}