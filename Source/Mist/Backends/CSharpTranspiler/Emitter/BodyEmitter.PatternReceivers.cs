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

    internal static (bool ReadReceiver, bool CopyBindings) SwitchPatternReceiver(SwitchExpression selection)
    {
        if(PatternReceiver(selection.Scrutinee) is null || !selection.Arms.Any(arm => ReadsPatternMembers(arm.Pattern)))
        {
            return (false, false);
        }

        // C# saves a value-type switch subject before matching when an arm has a runtime guard.
        var subject = selection.Scrutinee.Type;
        var snapshots = selection.Arms.Any(arm => arm.Guard is not null and not LiteralExpression { Value: bool }
            || BooleanPatternConditions.ContainsCondition(arm.Pattern, subject, subject)
            || EnumVariantTested(arm.Pattern) is not null || Evaluated(arm.Pattern).Count > 0);
        return (!snapshots, true);
    }

    internal static void EmitScrutinee(
        Expression scrutinee, int precedence, CSharpWriter writer, DiagnosticBag diagnostics, bool readReceiver = false)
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
        return scrutinee is LocalReferenceExpression local && IsBoxedStruct(local.Type) && SlotBases.Copies(local)
            && local.Local is not { IsRef: true, IsReadonly: true } && local.Local.Parameter?.Modifier.Direction != ByRefDirection.In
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

    private static HoistedTest RenderBooleanPatternGuard(Pattern pattern, string bound, List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        var subject = SlotBases.NarrowedSubject(pattern) ?? matchedSubject;
        var snapshot = ReferenceEquals(bindingCopies?.Tests, hoisted) && subject is not null && IsBoxedStruct(subject) ? TemporaryName() : null;
        var condition = BooleanPatternConditions.Render(pattern, snapshot ?? bound, subject,
            (nested, value) => RenderPatternCondition(nested, value, diagnostics), expression => Render(expression, diagnostics),
            typeTest => TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics));
        return new HoistedTest(snapshot is null ? condition : $"({bound}.{SlotBases.Copy} is var {snapshot} && {condition})");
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
            Tests.InsertRange(0, copies);
            bindingCopies = previous;
        }
    }
}