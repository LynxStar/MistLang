using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operation InvokeMember(StepScope frame, Call call)
    {
        if(call.Receiver is not { } list || ReleaseDuties.Change(call.Target.Declaration) is not { } change
            || ReleaseDuties.Collection(list.Type) is not { } elements)
        {
            return call;
        }

        var site = call.Origin!;
        var released = new ReleasedInput(site);
        void replace(Call write)
        {
            var displaced = Hold(new Read(site, new ElementPlace(site, list, write.Arguments[0].Value, elements.Element)));
            Emit(new Evaluate(site, write));
            EndValue(frame, released, new Copy(released, displaced));
        }

        switch(change)
        {
            case ElementChange.Empty:
                var during = Scope(site, () => EndStatic(frame, released, list, elements, false));
                Emit(new OnExit(site, during, Scope(site, () => Emit(new Evaluate(site, call)))));
                break;

            case ElementChange.Accept accept:
                var accepted = Temporary(Truth, site);
                Emit(new Declare(site, accepted, new Copy(site, Answer(site, false))));
                var store = Scope(site, () =>
                {
                    Emit(new Evaluate(site, call));
                    Emit(new Store(site, new LocalPlace(site, accepted), Answer(site, true)));
                });
                var failure = Scope(site, () =>
                {
                    var end = Scope(site, () => EndValue(frame, released, new Copy(released, call.Arguments[accept.Item].Value)));
                    Emit(new Branch(site, new LocalValue(site, accepted), new LoweredBlock(site), end));
                });
                Emit(new OnExit(site, store, failure));
                break;

            case ElementChange.Replace:
                replace(call);
                break;

            case ElementChange.Remove remove:
                var search = new MethodKey(remove.Search, call.Target.Owner, []);
                var index = Hold(new Call(site, search, list, call.Arguments, facts.Integer));
                var found = Hold(new BinaryOperation(site, BinaryOperatorKind.GreaterThanOrEqual, index, new Constant(site, 0, facts.Integer), Truth));
                var at = new MethodKey(remove.At, call.Target.Owner, []);
                var argument = new LoweredArgument(index, ArgumentPassing.Value, remove.At.ParametersList[0]);
                Emit(new Branch(site, found, Scope(site, () => replace(new Call(site, at, list, [argument], facts.Unit!))), null));
                return new Copy(site, found);
        }

        return new Copy(site, new Constant(site, null, call.Type, ConstantKind.Unit));
    }
}