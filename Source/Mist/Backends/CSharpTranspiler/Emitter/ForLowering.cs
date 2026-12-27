using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A for loop with a clause that needs statements run ahead of it, which none of C#'s three clauses can hold. It
/// becomes its initializer and a <c>while (true)</c> that tests the condition at the top and runs the step after
/// the body, each clause with its statements in front of it. The step can follow the body only because Mist has
/// no <c>continue</c>: every way out of the body except its end also leaves the loop, as it leaves the for.
/// </summary>
internal static class ForLowering
{
    public static bool Applies(ForStatement loop, bool initialized = false)
    {
        var initializer = (initialized ? null : loop.Initializer) switch
        {
            LocalDeclarationStatement { Initializer: { } value } => BodyEmitter.NeedsStatements(value, discarded: false),
            ExpressionStatement statement => BodyEmitter.NeedsStatements(statement.Expression, discarded: true),
            _ => false,
        };

        return (!initialized && loop.Initializer is LocalDeclarationStatement local && LocalNames.HasCell(local.Local))
            || LifetimeLowering.Active.Bound(loop).Count > 0
            || (!initialized && loop.Initializer is { } start && LifetimeLowering.Active.Bound(start).Count > 0)
            || (loop.Iterator is { } step && LifetimeLowering.Active.Bound(step).Count > 0)
            || initializer
            || !UnitHoisting.Plan(loop.Condition).IsEmpty
            || (loop.Condition is { } tested && FreshReceivers.Within(EmissionFlow.Graphs, tested).Any())
            || new[] { loop.Condition, loop.Iterator }.OfType<Expression>().Any(clause => LifetimeLowering.OwedApart(clause) is not null)
            || (loop.Iterator is { } iterator && BodyEmitter.NeedsStatements(iterator, discarded: true))
            || (!initialized && loop.Initializer is ExpressionStatement && BodyEmitter.OwnsCaptures(loop.Initializer))
            ;
    }

    public static void Emit(ForStatement loop, bool initialized, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using(writer.Block())
        {
            if(!initialized && loop.Initializer is { } initializer)
            {
                BodyEmitter.EmitStatement(initializer, writer, diagnostics);
            }

            writer.WriteLine("while (true)");

            using(writer.Block())
            {
                if(loop.Condition is { } owned && LifetimeLowering.Active.Bound(loop).Count > 0)
                {
                    BodyEmitter.EmitPatternRound(loop, owned, loop.Body, emitBody, writer, diagnostics);
                    return;
                }

                if(loop.Condition is { } condition)
                {
                    BodyEmitter.EmitRound(condition, loop.Body, () =>
                    {
                        BodyEmitter.EmitLoopTest(condition, loop.Body, writer, diagnostics);
                        emitBody();
                    }, writer);
                    return;
                }

                emitBody();
            }
        }

        void emitBody()
        {
            using(writer.Block())
            {
                BodyEmitter.EmitBlock(loop.Body, writer, diagnostics);
            }

            if(loop.Iterator is { } iterator)
            {
                BodyEmitter.EmitPatternIterator(iterator, writer, diagnostics);
            }
        }
    }
}