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

public enum PatternStorageShape
{
    Struct,
    Tuple,
    StructInStruct,
    TupleInStruct,
    StructInTuple,
    TupleInTuple,
    StructAtAPosition,
    TupleAtAPosition,
    OptionalStruct,
    OptionalTuple,
    OptionalStructTestedByType,
    OptionalStructInStruct,
    OptionalStructAtAPosition,
    StructInUnion,
    StructInOptionalUnion,
    OptionalObject,
    BoxedReference,
    ObjectInStruct,
    ObjectInTuple,
    ObjectAtAPosition,
    StructInObject,
}

public enum PatternStorageHolder
{
    Static,
    This,
    Parameter,
}

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> StoredPatternRead(PatternStorageShape shape, PatternStorageHolder heldIn, bool isReadonly, bool switched = false)
    {
        var (type, pattern) = StoredPattern(shape);
        var holder = HandBuiltModel.Class("Holder");
        var field = Field(holder, "K", type, isStatic: heldIn is PatternStorageHolder.Static, isReadonly: isReadonly);
        var h = Input("h", holder);
        Expression scrutinee = heldIn is PatternStorageHolder.Parameter ? Access(Ref(h), field) : new FieldReferenceExpression(Node(), field);
        Expression test = switched
            ? new SwitchExpression(Node(), scrutinee,
            [
                new SwitchArm(Node(), pattern, null, Literal(boolean, true)),
                new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, Literal(boolean, false)),
            ], boolean)
            : new IsPatternExpression(Node(), scrutinee, pattern, boolean);
        var method = heldIn switch
        {
            PatternStorageHolder.Static => Method(holder, "F", boolean, PureStatic, Returning(test)),
            PatternStorageHolder.This => Method(holder, "F", boolean, Pure, Returning(test)),
            PatternStorageHolder.Parameter => Method(probe, "F", boolean, PureStatic, Returning(test), h),
            _ => throw new ArgumentOutOfRangeException(nameof(heldIn)),
        };
        return Judge(new PurityAnalyzer(), method, holder);
    }

    public IReadOnlyList<Diagnostic> BoundRead(PatternStorageShape shape, bool isReadonly, bool switched = false)
    {
        var point = HandBuiltModel.Struct("Point");
        var x = Field(point, "X", Integer);
        var (bound, element) = shape switch
        {
            PatternStorageShape.Struct or PatternStorageShape.StructInStruct => (new LocalVariable("v", point), x),
            PatternStorageShape.BoxedReference => (new LocalVariable("v", box), n),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var binding = new TypeTestPattern(Node(), bound.Type, bound);
        var (type, pattern) = shape is PatternStorageShape.StructInStruct ? InStruct(point, binding) : (bound.Type, binding);
        var holder = HandBuiltModel.Class("Holder");
        var scrutinee = new FieldReferenceExpression(Node(), Field(holder, "K", type, isStatic: true, isReadonly: isReadonly));
        var read = Access(Ref(bound), element);
        Expression result = switched
            ? new SwitchExpression(Node(), scrutinee, [new SwitchArm(Node(), pattern, null, read), new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, Literal(Integer, 0L))], Integer)
            : new BinaryExpression(Node(), new IsPatternExpression(Node(), scrutinee, pattern, boolean), BinaryOperatorKind.LogicalAnd,
                new BinaryExpression(Node(), read, BinaryOperatorKind.Equal, Literal(Integer, 1L), boolean), boolean);
        return Judge(new PurityAnalyzer(), Method(holder, "F", result.Type, PureStatic, Returning(result)), holder);
    }

    private (IMistType Type, Pattern Pattern) StoredPattern(PatternStorageShape shape)
    {
        var point = HandBuiltModel.Struct("Point");
        var x = Field(point, "X", Integer);
        var ofPoint = Properties(point, x, IsOne());
        var testedPoint = new PropertyPattern(Node(), point, ofPoint.Subpatterns, typeTest: new TypeTestPattern(Node(), point, binding: null));
        var numbers = model.Interner.GetOrCreateTupleType([Integer, Integer]);
        var ofNumbers = Properties(numbers, numbers.PositionalFields[0], IsOne());
        var ofBox = Properties(box, n, IsOne());

        switch(shape)
        {
            case PatternStorageShape.Struct:
                return (point, ofPoint);

            case PatternStorageShape.Tuple:
                return (numbers, ofNumbers);

            case PatternStorageShape.StructInStruct:
                return InStruct(point, ofPoint);

            case PatternStorageShape.TupleInStruct:
                return InStruct(numbers, ofNumbers);

            case PatternStorageShape.StructInTuple:
                return InTuple(point, ofPoint);

            case PatternStorageShape.TupleInTuple:
                return InTuple(numbers, ofNumbers);

            case PatternStorageShape.StructAtAPosition:
                return AtAPosition(point, ofPoint);

            case PatternStorageShape.TupleAtAPosition:
                return AtAPosition(numbers, ofNumbers);

            case PatternStorageShape.OptionalStruct:
                return (Optional(point), ofPoint);

            case PatternStorageShape.OptionalTuple:
                return (Optional(numbers), ofNumbers);

            case PatternStorageShape.OptionalStructTestedByType:
                return (Optional(point), testedPoint);

            case PatternStorageShape.OptionalStructInStruct:
                return InStruct(Optional(point), ofPoint);

            case PatternStorageShape.OptionalStructAtAPosition:
                return AtAPosition(Optional(point), ofPoint);

            case PatternStorageShape.StructInUnion:
                return (new UnionType([point, Text]), testedPoint);

            case PatternStorageShape.StructInOptionalUnion:
                return (new UnionType([point, Text, unit]), testedPoint);

            case PatternStorageShape.OptionalObject:
                return (Optional(box), ofBox);

            case PatternStorageShape.BoxedReference:
                return (box, ofBox);

            case PatternStorageShape.ObjectInStruct:
                return InStruct(box, ofBox);

            case PatternStorageShape.ObjectInTuple:
                return InTuple(box, ofBox);

            case PatternStorageShape.ObjectAtAPosition:
                return AtAPosition(box, ofBox);

            case PatternStorageShape.StructInObject:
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
        var pair = model.Interner.GetOrCreateTupleType([held, Integer]);
        return (pair, Properties(pair, pair.PositionalFields[0], pattern));
    }

    private (IMistType Type, Pattern Pattern) AtAPosition(IMistType held, Pattern pattern)
    {
        var pair = model.Interner.GetOrCreateTupleType([held, Integer]);
        return (pair, new TuplePattern(Node(), [pattern, new CatchAllPattern(Node(), Integer, null)], pair, testedType: null, binding: null));
    }

    private static PropertyPattern Properties(MistType holder, Field field, Pattern pattern)
    {
        return new PropertyPattern(Node(), holder, [new PropertySubpattern(Node(37), field.Name, pattern, field.Type, new FieldResult(field, holder, []))]);
    }

    private ComparisonPattern IsOne()
    {
        return new ComparisonPattern(Node(), Integer, ComparisonKind.Equal, Literal(Integer, 1L));
    }
}