using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static BindingCopies? bindingCopies;

    internal static bool SwitchReadsReceiver(SwitchExpression selection)
    {
        return PatternReceiver(selection.Scrutinee) is not null && selection.Arms.Any(arm => ReadsPatternMembers(arm.Pattern));
    }

    internal static void EmitScrutinee(
        Expression scrutinee, bool readReceiver, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(readReceiver && PatternReceiver(scrutinee) is { } receiver)
        {
            writer.Append(BoxedLocal(receiver));
            return;
        }

        if(scrutinee.Type is UnionType && TypeNameEmitter.Closed(scrutinee.Type) is not UnionType)
        {
            writer.Append("((object)");
            EmitSubExpression(scrutinee, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        EmitSubExpression(scrutinee, precedence, writer, diagnostics);
    }

    private static LocalReferenceExpression? PatternReceiver(Expression scrutinee)
    {
        return IsBoxedStruct(scrutinee.Type) && scrutinee is LocalReferenceExpression local && SlotBases.Copies(local)
            ? local
            : null;
    }

    private static bool ReadsPatternMembers(Pattern pattern)
    {
        return BodyWalker.DescendantsAndSelf(pattern).Any(node => node is PropertyPattern { Subpatterns.Count: > 0 }
            || (node is TypeTestPattern { Refinement: { } refinement } && ReadsPatternMembers(refinement)));
    }

    private static bool IsBoxedStruct(IMistType type)
    {
        return SlotBases.Answered(type) is { } based && SlotBases.IsCopied(based);
    }

    private static string? DeferPatternCopy(LocalVariable? binding, List<HoistedTest>? hoisted, string declaration = "var")
    {
        if(bindingCopies is not { } copies || !ReferenceEquals(copies.Tests, hoisted) || binding is null || !IsBoxedStruct(binding.Type))
        {
            return null;
        }

        var receiver = TemporaryName();
        copies.Add(new HoistedTest($"{receiver}.{SlotBases.Copy} is {declaration} {LocalNames.Of(binding)}"));
        return receiver;
    }

    private sealed class BindingCopies : IDisposable
    {
        private readonly BindingCopies? previous = bindingCopies;
        private readonly List<HoistedTest> copies = [];

        public BindingCopies(List<HoistedTest> tests)
        {
            Tests = tests;
            bindingCopies = this;
        }

        public List<HoistedTest> Tests { get; }

        public void Add(HoistedTest copy)
        {
            copies.Add(copy);
        }

        public void Dispose()
        {
            // Bind independent snapshots after structural reads and before the guards that can use them.
            Tests.InsertRange(0, copies);
            bindingCopies = previous;
        }
    }
}