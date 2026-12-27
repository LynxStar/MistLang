using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Construct IndexValue(object site, Operand offset, bool fromEnd, IMistType type)
    {
        return new Construct(site, type, null, [new(offset, ArgumentPassing.Value, null),
            new(new Constant(site, fromEnd, Truth), ArgumentPassing.Value, null)]);
    }

    private Operation LowerRange(StepScope frame, RangeExpression range, IMistType type)
    {
        var bounds = new Operand?[2];
        foreach(var action in facts.Content.Of(range).Operands)
        {
            var value = Snapshot(Value(frame, (Expression)action.Source));
            bounds[action.Position!.Value] = TypeClasses.Is(value.Type, WellKnownTypes.Index)
                ? value : Hold(IndexValue(range, value, false, facts.Index!));
        }

        Operand endpoint(int index)
        {
            return bounds[index] ?? Hold(IndexValue(range, new Constant(range, 0, facts.Integer), index == 1, facts.Index!));
        }

        return new Construct(range, type, null, [new(endpoint(0), ArgumentPassing.Value, null), new(endpoint(1), ArgumentPassing.Value, null)]);
    }

    private void ReadCaptures(StepScope frame, StepContent plan)
    {
        foreach(var action in plan.Operands.Where(action => action.Use == OperandUse.Capture))
        {
            var capture = (SlotCapture)action.Source;
            SaveCapture(capture, Capture(Lower(frame, capture.Initializer)));
        }
    }

    private void SaveCapture(SlotCapture capture, LocalValue value)
    {
        locals[capture] = value.Local;
    }

    private void ReadConstructionCaptures(StepScope frame, StepContent content, Action<SlotCapture, LocalValue> save)
    {
        foreach(var action in content.Construction.Where(action => action.Phase == ConstructionPhase.Capture))
        {
            var capture = (SlotCapture)action.Site;
            save(capture, Capture(Lower(frame, capture.Initializer)));
        }
    }

    private Operation LowerAllocation(StepScope frame, Expression site, IMistType type, IMistType element)
    {
        var captures = new Dictionary<SlotCapture, Operand>();
        var slots = new List<(ClosedField Field, Operand Value)>();
        Operand? size = null;
        AllocateArray? allocation = null;
        foreach(var action in facts.Content.Of(site).Operands)
        {
            switch(action.Use)
            {
                case OperandUse.Capture:
                    var capture = (SlotCapture)action.Source;
                    captures.Add(capture, Snapshot(Value(frame, capture.Initializer)));
                    break;
                case OperandUse.Read:
                    size = Value(frame, (Expression)action.Source);
                    break;
                case OperandUse.Allocate:
                    allocation = new AllocateArray(site, element, size!, type) { OnStack = site is StackallocExpression };
                    break;
                case OperandUse.Stamp:
                    var field = ValueClosings.Fields(TypeClasses.Unaliased(element)).FirstOrDefault(slot => slot.Slot == action.Target);
                    if(field is null)
                    {
                        break;
                    }

                    var value = action.Source switch
                    {
                        CapturedValue captured when captures.TryGetValue(captured.Capture, out var input) => input,
                        TypeParameter or LiftedType => SlotValue(site, (IMistType)action.Source),
                        _ => throw new UnsupportedConstructException("array stamp without a value for its dependent slot"),
                    };
                    slots.Add((field, value));
                    break;
            }
        }

        if(allocation is null)
        {
            throw new InvalidOperationException("Missing allocation action.");
        }

        if(slots.Count == 0 && TypeClasses.Declaration(element) is StructType)
        {
            foreach(var field in ValueClosings.Fields(element))
            {
                slots.Add((field, SlotValue(site, field.Slot!)));
            }
        }

        var initial = slots.Count == 0 ? ProgramFacts.Default(element, stamp: true) : null;
        if(initial?.Kind == DefaultKind.Zero)
        {
            return allocation;
        }

        if(slots.Count > 0 && (TypeClasses.Declaration(element) is not StructType shape || shape.DefaultBlock is not null))
        {
            throw new UnsupportedConstructException("dependent stamp with an explicit initializer");
        }

        if(TypeClasses.Unaliased(type) is ConstructedType span && span.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName)
        {
            var writable = new ConstructedType(facts.MutableSpan!, span.TypeArguments);
            allocation = new AllocateArray(site, element, allocation.Size, writable) { OnStack = true };
        }

        var result = Capture(allocation);
        var stamp = initial is not null ? Default(frame, site, initial)
            : new Construct(site, element, facts.Values.Implicit((StructType)TypeClasses.Declaration(element)),
                [.. slots.Select(pair => new LoweredArgument(pair.Value, ArgumentPassing.Value, null, pair.Field.Type))]);
        IndexedLoop(site, Hold(new ArrayLength(site, result, facts.Integer)), position =>
            Emit(new Store(site, new ElementPlace(site, result, position, element), Hold(stamp))));
        return new Copy(site, Converted(result, result.Type, type, site));
    }

    private Operation FilledArray(StepScope frame, NewExpression creation, IMistType type, IMistType element)
    {
        var content = facts.Content.Of(creation);
        var fill = content.Construction.FirstOrDefault(step => step.Phase == ConstructionPhase.FillElements) ?? throw new UnsupportedConstructException("array constructor without a length and initializer");
        var captures = new Dictionary<SlotCapture, Operand>();
        ReadConstructionCaptures(frame, content, captures.Add);

        var length = fill.Argument switch
        {
            LiftedType literal => new Constant(creation, literal.Value, facts.Integer),
            CapturedValue captured when captures.TryGetValue(captured.Capture, out var value) => value,
            TypeParameter parameter => Hold(ReadParameter(creation, parameter)),
            _ => throw new UnsupportedConstructException("array constructor without a length"),
        };
        var call = facts.Content.Call(creation);
        var initializer = LowerArguments(frame, call, creation.Constructor!.ParametersList, creation.ParameterTypes, true).Single().Value;
        var result = Capture(new AllocateArray(creation, element, length, type));
        IndexedLoop(creation, length, position =>
        {
            var value = Hold(new Invoke(creation, initializer, [new(position, ArgumentPassing.Value, null)], element));
            Emit(new Store(creation, new ElementPlace(creation, result, position, element), value));
        });
        return new Copy(creation, result);
    }

    private void IndexedLoop(object site, Operand length, Action<Operand> iteration, bool finishOnFailure = false)
    {
        var index = new LoweredLocal("index", facts.Integer, LoweredLocalKind.Counter, site);
        Emit(new Declare(site, index, new Copy(site, new Constant(site, 0, facts.Integer))));
        var position = new LocalValue(site, index);
        var body = Scope(site, () =>
        {
            var test = Hold(new BinaryOperation(site, BinaryOperatorKind.LessThan, position, length, Truth));
            Emit(new Branch(site, test, new LoweredBlock(site), Leaving(site)));
            var current = finishOnFailure ? Capture(new Copy(site, position)) : position;
            if(!finishOnFailure)
            {
                iteration(current);
            }

            var next = Hold(new BinaryOperation(site, BinaryOperatorKind.Add, position, new Constant(site, 1, facts.Integer), facts.Integer));
            Emit(new Store(site, new LocalPlace(site, index), next));
            if(finishOnFailure)
            {
                iteration(current);
            }
        });
        Emit(new Loop(site, body) { FinishOnFailure = finishOnFailure });
    }
}