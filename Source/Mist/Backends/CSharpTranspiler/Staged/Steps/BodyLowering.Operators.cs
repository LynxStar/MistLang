using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private static bool Intrinsic(IMistType type)
    {
        return TypeClasses.IsPrimitive(ProgramFacts.Backing(type)?.Type ?? type);
    }

    private Operand Unwrapped(Operand operand, IMistType type, IMistType source, object? origin)
    {
        var key = ProgramFacts.ToSource(type, source) ?? throw new UnsupportedConstructException("operator without a conversion to its intrinsic source");
        return Hold(CopyCall(key, operand, source, origin));
    }

    private Operand Unwrapped(Operand operand, object? origin)
    {
        return ProgramFacts.Backing(operand.Type) is { } backing
            ? Unwrapped(operand, operand.Type, backing.Type, origin) : operand;
    }

    private Operation Wrapped(Expression origin, IMistType type, Func<IMistType, Operation> operation)
    {
        if(ProgramFacts.Backing(type) is not { } backing)
        {
            return operation(type);
        }

        var key = ProgramFacts.Wrap(type) ?? throw new UnsupportedConstructException("operator without a conversion from its intrinsic source");
        return CopyCall(key, Hold(operation(backing.Type)), type, origin);
    }

    private static bool NumericCast(IMistType type)
    {
        return TypeClasses.IsNumber(type) || TypeClasses.Is(type, ProgramModel.WellKnownTypes.Char);
    }

    private Operation CopyValue(CloneExpression clone, Operand value)
    {
        if(TypeClasses.FlatCopy(value.Type))
        {
            return new Clone(clone, value);
        }

        if(facts.Content.Of(clone).Runs is [{ Kind: RunKind.Clone, Member: Method { Body: not null } selected, Conditional: false }])
        {
            var target = ProgramFacts.Resolve(new MethodKey(selected, TypeClasses.Unaliased(value.Type), []), null);
            return new Call(clone, target, value, [], TypeOf(clone));
        }

        throw new UnsupportedConstructException("copy into an owned parameter with nontrivial storage");
    }

    private Call ConversionCall(StepScope frame, Expression origin, IMistType slot)
    {
        if(facts.Content.Operator(origin) is not { Member: CastOperator { Body: not null } or CastOperator { CopiesClone: true } } plan)
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        return DeclaredCall(frame, origin, plan, [slot]);
    }

    private MethodKey OperatorKey(MemberRun plan)
    {
        if(plan.Member is not Method { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } op)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var holder = plan.Closing.EnclosingInstantiation(owner, interner: null);
        if(holder is not null && ValueClosings.Fields(Close(holder)).Any())
        {
            throw new UnsupportedConstructException("operator on a run-time closing");
        }

        var types = op.TypeParametersList.Select(parameter => Close(plan.Closing.Apply(parameter, interner: null)));
        return new MethodKey(op, Close(holder ?? (IMistType)owner), [.. types]);
    }

    private Call DeclaredCall(StepScope frame, Expression origin, MemberRun plan, IReadOnlyList<IMistType>? slots)
    {
        var target = OperatorKey(plan);
        var arguments = LowerArguments(frame, plan, target.Declaration.ParametersList, slots, Parameterized(target.Declaration));
        return new Call(origin, target, null, arguments, TypeOf(origin));
    }

    private void CopyStorage(CastOperator conversion, LoweredLocal source, IMistType delivered)
    {
        var input = new LocalValue(conversion, source);
        if(ProgramFacts.Backing(source.Type) is { } backing)
        {
            Emit(new Return(conversion, Capture(new Read(conversion, new MemberPlace(conversion, input, backing, delivered)))));
            return;
        }

        if(ProgramFacts.Backing(delivered) is not null)
        {
            var argument = new LoweredArgument(input, ArgumentPassing.Value, conversion.SourceParameter, source.Type);
            Emit(new Return(conversion, Capture(new Construct(conversion, delivered, null, [argument]))));
            return;
        }

        var fields = ProgramFacts.CopyFields(source.Type, delivered);
        if(fields.Any(pair => pair.To is Field { Modifiers.IsReadonly: true } || Owned(pair.Type))
            || ValueClosings.Fields(source.Type).Any() || ValueClosings.Fields(delivered).Any())
        {
            throw new UnsupportedConstructException("newtype conversion with readonly, owned or dependent storage");
        }

        var result = Capture(TypeClasses.Declaration(delivered) is ClassType
            ? new Construct(conversion, delivered, null, []) { Uninitialized = true }
            : new StorageDefault(conversion, delivered));
        foreach(var (from, to, type) in fields)
        {
            var value = Capture(new Read(conversion, new MemberPlace(conversion, input, from, type) { Storage = true }));
            Emit(new Store(conversion, new MemberPlace(conversion, result, to, type) { Storage = true }, value));
        }

        Emit(new Return(conversion, result));
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var input = facts.Content.Call(origin).Inputs[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), ProgramFacts.Transport(input.Mode), input.Formal, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operation LowerSlice(StepScope frame, IndexExpression index, MemberRun slice, IMistType type)
    {
        var receiver = Snapshot(Value(frame, index.Receiver));
        var range = Snapshot(Value(frame, index.Index));
        var length = facts.Content.Getter(index) is { } count ? Hold(GetterCall(index, count, receiver, facts.Integer))
            : new Constant(index, 0, facts.Integer);
        var start = Hold(new RangeOffset(index, range, length, true, facts.Integer));
        var end = Hold(new RangeOffset(index, range, length, false, facts.Integer));
        return SliceCall(index, slice, receiver, start, Difference(index, end, start), type);
    }

    private Operand Difference(object origin, Operand left, Operand right)
    {
        return Hold(new BinaryOperation(origin, BinaryOperatorKind.Subtract, left, right, facts.Integer));
    }

    private Call SliceCall(object site, MemberRun run, Operand receiver, Operand start, Operand length, IMistType type)
    {
        var key = ProgramFacts.Resolve(new MethodKey((Method)run.Member!, receiver.Type, []), null);
        LoweredArgument argument(int position, Operand value)
        {
            var input = run.Inputs[position];
            return new LoweredArgument(value, ProgramFacts.Transport(input.Mode), input.Formal, facts.Integer);
        }

        return new Call(site, key, receiver, [argument(0, start), argument(1, length)], type);
    }

    private Operand Listed(StepScope frame, ListPattern list, Operand subject, Observations? shared)
    {
        var reads = facts.Content.Of(list).Pattern!;
        var array = TypeClasses.SequenceElement(subject.Type);
        if(Opens(subject) is not null)
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        Operand? measured = null;
        var tests = new List<Func<StepScope, Operand>>();
        foreach(var read in reads.Tests)
        {
            tests.Add(nested =>
            {
                if(read is not ListPosition position)
                {
                    var size = new Constant(list, reads.RequiredLength, facts.Integer);
                    measured = facts.Content.Getter(list) is { } count
                        ? Observed(list, shared?.Members.Find(path => path.Declaration == count), () => Hold(GetterCall(list, count, subject, facts.Integer)))
                        : array is not null ? Hold(new ArrayLength(list, subject, facts.Integer))
                        : throw new UnsupportedConstructException("list pattern without a count");
                    var comparison = reads.HasSlice ? BinaryOperatorKind.GreaterThanOrEqual : BinaryOperatorKind.Equal;
                    return Hold(new BinaryOperation(list, comparison, measured, size, Truth));
                }

                var element = position.Element;
                Operand index = new Constant(list, Math.Abs(position.Offset), facts.Integer);
                var run = facts.Content.Of(element).Runs.FirstOrDefault();
                if(element.IsSlice)
                {
                    if(run is { Member: Method })
                    {
                        var width = Difference(element, measured!, new Constant(element, reads.RequiredLength, facts.Integer));
                        return Matches(nested, element.Subpattern!, Hold(SliceCall(element, run, subject, index, width, Close(element.ScrutineeType!))));
                    }

                    var first = Hold(IndexValue(element, index, false, facts.Index!));
                    var count = new Constant(element, reads.RequiredLength - position.Offset, facts.Integer);
                    var last = Hold(IndexValue(element, count, true, facts.Index!));
                    var range = Hold(new Construct(element, facts.Range!, null,
                        [new(first, ArgumentPassing.Value, null), new(last, ArgumentPassing.Value, null)]));
                    if(run?.Member is Indexer rangeGetter)
                    {
                        return Matches(nested, element.Subpattern!, Hold(Indexed(element, rangeGetter, subject, range, Close(element.ScrutineeType!))));
                    }

                    var slice = new ElementPlace(element, subject, range, Close(element.ScrutineeType!));
                    return Matches(nested, element.Subpattern!, Hold(new Read(element, slice)));
                }

                if(position.Offset < 0)
                {
                    index = array is null ? Difference(element, measured!, index) : Hold(IndexValue(element, index, true, facts.Index!));
                }

                Operation item = run?.Member is Indexer getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(nested, element.Subpattern!, Hold(item));
            });
        }

        return All(frame, list, tests, null);
    }
}