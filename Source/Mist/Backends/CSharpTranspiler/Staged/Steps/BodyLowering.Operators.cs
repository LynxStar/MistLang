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
    private Call ConversionCall(Expression origin, IMistType slot)
    {
        if(facts.Content.Operator(origin) is not { Member: CastOperator { Body: not null } or CastOperator { CopiesClone: true } } plan)
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        return DeclaredCall(origin, plan, [slot]);
    }

    private MethodKey OperatorKey(MemberRun plan)
    {
        if(plan.Member is not Method { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } op)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var holder = plan.Closing.EnclosingInstantiation(owner, interner: null);
        var types = op.TypeParametersList.Select(parameter => Close(plan.Closing.Apply(parameter, interner: null)));
        return new MethodKey(op, holder is null ? owner : Close(holder), [.. types]);
    }

    private Call DeclaredCall(Expression origin, MemberRun plan, IReadOnlyList<IMistType>? slots)
    {
        var target = OperatorKey(plan);
        var arguments = LowerArguments(plan, target.Declaration.ParametersList, slots, Parameterized(target.Declaration));
        return new Call(origin, target, null, arguments, TypeOf(origin));
    }

    private void CopyStorage(CastOperator conversion, LoweredLocal source)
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
        if(fields.Any(pair => pair.To.Modifiers.IsReadonly || Owned(pair.Type))
            || ValueClosings.Fields(source.Type).Any() || ValueClosings.Fields(delivered).Any())
        {
            throw new UnsupportedConstructException("newtype conversion with readonly, owned or dependent storage");
        }

        var result = Capture(TypeClasses.Declaration(delivered) is ClassType
            ? new Construct(conversion, delivered, null, []) { Uninitialized = true }
            : new StorageDefault(conversion, delivered));
        foreach(var (from, to, type) in fields)
        {
            var value = Capture(new Read(conversion, new MemberPlace(conversion, input, from, type)));
            Emit(new Store(conversion, new MemberPlace(conversion, result, to, type), value));
        }

        Emit(new Return(conversion, result));
    }

    private Call Indexed(IndexExpression index, IMistType type)
    {
        var plan = facts.Content.Call(index);
        Operand? receiver = null;
        Operand? offset = null;
        plan.Follow(() => receiver = Snapshot(Value(plan.ReceiverExpression!)), (_, input) => offset = Value(input.Source!), (_, _) => { });
        return Indexed(index, (Indexer)plan.Member!, receiver!, offset!, type);
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var input = facts.Content.Call(origin).Inputs[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), ProgramFacts.Transport(input.Mode), input.Formal, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operand Listed(ListPattern list, Operand subject)
    {
        var reads = facts.Content.Of(list).Pattern!;
        if(Opens(subject) is not null || (reads.HasSlice && reads.Count))
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        var array = TypeClasses.ArrayElement(subject.Type);
        var tests = new List<Func<Operand>>();
        foreach(var read in reads.Tests)
        {
            tests.Add(() =>
            {
                if(read is not ListPosition position)
                {
                    var size = new Constant(list, list.Elements.Count, facts.Integer);
                    Operation length = facts.Content.Getter(list) is { } count ? GetterCall(list, count, subject, facts.Integer)
                        : array is not null ? new ArrayLength(list, subject, facts.Integer)
                        : throw new UnsupportedConstructException("list pattern without a count");
                    return Hold(new BinaryOperation(list, BinaryOperatorKind.Equal, Hold(length), size, Truth));
                }

                var element = position.Element;
                var index = new Constant(list, position.Offset, facts.Integer);
                Operation item = facts.Content.Of(element).Runs.FirstOrDefault()?.Member is Indexer getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(element.Subpattern!, Hold(item));
            });
        }

        return All(list, tests, null);
    }
}