using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Construct IndexValue(object site, Operand offset, bool fromEnd, IMistType type)
    {
        return new Construct(site, type, null, [new(offset, ArgumentPassing.Value, null),
            new(new Constant(site, fromEnd, Truth), ArgumentPassing.Value, null)]);
    }

    private Operation LowerRange(RangeExpression range, IMistType type)
    {
        var bounds = new Operand?[2];
        foreach(var action in facts.Content.Of(range).Operands)
        {
            var value = Snapshot(Value((Expression)action.Source));
            bounds[action.Position!.Value] = TypeClasses.Is(value.Type, WellKnownTypes.Index)
                ? value : Hold(IndexValue(range, value, false, facts.Index!));
        }

        Operand endpoint(int index)
        {
            return bounds[index] ?? Hold(IndexValue(range, new Constant(range, 0, facts.Integer), index == 1, facts.Index!));
        }

        return new Construct(range, type, null, [new(endpoint(0), ArgumentPassing.Value, null), new(endpoint(1), ArgumentPassing.Value, null)]);
    }

    private Operation FilledArray(NewExpression creation, IMistType type, IMistType element)
    {
        var content = facts.Content.Of(creation);
        var fill = content.Construction.FirstOrDefault(step => step.Phase == ConstructionPhase.FillElements);
        if(fill is null || creation.Captures.Any(capture => capture.Value != fill.Argument))
        {
            throw new UnsupportedConstructException("array constructor without a single length and initializer");
        }

        var length = fill.Argument switch
        {
            LiftedType literal => new Constant(creation, literal.Value, facts.Integer),
            CapturedValue captured => Snapshot(Value(captured.Capture.Initializer)),
            TypeParameter parameter => Hold(ReadParameter(creation, parameter)),
            _ => throw new UnsupportedConstructException("array constructor without a length"),
        };
        var call = facts.Content.Call(creation);
        var initializer = LowerArguments(call, creation.Constructor!.ParametersList, creation.ParameterTypes, true).Single().Value;
        var result = Capture(new AllocateArray(creation, element, length, type));
        IndexedLoop(creation, length, position =>
        {
            var value = Hold(new Invoke(creation, initializer, [new(position, ArgumentPassing.Value, null)], element));
            Emit(new Store(creation, new ElementPlace(creation, result, position, element), value));
        });
        return new Copy(creation, result);
    }

    private void IndexedLoop(object site, Operand length, Action<Operand> iteration)
    {
        var index = new LoweredLocal("index", facts.Integer, LoweredLocalKind.Counter, site);
        Emit(new Declare(site, index, new Copy(site, new Constant(site, 0, facts.Integer))));
        var position = new LocalValue(site, index);
        var body = Scope(site, () =>
        {
            var test = Hold(new BinaryOperation(site, BinaryOperatorKind.LessThan, position, length, Truth));
            Emit(new Branch(site, test, new LoweredBlock(site), Leaving(site)));
            iteration(position);
            var next = Hold(new BinaryOperation(site, BinaryOperatorKind.Add, position, new Constant(site, 1, facts.Integer), facts.Integer));
            Emit(new Store(site, new LocalPlace(site, index), next));
        });
        Emit(new Loop(site, body));
    }
}