using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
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
    private abstract class SwitchGuardFragment(Expression value)
    {
        public Expression Value { get; } = value;

        public virtual IEnumerable<(string? Flag, string Release)> Cleanup => [];

        public abstract void Declare(CSharpWriter writer, DiagnosticBag diagnostics);

        public abstract string Call(DiagnosticBag diagnostics);

        public static UnitHoisting.Hoisting Bind(IEnumerable<SwitchGuardFragment> fragments, DiagnosticBag diagnostics)
        {
            var replacements = new UnitHoisting.Hoisting([], []);
            foreach(var fragment in fragments)
            {
                replacements.Bind(fragment.Value, fragment.Call(diagnostics));
            }

            return replacements;
        }
    }

    private sealed class SwitchGuardMethod(Expression value, LocalVariable[] parameters, bool inline, bool awaits, GuardReceiver? receiver,
        Expression? subject, LocalVariable? releaseOnRejection)
        : SwitchGuardFragment(value)
    {
        private readonly string name = TemporaryName();
        private readonly string? subjectName = subject is null ? null : TemporaryName();

        public static bool TryPlan(IReadOnlyList<SwitchArm> arms, out Dictionary<SwitchArm, List<SwitchGuardFragment>> methods)
        {
            methods = new Dictionary<SwitchArm, List<SwitchGuardFragment>>(ReferenceEqualityComparer.Instance);
            foreach(var arm in arms)
            {
                if(arm.Guard is not { } test || !UnitHoisting.GuardNeedsStatements(test))
                {
                    continue;
                }

                if(UnitHoisting.GuardNeedsStatements(test, includeRelevantBindings: false) || Plan(arm, test) is not { } helpers)
                {
                    return false;
                }

                methods.Add(arm, helpers);
            }

            return true;
        }

        public static SwitchGuardMethod? WithRejectionCleanup(SwitchArm arm, LocalVariable binding)
        {
            if(arm.Guard is not { } guard || ContainsAwait(guard))
            {
                return null;
            }

            var declared = Bindings(BodyWalker.DescendantsAndSelf(guard));
            if(References(BodyWalker.DescendantsAndSelf(arm.Result)).Any(declared.Contains))
            {
                return null;
            }

            var scoped = Bindings(BodyWalker.DescendantsAndSelf(arm.Pattern));
            return CreateWithSubject(guard, scoped, null, binding);
        }

        private static List<SwitchGuardFragment>? Plan(SwitchArm arm, Expression guard)
        {
            var guardBindings = Bindings(BodyWalker.DescendantsAndSelf(guard));
            var armBindings = Bindings(BodyWalker.DescendantsAndSelf(arm.Pattern));
            if(!References(BodyWalker.DescendantsAndSelf(arm.Result)).Any(guardBindings.Contains)
                && Create(guard, armBindings) is { } method)
            {
                return [method];
            }

            // Keep bindings that reach the arm in the native guard's scope and lift only the nested cleanup.
            return PlanInPlace(guard, armBindings);
        }

        public static List<SwitchGuardFragment>? PlanInPlace(Expression expression, HashSet<LocalVariable> enclosing)
        {
            if(!UnitHoisting.GuardNeedsStatements(expression))
            {
                return [];
            }

            var scoped = Bindings(BodyWalker.DescendantsAndSelf(expression));
            scoped.UnionWith(enclosing);
            var helpers = new List<SwitchGuardFragment>();
            return UnitHoisting.TryLiftGuard(expression, lift) ? helpers : null;

            bool lift(Expression fragment)
            {
                if(DeclaresGuardBinding(fragment) || Create(fragment, scoped) is not { } method)
                {
                    return false;
                }

                helpers.Add(method);
                return true;
            }
        }

        private static bool DeclaresGuardBinding(Expression fragment)
        {
            return BodyWalker.DescendantsAndSelf(fragment, true, (node, visible) => visible && node is not SwitchArm && !NestedCallable(node))
                .Any(entry => entry.State && entry.Node is Pattern { Binding: not null });
        }

        private static SwitchGuardFragment? Create(Expression expression, HashSet<LocalVariable> scoped)
        {
            var direct = CreateWithSubject(expression, scoped, null);
            if(direct is not null || expression is not SwitchExpression choice || SwitchNeedsHandoff(choice))
            {
                return direct;
            }

            if(choice.Scrutinee is InvocationExpression subject && subject.Signature?.Modifiers.IsRef != true
                && !UnitHoisting.GuardNeedsStatements(subject) && !DeclaresGuardBinding(subject)
                && !AnonymousReach.Mentions(subject.Type) && CreateWithSubject(expression, scoped, subject) is { } lifted)
            {
                return lifted;
            }

            return SwitchGuardValue.Create(choice, scoped);
        }

        private static SwitchGuardMethod? CreateWithSubject(Expression expression, HashSet<LocalVariable> scoped, Expression? subject,
            LocalVariable? releaseOnRejection = null)
        {
            IEnumerable<object> roots = subject is not null && expression is SwitchExpression choice ? choice.Arms : [expression];
            var nodes = roots.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
            var bindings = Bindings(nodes);
            var references = References(nodes).Where(local => !bindings.Contains(local)).ToArray();
            var awaits = !blockingAwaits && roots.Any(ContainsAwait);
            var enclosing = ReceiverSpelling.CarriedType ?? EnclosingType;
            var receiverType = !ReceiverSpelling.HasCell && nodes.Any(UsesReceiver)
                && enclosing is StructType or ConstructedType { Definition: StructType } ? enclosing : null;
            var parameters = references.Where(local => scoped.Contains(local) || NeedsParameter(local)).ToArray();
            if(releaseOnRejection is not null && !parameters.Contains(releaseOnRejection))
            {
                parameters = [.. parameters, releaseOnRejection];
            }

            var inline = awaits || parameters.Any(local => AnonymousReach.Mentions(local.Type) || LocalNames.HasCell(local))
                || (parameters.Length > 0 && nodes.Any(NestedCallable));
            if(inline && releaseOnRejection is not null)
            {
                return null;
            }

            if(inline)
            {
                parameters = references.Where(NeedsParameter).ToArray();
            }

            return parameters.Any(local => Passing(local) == "out " || AnonymousReach.Mentions(local.Type))
                || ((parameters.Length > 0 || receiverType is not null) && (awaits || nodes.Any(NestedCallable)))
                ? null : new SwitchGuardMethod(expression, parameters, inline, awaits, GuardReceiver.Of(receiverType), subject, releaseOnRejection);
        }

        private static bool NeedsParameter(LocalVariable local)
        {
            return !LocalNames.HasCell(local) && (local.IsRef || RefStructs.Is(local.Type)
                || (local.Parameter is { } parameter && ArgumentKeywords.For(parameter).Length > 0));
        }

        private static string Passing(LocalVariable local)
        {
            if(local.Parameter is { } parameter && ArgumentKeywords.For(parameter) is { Length: > 0 } keyword)
            {
                return keyword;
            }

            return (local.IsRef && local.IsReadonly) || local.IsIterationVariable ? "in " : "ref ";
        }

        private static bool UsesReceiver(object node)
        {
            return node is ThisExpression or BackingFieldReferenceExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
                or PropertyReferenceExpression { Property.Modifiers.IsStatic: false } or MethodReferenceExpression { Method.Modifiers.IsStatic: false };
        }

        private static HashSet<LocalVariable> Bindings(IEnumerable<object> nodes)
        {
            return nodes.OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().ToHashSet();
        }

        private static IEnumerable<LocalVariable> References(IEnumerable<object> nodes)
        {
            return nodes.OfType<LocalReferenceExpression>().Select(reference => reference.Local).Distinct();
        }

        public override void Declare(CSharpWriter writer, DiagnosticBag diagnostics)
        {
            if(inline)
            {
                var delegateType = TemporaryName();
                writer.WriteLine($"static {delegateType} {name}<{delegateType}>({delegateType} evaluate) => evaluate;");
                return;
            }

            var names = ParameterNames();
            var signature = Signature(names);
            var inferReturn = AnonymousReach.Mentions(Value.Type);
            writer.WriteLine(inferReturn ? $"var {name} = ({signature}) =>" : $"{TypeNameEmitter.Emit(Value.Type)} {name}({signature})");
            writer.WriteLine("{");
            writer.Indent();
            EmitBody(names, writer, diagnostics);

            writer.Dedent();
            writer.WriteLine(inferReturn ? "};" : "}");
        }

        public static void EmitTest(Expression guard, List<SwitchGuardFragment>? methods, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
        {
            using var replacements = Bind(methods ?? [], diagnostics);
            EmitSubExpression(guard, precedence, writer, diagnostics);
        }

        private (LocalVariable Local, string Name)[] ParameterNames()
        {
            return parameters.Select(local => (local, TemporaryName())).ToArray();
        }

        private string Signature(IEnumerable<(LocalVariable Local, string Name)> names)
        {
            var parts = names.Select(pair => $"{Passing(pair.Local)}{TypeNameEmitter.Emit(pair.Local.Type)} {pair.Name}").ToList();
            if(receiver is not null)
            {
                parts.Insert(0, $"{receiver.Passing} {TypeNameEmitter.Emit(receiver.Type)} {receiver.Name}");
            }

            if(subject is not null)
            {
                parts.Insert(0, $"{TypeNameEmitter.Emit(subject.Type)} {subjectName}");
            }

            return string.Join(", ", parts);
        }

        private void EmitBody((LocalVariable Local, string Name)[] names, CSharpWriter writer, DiagnosticBag diagnostics)
        {
            using var position = WithinHelper(awaits);
            using var locals = LocalNames.RenamePatternBindings(names);
            using var carry = receiver is null ? null : ReceiverSpelling.Enter(receiver.Type, qualifiesEveryMember: true, hasCell: false, name: receiver.Name);
            using var substitutions = new UnitHoisting.Hoisting([], []);
            if(subject is not null)
            {
                substitutions.Bind(subject, subjectName!);
            }

            if(releaseOnRejection is null)
            {
                EmitSequenced(Value, "return ", writer, diagnostics, slot: Value.Type);
                return;
            }

            var accepted = TemporaryName();
            writer.WriteLine($"var {accepted} = false;");
            EmitWrapped([($"!{accepted}", Released(LocalNames.Of(releaseOnRejection), releaseOnRejection.Type))], 0, () =>
            {
                EmitSequenced(Value, $"{accepted} = ", writer, diagnostics, slot: Value.Type);
                writer.WriteLine($"return {accepted};");
            }, writer);
        }

        public override string Call(DiagnosticBag diagnostics)
        {
            var parts = parameters.Select(local => $"{Passing(local)}{LocalNames.Of(local)}").ToList();
            if(receiver is not null)
            {
                parts.Insert(0, $"{receiver.Passing} {ReceiverSpelling.This}");
            }

            if(subject is not null)
            {
                parts.Insert(0, Render(subject, diagnostics));
            }

            var arguments = string.Join(", ", parts);
            if(!inline)
            {
                return $"{name}({arguments})";
            }

            var names = ParameterNames();
            var result = AnonymousReach.Mentions(Value.Type) ? "" : TypeNameEmitter.Emit(Value.Type);
            if(awaits && result.Length > 0)
            {
                result = $"{TypeNames.Of("System.Threading.Tasks.Task")}<{result}>";
            }

            var writer = new CSharpWriter();
            writer.Append($"{(awaits ? "(await " : "")}{name}({(awaits ? "async " : "")}{(result.Length > 0 ? result + " " : "")}({Signature(names)}) =>");
            writer.AppendLine();
            writer.WriteLine("{");
            writer.Indent();
            EmitBody(names, writer, diagnostics);
            writer.Dedent();
            writer.Write($"}})({arguments}){(awaits ? ")" : "")}");
            return writer.ToString();
        }
    }

    private sealed record GuardReceiver(IMistType Type, string Passing, string Name)
    {
        public static GuardReceiver? Of(IMistType? type)
        {
            var readOnly = ReceiverSpelling.IsReadonly || type is StructType { IsReadonly: true } or ConstructedType { Definition: StructType { IsReadonly: true } };
            return type is null ? null : new GuardReceiver(type, readOnly ? "in" : "ref", TemporaryName());
        }
    }
}