using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> ThroughHelper(Block helperBody)
    {
        var helper = Method(Host, "Helper", Integer, Static, helperBody);
        return ThroughCaller(Returning(Call(helper, null, 37)));
    }

    private IReadOnlyList<Diagnostic> ThroughCaller(Block callerBody, MistType[]? types = null, params LocalVariable[] inputs)
    {
        var caller = Method(Host, "Caller", Integer, PureStatic, callerBody, inputs);
        return Judge(new PurityAnalyzer(), caller, types ?? []);
    }

    public Block FillingAnArray()
    {
        var xs = Variable("xs", ArrayOfInt());
        return HandBuiltModel.Block(
            Declare(xs, new ArrayCreationExpression(Node(), Integer, Number(2), xs.Type)),
            Set(Element(xs, Integer), Number(1)),
            Return(Element(xs, Integer)));
    }

    public IReadOnlyList<Diagnostic> MutuallyRecursiveHelpers()
    {
        var n = Input("n", Integer);
        var m = Input("m", Integer);
        var pingBody = HandBuiltModel.Block();
        var pongBody = HandBuiltModel.Block();
        var ping = Method(Host, "Ping", Integer, Static, pingBody, n);
        var pong = Method(Host, "Pong", Integer, Static, pongBody, m);
        pingBody.Statements =
        [
            new IfStatement(Compare(Ref(n), BinaryOperatorKind.Equal, Number(0)), Returning(Number(0)), null),
            Return(Call(pong, null, 0, Arithmetic(Ref(n), BinaryOperatorKind.Subtract, Number(1)))),
        ];
        pongBody.Statements = [Return(Call(ping, null, 0, Ref(m)))];
        return ThroughCaller(Returning(Call(ping, null, 37, Number(3))));
    }

    public IReadOnlyList<Diagnostic> SelfRecursiveHelper()
    {
        var n = Input("n", Integer);
        var body = HandBuiltModel.Block();
        var fact = Method(Host, "Fact", Integer, Static, body, n);
        body.Statements =
        [
            new IfStatement(Compare(Ref(n), BinaryOperatorKind.LessThanOrEqual, Number(1)), Returning(Number(1)), null),
            Return(Arithmetic(Ref(n), BinaryOperatorKind.Multiply, Call(fact, null, 0, Arithmetic(Ref(n), BinaryOperatorKind.Subtract, Number(1))))),
        ];
        return ThroughCaller(Returning(Call(fact, null, 37, Number(3))));
    }

    public IReadOnlyList<Diagnostic> ThroughAnAbstract(MemberModifiers slot, params (string Name, MemberModifiers Modifiers, Block Body)[] implementations)
    {
        var shape = Contract("Shape");
        var area = Method(shape, "Area", Integer, slot, null);
        var types = new List<MistType> { shape };

        foreach(var (name, modifiers, body) in implementations)
        {
            var implementer = Implementer(name, shape);
            _ = Method(implementer, "Area", Integer, modifiers, body);
            types.Add(implementer);
        }

        var s = Input("s", shape);
        return ThroughCaller(Returning(Call(area, Ref(s), 37)), [.. types], s);
    }

    public IReadOnlyList<Diagnostic> ThroughAnAutoGetter(bool settable, OwnershipKind receiver)
    {
        var cell = HandBuiltModel.Class("Cell");
        var property = AutoProperty(cell, settable ? "Level" : "Fixed", Integer, settable);
        var c = Input("c", cell, receiver);
        return ThroughCaller(Returning(Read(Ref(c), property, 37)), [cell], c);
    }

    public IReadOnlyList<Diagnostic> ThroughAnAutoGetterOfALocal(bool owned)
    {
        var cell = HandBuiltModel.Class("Cell");
        var level = AutoProperty(cell, "Level", Integer, settable: true);
        var c = Variable("c", cell, owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        var statements = new List<Statement> { Declare(c, Alloc(cell, null)) };

        if(owned)
        {
            statements.Add(Set(Read(Ref(c), level), Number(2)));
        }

        statements.Add(Return(Read(Ref(c), level, 37)));
        return ThroughCaller(HandBuiltModel.Block([.. statements]), [cell]);
    }

    public IReadOnlyList<Diagnostic> ThroughAGetterOverStableFields()
    {
        var jar = HandBuiltModel.Class("Jar");
        var a = Field(jar, "A", Integer, isReadonly: true);
        var seed = Input("a", Integer);
        _ = Constructor(jar, Pure, HandBuiltModel.Block(Set(Own(a), Ref(seed))), seed);
        var twice = new Property("Twice", Integer, Public)
        {
            DeclaringType = jar,
            Getter = new PropertyAccessor { Body = Returning(Arithmetic(Own(a), BinaryOperatorKind.Multiply, Number(2))) },
        };
        jar.PropertiesList.Add(twice);
        var j = Input("j", jar);
        return ThroughCaller(Returning(Read(Ref(j), twice, 37)), [jar], j);
    }

    public IReadOnlyList<Diagnostic> ThroughAnUndeclaredConstructor(bool writesAStatic)
    {
        var point = HandBuiltModel.Class("Point");
        var x = Field(point, "X", Integer);
        var seed = Input("x", Integer);
        var statements = new List<Statement> { Set(Own(x), Ref(seed)) };

        if(writesAStatic)
        {
            statements.Add(Set(StaticRead(Counter), Ref(seed)));
        }

        var constructor = Constructor(point, Public, HandBuiltModel.Block([.. statements]), seed);
        var p = Variable("p", point);
        return ThroughCaller(HandBuiltModel.Block(Declare(p, Alloc(point, constructor, 37, Number(1))), Return(Access(Ref(p), x))), [point]);
    }
}