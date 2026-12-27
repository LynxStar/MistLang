using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operand SlotValue(object site, IMistType argument)
    {
        return argument switch
        {
            LiftedType literal => new Constant(site, literal.Value, literal.Type),
            CapturedValue captured when locals.TryGetValue(captured.Capture, out var local) => new LocalValue(site, local),
            TypeParameter slot => Hold(ReadParameter(site, slot)),
            _ => throw new UnsupportedConstructException($"missing run-time argument for {argument.Name}"),
        };
    }

    private Operation Relocate(InvocationExpression call, MemberRun run, IMistType length)
    {
        var type = TypeOf(call);
        var element = TypeClasses.ArrayElement(type) ?? throw new UnsupportedConstructException("array relocation without an element");
        Operand? source = null;
        run.Follow(() => { }, (_, input) => source = Snapshot(Value(input.Source!)), (_, _) => { }, (capture, index) =>
        {
            locals[capture] = Capture(index < 0 ? Lower(capture.Initializer) : new ArrayLength(call, source!, facts.Integer)).Local;
        });
        var result = Capture(new AllocateArray(call, element, SlotValue(call, length), type));
        IndexedLoop(call, Hold(new ArrayLength(call, source!, facts.Integer)), position =>
        {
            var item = Hold(new Read(call, new ElementPlace(call, source!, position, element)));
            Emit(new Store(call, new ElementPlace(call, result, position, element), item));
        });
        return new Copy(call, result);
    }
}