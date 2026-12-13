using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record ReadonlyConstruction(Field Field, Expression Value)
{
    public static ReadonlyConstruction? For(Constructor constructor, ConcreteType owner)
    {
        if(owner.BaseType is not null || owner.FieldsList is not [{ Initializer: null, Modifiers.IsStatic: false } field]
            || !(owner.IsReadonly || field.Modifiers.IsReadonly) || owner.PropertiesList.Count != 0
            || constructor.Body?.Statements is not [ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment }]
            || constructor.ParametersList.Any(parameter => parameter.Modifier.IsRef || parameter.Modifier.Ownership != default
                || OwnedTypes.IsOwnedValue(parameter.Type, FlowGraphs.Shared.Clones))
            || BodyEmitter.EmitTypeDefault(field.Type) is null)
        {
            return null;
        }

        var target = assignment.Target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult result } => result.Field,
            _ => null,
        };

        // Moving evaluation ahead of allocation is sound only when no initializer has effects and the receiver cannot escape or be observed.
        return ReferenceEquals(target, field) && !BodyWalker.DescendantsAndSelf(assignment.Value).Any(node => node is ThisExpression
            or FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false }
            or MethodReferenceExpression { Method.Modifiers.IsStatic: false } or FunctionReferenceExpression { Method.Modifiers.IsStatic: false })
            ? new ReadonlyConstruction(field, assignment.Value) : null;
    }

    public void Emit(Constructor constructor, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var marker = $"__Allocation_{AsyncConstruction.Suffix(constructor)}";
        var type = TypeEmitter.EmitTypeName(owner);
        writer.WriteLine($"private readonly struct {marker} {{ }}");
        writer.WriteLine($"private {TypeEmitter.CleanName(owner)}({marker} _, {TypeNameEmitter.Emit(Field.Type)} value)");
        using(writer.Block())
        {
            writer.WriteLine($"this.{IdentifierSpelling.Of(Field.Name)} = value;");
        }

        var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
        var accessibility = MemberModifierEmitter.Spell(constructor.Modifiers.Accessibility);
        writer.WriteLine($"{accessibility}static async {TypeNames.Of("System.Threading.Tasks.Task")}<{type}> {AsyncConstruction.Factory(constructor)}({parameters})");
        using(writer.Block())
        {
            using var names = LocalNames.Enter(constructor.Body!, constructor.ParametersList.Select(parameter => parameter.Name), constructor);
            using var lifetimes = LifetimeLowering.Enter(constructor.Body!, constructor, owner);
            var value = BodyEmitter.TemporaryName();
            BodyEmitter.EmitSequenced(Value, $"{TypeNameEmitter.Emit(Field.Type)} {value} = ", writer, diagnostics, slot: Field.Type);
            writer.WriteLine($"return new {type}(default({marker}), {value});");
        }
    }
}