using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private static Read EnumRead(object origin, IMistType type, EnumMember member)
    {
        return new Read(origin, new StaticPlace(origin, member, type, type));
    }

    private static Operation StorageInitial(object origin, IMistType type)
    {
        return EnumFacts.Default(type) is { } member ? EnumRead(origin, type, member) : new StorageDefault(origin, type);
    }

    private Operation EnumConversion(StepScope frame, CastExpression cast, IMistType type)
    {
        var from = TypeOf(cast.Operand);
        return TypeClasses.IsNumber(type) && ConversionFacts.Route(facts.Clones, from, type) is null
            ? new Convert(cast, ConvertKind.Number, Payload(cast, Value(frame, cast.Operand)), type)
            : Entering(frame, cast.Operand, type);
    }

    private Operation EnumCast(StepScope frame, CastExpression cast, EnumType target, IMistType result)
    {
        if(cast.LookupParameterType is not { } parameter)
        {
            return Same(TypeOf(cast.Operand), target) ? Lower(frame, cast.Operand)
                : new Convert(cast, ConvertKind.EnumBits, Value(frame, cast.Operand), result);
        }

        var lookup = EnumFacts.Lookup(target, Close(parameter));
        var input = Snapshot(Hold(Entering(frame, cast.Operand, lookup.Parameter)));
        var found = Temporary(result, cast);
        var place = new LocalPlace(cast, found);
        Emit(new Declare(cast, found, null));
        var absent = Scope(cast, () => Emit(new Store(cast, place, new Constant(cast, null, result, ConstantKind.Absent))));
        void take(Operand member)
        {
            Emit(new Store(cast, place, Hold(new Convert(cast, ConvertKind.Present, member, result))));
        }

        if(lookup.Flags)
        {
            void load()
            {
                var bits = lookup.RetainedBits is { } keep
                    ? Hold(new BinaryOperation(cast, BinaryOperatorKind.BitwiseAnd, input, new Constant(cast, keep, input.Type), input.Type))
                    : input;
                take(Hold(new Convert(cast, ConvertKind.EnumBits, bits, target)));
            }

            if(lookup.AllowedBits is { } mask)
            {
                var masked = Hold(new BinaryOperation(cast, BinaryOperatorKind.BitwiseAnd, input, new Constant(cast, mask, input.Type), input.Type));
                var valid = Hold(new BinaryOperation(cast, BinaryOperatorKind.Equal, masked, input, Truth));
                Emit(new Branch(cast, valid, Scope(cast, load), absent));
            }
            else
            {
                load();
            }
        }
        else
        {
            var next = absent;
            foreach(var candidate in lookup.Candidates.Reverse())
            {
                next = Scope(cast, () =>
                {
                    var member = Hold(EnumRead(cast, target, candidate));
                    var matches = Hold(Equality(cast, BinaryOperatorKind.Equal, Payload(cast, member), input));
                    Emit(new Branch(cast, matches, Scope(cast, () => take(member)), next));
                });
            }

            Emit(next);
        }

        return new Copy(cast, new LocalValue(cast, found));
    }

    private Operation? EnumBinary(StepScope frame, BinaryExpression binary, IMistType result)
    {
        var left = TypeOf(binary.Left);
        var right = TypeOf(binary.Right);
        var kind = binary.OperatorKind;
        if(kind is BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr
            && TypeClasses.Unaliased(result) is EnumType { IsFlags: true })
        {
            return new BinaryOperation(binary, kind, Snapshot(Value(frame, binary.Left)), Value(frame, binary.Right), result);
        }

        if(EnumFacts.Compare(left, right, kind) is not { } mode)
        {
            return null;
        }

        return EnumCompare(binary, mode, kind, Snapshot(Value(frame, binary.Left)), Value(frame, binary.Right), result);
    }

    private Operation EnumCompare(object origin, EnumComparison mode, BinaryOperatorKind kind, Operand left, Operand right, IMistType? result = null)
    {
        if(mode == EnumComparison.Contains)
        {
            left = Hold(new BinaryOperation(origin, BinaryOperatorKind.BitwiseAnd, left, right, left.Type));
        }
        else if(mode is EnumComparison.Underlying or EnumComparison.Numbers)
        {
            left = Payload(origin, left);
            right = Payload(origin, right);
            if(mode == EnumComparison.Numbers)
            {
                return new BinaryOperation(origin, kind, left, right, result ?? Truth);
            }
        }

        return Equality(origin, kind, left, right);
    }

    private BinaryOperation Equality(object origin, BinaryOperatorKind kind, Operand left, Operand right)
    {
        return new BinaryOperation(origin, kind, left, right, Truth) { ValueEquality = true };
    }

    private Operand Payload(object origin, Operand value)
    {
        return EnumFacts.Payload(TypeClasses.Unaliased(value.Type)) is { } payload
            ? Hold(new Convert(origin, ConvertKind.EnumValue, value, payload)) : value;
    }

    private void LowerFlags(StepScope frame, ForEachStatement each, StepContent plan, IReadOnlyList<EnumMember> flags)
    {
        var snapshot = Capture(Lower(frame, plan.Collection!));
        var index = new LoweredLocal("index", facts.Integer, LoweredLocalKind.Counter, each);
        var position = new LocalValue(each, index);
        Emit(new Declare(each, index, new Copy(each, new Constant(each, 0, facts.Integer))));
        var round = Scope(each, () =>
        {
            var flag = Temporary(snapshot.Type, each);
            Emit(new Declare(each, flag, null));
            Operand? present = null;
            FollowRound(frame, plan, () =>
            {
                var next = Leaving(each);
                for(var i = flags.Count - 1; i >= 0; i--)
                {
                    next = Scope(each, () =>
                    {
                        var selected = Hold(new BinaryOperation(each, BinaryOperatorKind.Equal, position, new Constant(each, i, facts.Integer), Truth));
                        var read = Scope(each, () => Emit(new Store(each, new LocalPlace(each, flag), Hold(EnumRead(each, snapshot.Type, flags[i])))));
                        Emit(new Branch(each, selected, read, next));
                    });
                }

                Emit(next);
                var step = Hold(new BinaryOperation(each, BinaryOperatorKind.Add, position, new Constant(each, 1, facts.Integer), facts.Integer));
                Emit(new Store(each, new LocalPlace(each, index), step));
            }, variable =>
            {
                var currentFlag = new LocalValue(each, flag);
                present = Hold(EnumCompare(each, EnumComparison.Contains, BinaryOperatorKind.Equal, snapshot, currentFlag));
                Emit(new Declare(each, LocalOf(variable), new Copy(each, currentFlag)));
            }, block => Emit(new Branch(each, present!, Scope(block, () => RoundBody(frame, block)), null)));
        });
        Emit(new Loop(each, round));
    }

    private Operation Complement(StepScope frame, UnaryExpression unary, EnumType flags)
    {
        var operand = Value(frame, unary.Operand);
        if(EnumFacts.Mask(flags) is not { } bits)
        {
            return new UnaryOperation(unary, unary.OperatorKind, operand, flags);
        }

        var mask = Hold(new Convert(unary, ConvertKind.EnumBits, new Constant(unary, bits, flags.UnderlyingType!), flags));
        return new BinaryOperation(unary, BinaryOperatorKind.ExclusiveOr, operand, mask, flags);
    }
}