using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> StoredPatternRead(string shape, string heldIn, bool isReadonly, bool switched = false)
    {
        var (type, pattern) = StoredPattern(shape);
        var holder = HandBuiltModel.Class("Holder");
        var field = Field(holder, "K", type, isStatic: heldIn is "static", isReadonly: isReadonly);
        var h = Input("h", holder);
        Expression scrutinee = heldIn is "parameter" ? Access(Ref(h), field) : new FieldReferenceExpression(Node(), field);
        Expression test = switched
            ? new SwitchExpression(Node(), scrutinee,
            [
                new SwitchArm(Node(), pattern, null, Literal(boolean, true)),
                new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, Literal(boolean, false)),
            ], boolean)
            : new IsPatternExpression(Node(), scrutinee, pattern, boolean);
        var method = heldIn switch
        {
            "static" => Method(holder, "F", boolean, PureStatic, Returning(test)),
            "this" => Method(holder, "F", boolean, Pure, Returning(test)),
            "parameter" => Method(probe, "F", boolean, PureStatic, Returning(test), h),
            _ => throw new ArgumentOutOfRangeException(nameof(heldIn)),
        };
        return Judge(new PurityAnalyzer(), method, holder);
    }

    public IReadOnlyList<Diagnostic> BoundRead(string shape, bool isReadonly, bool switched = false)
    {
        var point = HandBuiltModel.Struct("Point");
        var x = Field(point, "X", integer);
        var (bound, element) = shape switch
        {
            "struct" or "struct-in-struct" => (new LocalVariable("v", point), x),
            "object" => (new LocalVariable("v", box), n),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var binding = new TypeTestPattern(Node(), bound.Type, bound);
        var (type, pattern) = shape is "struct-in-struct" ? InStruct(point, binding) : (bound.Type, binding);
        var holder = HandBuiltModel.Class("Holder");
        var scrutinee = new FieldReferenceExpression(Node(), Field(holder, "K", type, isStatic: true, isReadonly: isReadonly));
        var read = Access(Ref(bound), element);
        Expression result = switched
            ? new SwitchExpression(Node(), scrutinee, [new SwitchArm(Node(), pattern, null, read), new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, Literal(integer, 0L))], integer)
            : new BinaryExpression(Node(), new IsPatternExpression(Node(), scrutinee, pattern, boolean), BinaryOperatorKind.LogicalAnd,
                new BinaryExpression(Node(), read, BinaryOperatorKind.Equal, Literal(integer, 1L), boolean), boolean);
        return Judge(new PurityAnalyzer(), Method(holder, "F", result.Type, PureStatic, Returning(result)), holder);
    }

    private (IMistType Type, Pattern Pattern) StoredPattern(string shape)
    {
        var point = HandBuiltModel.Struct("Point");
        var x = Field(point, "X", integer);
        var ofPoint = Properties(point, x, IsOne());
        var testedPoint = new PropertyPattern(Node(), point, ofPoint.Subpatterns, typeTest: new TypeTestPattern(Node(), point, binding: null));
        var numbers = model.Interner.GetOrCreateTupleType([integer, integer]);
        var ofNumbers = Properties(numbers, numbers.PositionalFields[0], IsOne());
        var ofBox = Properties(box, n, IsOne());

        switch(shape)
        {
            case "struct":
                return (point, ofPoint);

            case "tuple":
                return (numbers, ofNumbers);

            case "struct-in-struct":
                return InStruct(point, ofPoint);

            case "tuple-in-struct":
                return InStruct(numbers, ofNumbers);

            case "struct-in-tuple":
                return InTuple(point, ofPoint);

            case "tuple-in-tuple":
                return InTuple(numbers, ofNumbers);

            case "struct-at-a-position":
                return AtAPosition(point, ofPoint);

            case "tuple-at-a-position":
                return AtAPosition(numbers, ofNumbers);

            case "optional-struct":
                return (Optional(point), ofPoint);

            case "optional-tuple":
                return (Optional(numbers), ofNumbers);

            case "optional-struct-tested-by-type":
                return (Optional(point), testedPoint);

            case "optional-struct-in-struct":
                return InStruct(Optional(point), ofPoint);

            case "optional-struct-at-a-position":
                return AtAPosition(Optional(point), ofPoint);

            case "struct-in-union":
                return (new UnionType([point, text]), testedPoint);

            case "struct-in-optional-union":
                return (new UnionType([point, text, unit]), testedPoint);

            case "optional-object":
                return (Optional(box), ofBox);

            case "object":
                return (box, ofBox);

            case "object-in-struct":
                return InStruct(box, ofBox);

            case "object-in-tuple":
                return InTuple(box, ofBox);

            case "object-at-a-position":
                return AtAPosition(box, ofBox);

            case "struct-in-object":
                var crate = HandBuiltModel.Class("Crate");
                return (crate, Properties(crate, Field(crate, "Held", point), ofPoint));

            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }
    }

    private UnionType Optional(IMistType held)
    {
        return new UnionType([held, unit]);
    }

    private static (IMistType Type, Pattern Pattern) InStruct(IMistType held, Pattern pattern)
    {
        var outer = HandBuiltModel.Struct("Outer");
        return (outer, Properties(outer, Field(outer, "Held", held), pattern));
    }

    private (IMistType Type, Pattern Pattern) InTuple(IMistType held, Pattern pattern)
    {
        var pair = model.Interner.GetOrCreateTupleType([held, integer]);
        return (pair, Properties(pair, pair.PositionalFields[0], pattern));
    }

    private (IMistType Type, Pattern Pattern) AtAPosition(IMistType held, Pattern pattern)
    {
        var pair = model.Interner.GetOrCreateTupleType([held, integer]);
        return (pair, new TuplePattern(Node(), [pattern, new CatchAllPattern(Node(), integer, null)], pair, testedType: null, binding: null));
    }

    private static PropertyPattern Properties(MistType holder, Field field, Pattern pattern)
    {
        return new PropertyPattern(Node(), holder, [new PropertySubpattern(Node(37), field.Name, pattern, field.Type, new FieldResult(field, holder, []))]);
    }

    private ComparisonPattern IsOne()
    {
        return new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, 1L));
    }
}