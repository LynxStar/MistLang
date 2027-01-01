using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operand TupleMatch(StepScope frame, TuplePattern tuple, Operand subject, Observations? reads)
    {
        var match = facts.Content.Match(tuple, subject.Type);
        if(match.Opens is { } payload)
        {
            return WhenPresent(frame, tuple, subject, payload, (nested, value) => TupleMatch(nested, tuple, value, reads));
        }

        var plan = facts.Content.Tuple(tuple, subject.Type);
        if(plan.ClosedWidth)
        {
            frame.OnClosedTest?.Invoke();
        }

        if(plan.ByElement)
        {
            return All(frame, tuple,
            [
                _ => Asked(tuple, TestKind.IsTuple, subject),
                _ => Hold(new BinaryOperation(tuple, BinaryOperatorKind.Equal,
                    Hold(new Convert(tuple, ConvertKind.TupleLength, subject, facts.Integer)),
                    new Constant(tuple, tuple.Elements.Count, facts.Integer), Truth)),
                nested => MatchParts(nested, tuple, index =>
                    Hold(new Convert(tuple, ConvertKind.TupleItem, subject, UnknownType.Instance) { Position = index }), reads, null),
            ], null);
        }

        Operand project(StepScope nested, Operand value)
        {
            return MatchParts(nested, tuple, index => Hold(Projection(tuple, value, index)), reads,
                match.Local is { } binding ? () => Bind(nested, binding, value, tuple) : null);
        }

        Operand alternative(IMistType type)
        {
            var target = facts.Values.Canonical(type);
            if(Same(subject.Type, target))
            {
                return project(frame, subject);
            }

            return All(frame, tuple,
            [
                nested => RuntimeTest(nested, tuple, subject, target),
                nested => project(nested, Hold(new Convert(tuple, ConvertKind.Take, subject, target))),
            ], null);
        }

        return Any(tuple, [.. plan.Alternatives.Select<IMistType, Func<Operand>>(type => () => alternative(type))]);
    }

    private Operand MatchParts(StepScope frame, TuplePattern tuple, Func<int, Operand> project, Observations? reads, Action? matched)
    {
        var tests = new List<Func<StepScope, Operand>>();
        foreach(var (index, part) in facts.Content.Of(tuple).Pattern!.Parts.Index())
        {
            tests.Add(nested => Matches(nested, part, project(index), reads?.Part(index)));
        }

        return All(frame, tuple, tests, matched);
    }
}