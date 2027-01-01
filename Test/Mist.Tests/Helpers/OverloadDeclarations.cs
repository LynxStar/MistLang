using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Helpers;

internal sealed class OverloadDeclarations(DeclarationFragments fragment)
{
    public static TheoryData<string> Shapes => new(
        "parameter-count", "ref", "arity", "newtype", "optional", "failed", "failed-argument",
        "positions", "owner-parameters", "shadow", "substitution", "widgets", "boxed-widgets", "indexers", "constructors");

    private IMistType Int => fragment.Built.Type("Int32");

    public (IOverload First, IOverload Second) Pair(string shape)
    {
        return shape switch
        {
            "positions" => Positions(),
            "owner-parameters" => OwnerParameters(),
            "shadow" => Shadow(),
            "substitution" => Substitution(),
            "widgets" => Widgets(false),
            "boxed-widgets" => Widgets(true),
            "indexers" => Indexers(),
            "constructors" => Constructors(),
            _ => Parameters(shape),
        };
    }

    private (IOverload, IOverload) Parameters(string shape)
    {
        var sink = fragment.Class("Sink");
        var first = Method(sink, "Take", Int, Int);
        var second = Method(sink, "Take", Int, Int);
        switch(shape)
        {
            case "parameter-count":
                second.ParametersList.Add(new Parameter("b", Int));
                break;
            case "ref":
                first.ParametersList[0] = ByRef();
                break;
            case "arity":
                _ = Parameter(first, sink.Scope, "T");
                break;
            case "newtype":
                first.ParametersList[0].Type = Newtype("Meters", Int);
                break;
            case "optional":
                first.ParametersList[0].Type = new UnionType([Int, fragment.Built.Type("Void")]);
                break;
            case "failed":
                first.ParametersList[0].Type = second.ParametersList[0].Type = ErrorType.Instance;
                break;
            case "failed-argument":
                first.ParametersList[0].Type = second.ParametersList[0].Type = new ConstructedType(Class("Box<>"), [ErrorType.Instance]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        return (first, second);
    }

    private (IOverload, IOverload) Positions()
    {
        var sink = fragment.Class("Sink");
        Method take(bool reverse)
        {
            var method = Method(sink, "Take", Int);
            var t = Parameter(method, sink.Scope, "T");
            var u = Parameter(method, sink.Scope, "U");
            method.ParametersList.AddRange([new Parameter("a", reverse ? u : t), new Parameter("b", reverse ? t : u)]);
            return method;
        }

        return (take(false), take(true));
    }

    private (IOverload, IOverload) OwnerParameters()
    {
        var pair = fragment.Class("Pair<,>");
        var a = Parameter(pair, pair.Scope, "A");
        var b = Parameter(pair, pair.Scope, "B");

        return (Method(pair, "Take", Int, a), Method(pair, "Take", Int, b));
    }

    private (IOverload, IOverload) Shadow()
    {
        var owner = fragment.Class("Shadow<>");
        var outer = Parameter(owner, owner.Scope, "T");
        var first = Method(owner, "Take", Int);
        var inner = Parameter(first, owner.Scope, "T");
        first.ParametersList.Add(new Parameter("a", inner));
        var second = Method(owner, "Take", Int, outer);
        _ = Parameter(second, owner.Scope, "U");

        return (first, second);
    }

    private (IOverload, IOverload) Substitution()
    {
        var owner = fragment.Class("Keyed<>");
        var k = Parameter(owner, owner.Scope, "K");
        var first = Method(owner, "Take", Int, k);
        var second = Method(owner, "Take", Int, Int);
        return (first, second);
    }

    private (IOverload, IOverload) Widgets(bool boxed)
    {
        var sink = fragment.Class("Sink");
        var box = fragment.Class("Box<>");
        _ = Parameter(box, box.Scope, "T");
        Method take(string owner)
        {
            var widget = fragment.Class("Widget", fragment.Class(owner));
            return Method(sink, "Take", Int, boxed ? new ConstructedType(box, [widget]) : widget);
        }

        return (take("Left"), take("Right"));
    }

    private (IOverload, IOverload) Indexers()
    {
        var table = fragment.Class("Table");
        var first = new Indexer(Int, [new Parameter("i", Int)], Public) { DeclaringType = table, DeclarationNode = Node(20) };
        var second = new Indexer(Int, [new Parameter("s", fragment.Built.Type("String"))], Public) { DeclaringType = table, DeclarationNode = Node(30) };
        table.IndexersList.AddRange([first, second]);

        return (first, second);
    }

    private (IOverload, IOverload) Constructors()
    {
        var owner = fragment.Class("Crate");
        var first = GenericDefaultShapes.Constructor(owner, Int);
        var second = new Constructor("Crate", owner, [ByRef()], Public) { DeclaringType = owner, DeclarationNode = Node(30) };
        owner.ConstructorsList.Add(second);

        return (first, second);
    }

    private Parameter ByRef()
    {
        return new Parameter("a", Int, new ParameterModifier(false, true, OwnershipKind.Unrestricted));
    }
}