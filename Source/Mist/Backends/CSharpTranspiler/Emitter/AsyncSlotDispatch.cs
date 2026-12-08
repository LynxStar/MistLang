using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncSlotDispatch
{
    public static void EmitBridge(string signature, CSharpWriter writer)
    {
        // CLR conformance requires a member even when Mist never dispatches through this slot.
        writer.WriteLine($"{signature} => throw new global::System.NotSupportedException();");
    }

    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        var slots = new HashSet<Method>();
        foreach(var type in SourceTypes.Of(model).OfType<StructType>())
        {
            if(type.BaseAbstractTypes.Count == 0 && type.ConformancesList.Count == 0)
            {
                continue;
            }

            foreach(var (_, slot, answer, _) in ContextCalls.Answers(type, model.TypeInterner))
            {
                if(AsyncStructReceiver.NeedsCell(answer.Member))
                {
                    _ = slots.Add(AsyncPromotion.Declaration(slot));
                }
            }
        }

        if(slots.Count == 0)
        {
            return false;
        }

        foreach(var source in SourceBodies.Of(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(source.Root))
            {
                var called = node switch
                {
                    InvocationExpression call => call.Method,
                    FunctionReferenceExpression reference => reference.Method,
                    ForEachStatement loop => IsUnavailable(loop.GetEnumerator) ? loop.GetEnumerator : loop.MoveNext,
                    ObjectInitializerAssignment entry => entry.Add,
                    _ => null,
                };
                if(called is not null && IsUnavailable(called))
                {
                    var at = node switch
                    {
                        Expression expression => expression.Node,
                        ForEachStatement loop => loop.Collection.Node,
                        _ => ((ObjectInitializerAssignment)node).Node,
                    };
                    AsyncLentLocations.Refuse(called, at, $"abstract member '{called.Name}' cannot pass its struct receiver in a storage cell", diagnostics);
                    return true;
                }
            }
        }

        return false;

        bool IsUnavailable(Method? method)
        {
            return method is not null && slots.Contains(AsyncPromotion.Declaration(method));
        }
    }
}
