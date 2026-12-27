using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private void LowerEach(ForEachStatement each)
    {
        var plan = facts.Content.Of(each);
        var collection = plan.Collection!;
        if(!plan.UsesMembers && each.ElementConversion is null && each.Captures.Count == 0 && Same(TypeOf(collection), Close(each.Variable.Type))
            && EnumFacts.Round(TypeOf(collection)) is { } flags)
        {
            Emit(Scope(each, () => LowerFlags(each, plan, flags)));
            return;
        }

        var read = plan.Round.Single(action => action.Phase == RoundPhase.Current);
        Emit(Scope(each, () =>
        {
            ReadCaptures(plan);
            if(plan.UsesMembers)
            {
                Enumerate(each, plan, read);
                return;
            }

            var type = TypeOf(collection);
            var element = (TypeClasses.SequenceElement(type) ?? (TypeClasses.Is(type, WellKnownTypes.String) ? facts.Character : null)) ?? throw new UnsupportedConstructException("foreach over a non-array or converted element");
            var sequence = Capture(Lower(collection));
            var length = Hold(new ArrayLength(each, sequence, facts.Integer));
            IndexedLoop(each, length, position => plan.FollowRound(RepeatTest, RoundBody, Iterate, () => { }, variable =>
                BindElement(each, read, variable, new Read(each, new ElementPlace(each, sequence, position, element)))));
        }));
    }

    private void BindElement(ForEachStatement each, RoundAction read, LocalVariable variable, Operation currentItem)
    {
        var local = LocalOf(variable);
        if(read.Binding?.Conversion is { Operand: ElementReadExpression source } conversion)
        {
            locals[source] = Capture(currentItem).Local;
            currentItem = Entering(conversion, local.Type);
        }
        else if(!Same(currentItem.Type, local.Type))
        {
            currentItem = new Copy(each, Converted(Hold(currentItem), currentItem.Type, local.Type, each));
        }

        Emit(new Declare(each, local, currentItem));
    }

    private void Enumerate(ForEachStatement each, StepContent plan, RoundAction read)
    {
        if(plan.Round is not [{ Member.Member: Method get }, { Member.Member: Method advance }, _, _, ..]
            || read.Member?.Member is not Property currentItem)
        {
            throw new UnsupportedConstructException("foreach over a non-array or converted element");
        }

        Call call(Method method, Operand receiver)
        {
            var key = ProgramFacts.Resolve(new MethodKey(method, TypeClasses.Unaliased(receiver.Type), []), OnSelf(receiver) ? facts.Writer : null);
            return new Call(each, key, receiver, [], key.Close(values: facts.Values).Result);
        }

        var enumerator = Capture(call(get, Holder(plan.Collection!)));
        Operand cursor = ClassOf(enumerator.Type) == TypeClass.Value ? new LocalPlace(each, enumerator.Local) : enumerator;
        var body = Scope(each, () => plan.FollowRound(RepeatTest, RoundBody, Iterate, () =>
        {
            var more = Hold(call(advance, cursor));
            Emit(new Branch(each, more, new LoweredBlock(each), Leaving(each)));
        }, variable =>
        {
            var key = MemberBody.Getter(currentItem, enumerator.Type);
            BindElement(each, read, variable, new GetProperty(each, key, cursor, key.Close(values: facts.Values).Result));
        }));

        var loop = new Loop(each, body);
        if(plan.Round is [.., { Phase: RoundPhase.End, Member.Member: Method end }])
        {
            var cleanup = call(end, cursor);
            if(!OptionalUnionIsUnit(cleanup.Type))
            {
                throw new UnsupportedConstructException("foreach with a yielding release");
            }

            Emit(new OnExit(each, Scope(each, () => Emit(loop)), Scope(each, () => Emit(new Evaluate(each, cleanup)))));
            return;
        }

        Emit(loop);
    }
}