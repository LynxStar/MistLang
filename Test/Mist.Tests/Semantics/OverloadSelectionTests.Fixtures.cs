using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed partial class OverloadSelectionTests
{
    private static CallFragments StandardOverloads()
    {
        var f = new CallFragments();
        var printer = f.Class("Printer");
        _ = Constructor(printer);
        _ = Constructor(printer, f.Int);
        foreach(var type in new[] { f.Int, f.Type("Boolean"), f.Type("Double"), f.String })
        {
            _ = Method(printer, "Format", f.String, false, type);
        }

        var sizer = f.Class("Sizer");
        _ = Method(sizer, "Of", f.Int, true, f.Int);
        _ = Method(sizer, "Of", f.Int, true, f.Int, f.Int);
        _ = Method(sizer, "Of", f.Int, true, f.Int, f.Int, f.Int);
        var plainDeclaration = ParsedSyntax.Parse("public class Plain { }", MistParser.WithPositions.ParseTypeDeclaration);
        var plain = new ClassType("Plain", "Probe", new Scope(null), null, plainDeclaration) { Modifiers = DeclarationFragments.Public };
        f.Fragment.Register(plain);
        _ = Method(plain, "Once", f.Int, true, f.Int);

        f.Local("p", printer);
        f.Local("i", f.Int);
        f.Local("b", f.Type("Boolean"));
        f.Local("d", f.Type("Double"));
        f.Local("s", f.String);
        return f;
    }

    private static CallFragments Mixer()
    {
        var f = StandardOverloads();
        var owner = f.Class("Mixer");
        _ = Method(owner, "Take", f.Int, true, f.Int, f.Int);
        _ = Method(owner, "Take", f.Int, true, f.Type("Double"), f.Type("Double"));
        return f;
    }

    private static CallFragments ConstructedOverloads()
    {
        var f = new CallFragments();
        var hold = new AbstractType("IHold<>", "Probe", new Scope(null), null, null);
        _ = Parameter(hold, "T");
        var box = f.Class("Box<>");
        box.BaseAbstractTypes.Add(new ConstructedType(hold, [Parameter(box, "T")]));
        var boxOfInt = new ConstructedType(box, [f.Int]);
        f.Local("box", boxOfInt);
        f.Local("intBox", f.Class("IntBox", boxOfInt));

        var holdOfInt = new ConstructedType(hold, [f.Int]);
        var held = f.Class("Held");
        _ = Method(held, "Take", f.Int, true, f.String);
        _ = Method(held, "Take", f.Int, true, holdOfInt);

        var anything = f.Class("HeldOrAnything");
        _ = Method(anything, "Take", f.Int, true, UnknownType.Instance);
        _ = Method(anything, "Take", f.Int, true, holdOfInt);

        var text = f.Class("HeldText");
        _ = Method(text, "Take", f.Int, true, f.Type("Boolean"));
        _ = Method(text, "Take", f.Int, true, new ConstructedType(hold, [f.String]));
        return f;
    }

    private static CallFragments NumericOverloads()
    {
        var f = StandardOverloads();
        var unsigned = f.Type("UInt32");
        var shortType = f.Type("Int16");
        var byteType = f.Type("Byte");
        var longType = f.Type("Int64");
        var sbyteType = f.Type("SByte");
        var ushortType = f.Type("UInt16");
        foreach(var type in new[] { sbyteType, ushortType, f.Type("UInt64") })
        {
            f.Fragment.Register(type);
        }

        f.Local("small", byteType);
        f.Local("mid", ushortType);
        add("Signs", unsigned, shortType);
        add("WideSigns", f.Type("UInt64"), longType);
        add("ConstantSigns", byteType, sbyteType);
        add("Fit", f.String, longType, byteType);
        add("Unfit", f.String, byteType);
        add("OptionalFit", f.String, f.Optional(byteType));
        add("WideOptionalFit", f.Optional(longType), f.Optional(byteType));
        return f;

        void add(string name, params IMistType[] parameters)
        {
            var owner = f.Class(name);
            foreach(var parameter in parameters)
            {
                _ = Method(owner, "Take", f.Int, true, parameter);
            }
        }
    }

    private static void AddUnreachable(CallFragments f)
    {
        var owner = f.Class("Unreachable");
        _ = Method(owner, "Take", f.Int, true, f.String);
        _ = Method(owner, "Take", f.Int, true, f.Type("Boolean"));
    }

    private static CallFragments GroupOverloads()
    {
        var f = new CallFragments();
        var combiner = f.Class("Combiner");
        _ = Method(combiner, "Add", f.Int, true, f.Int, f.Int);
        _ = Method(combiner, "Join", f.Int, true, f.Int, f.String);
        _ = Method(combiner, "Apply", f.Int, true, f.Type("Boolean"));
        _ = Method(combiner, "Apply", f.Int, true, new FunctionType([f.Int, f.Int], f.Int));
        return f;
    }

    private static CallFragments ConversionOverloads(bool isImplicit)
    {
        var f = new CallFragments();
        var source = f.Class("Source");
        var wanted = f.Class("Wanted");
        _ = HandBuiltModel.Conversion(source, source, wanted, isImplicit);
        var sink = f.Class("Sink");
        _ = Method(sink, "Take", f.Int, true, wanted);
        _ = Method(sink, "Take", f.Int, true, f.Type("Boolean"));
        f.Local("src", source);
        return f;
    }

    private static CallFragments ClosedOverloads()
    {
        var f = new CallFragments();
        var i = f.Int;

        TypeParameter declare(string name, out ClassType owner, string? local = null)
        {
            owner = f.Class(name + "<>");
            if(local is not null)
            {
                f.Local(local, new ConstructedType(owner, [i]));
            }

            return Parameter(owner, "K");
        }

        var key = declare("Keyed", out var keyed, "keyed");
        _ = Method(keyed, "Get", f.String, false, key);
        _ = Method(keyed, "Get", f.String, false, i);
        _ = Indexer(keyed, key, f.String);
        _ = Indexer(keyed, i, f.String);
        f.Local("inherited", f.Class("IntKeyed", new ConstructedType(keyed, [i])));

        var utilParam = declare("Util", out var util);
        _ = Method(util, "Get", f.String, true, utilParam);
        _ = Method(util, "Get", f.String, true, i);
        var boxParam = declare("Box", out var box);
        _ = Constructor(box, boxParam);
        _ = Constructor(box, i);

        AddNestedOverloads(f);
        AddGenericMethodOverloads(f);

        var partlyParam = declare("Partly", out var partly, "partly");
        _ = Method(partly, "Take", f.String, false, partlyParam, partlyParam);
        _ = Method(partly, "Take", f.String, false, partlyParam, i);
        var crossedParam = declare("Crossed", out var crossed, "crossed");
        _ = Method(crossed, "Take", f.String, false, crossedParam, i);
        _ = Method(crossed, "Take", f.String, false, i, crossedParam);
        var liftedParam = declare("Lifted", out var lifted, "lifted");
        _ = Method(lifted, "Take", f.String, false, f.Optional(liftedParam));
        _ = Method(lifted, "Take", f.String, false, f.Optional(i));
        f.Local("maybe", f.Optional(i));
        var orderedParam = declare("Ordered", out var ordered, "ordered");
        _ = Generic(ordered, "Get", false, ["T"], _ => f.String, p => [i, p[0]]);
        _ = Method(ordered, "Get", f.String, false, orderedParam, i);

        var pair = f.Class("Pair<,>");
        _ = Method(pair, "Take", f.String, false, Parameter(pair, "A"));
        _ = Method(pair, "Take", f.String, false, Parameter(pair, "B"));
        f.Local("pairs", new ConstructedType(pair, [i, i]));
        return f;
    }

    private static void AddNestedOverloads(CallFragments f)
    {
        var wrap = f.Class("Wrap<>");
        _ = Parameter(wrap, "T");
        var nested = f.Class("Nested<>");
        var key = Parameter(nested, "K");
        var i = f.Int;
        f.Local("nested", new ConstructedType(nested, [i]));

        foreach(var (name, open, written) in new (string, IMistType, IMistType)[]
        {
            ("wrapped", new ConstructedType(wrap, [key]), new ConstructedType(wrap, [i])),
            ("items", f.Array(key), f.Array(i)),
            ("pair", new TupleType([key, i]), new TupleType([i, i])),
            ("fn", new FunctionType([key], i), new FunctionType([i], i)),
        })
        {
            _ = Method(nested, "Take", f.String, false, open);
            _ = Method(nested, "Take", f.String, false, written);
            f.Local(name, written);
        }
    }

    private static void AddGenericMethodOverloads(CallFragments f)
    {
        var own = f.Class("OwnAndWritten");
        _ = Generic(own, "Get", false, ["T"], _ => f.String, p => [p[0]]);
        _ = Method(own, "Get", f.String, false, f.Int);
        f.Local("own", own);

        var both = f.Class("BothGeneric");
        _ = Generic(both, "Get", false, ["U"], _ => f.String, p => [p[0], p[0]]);
        _ = Generic(both, "Get", false, ["T"], _ => f.String, p => [p[0], f.Int]);
        f.Local("both", both);

        var signed = f.Class("Signed");
        _ = Generic(signed, "Take", false, ["T"], _ => f.String, p => [f.Type("UInt32"), p[0]]);
        _ = Method(signed, "Take", f.String, false, f.Type("Int16"), f.Int);
        f.Local("signed", signed);
        f.Local("small", f.Type("Byte"));
    }
}