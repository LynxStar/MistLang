using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncConstructorEmitter
{
    public static void Emit(Constructor constructor, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var chained = AsyncConstruction.Chained(constructor);
        var asyncChain = AsyncConstruction.Applies(chained);
        var readonlyConstruction = ReadonlyConstruction.For(constructor, owner);
        if(Unsupported(constructor, owner, asyncChain, readonlyConstruction) is { } position)
        {
            AsyncMemberPosition.Refuse(constructor.DeclarationNode ?? constructor.Body!.Node, position, diagnostics);
            return;
        }

        if(readonlyConstruction is not null)
        {
            readonlyConstruction.Emit(constructor, owner, writer, diagnostics);
            return;
        }

        var type = TypeEmitter.EmitTypeName(owner);
        var name = TypeEmitter.CleanName(owner);
        var suffix = AsyncConstruction.Suffix(constructor);
        var marker = $"__Allocation_{suffix}";
        var initialize = $"__Initialize_{suffix}";
        var inherited = owner is ClassType { IsSealed: false } ? "protected" : "private";
        writer.WriteLine($"{inherited} readonly struct {marker} {{ }}");
        var routed = SlotRoutes.Carried(owner);
        var hidden = string.Concat(SlotRoutes.HiddenParameters(routed).Select(parameter => $", {parameter}"));
        var handed = string.Concat(SlotRoutes.HiddenNames(routed).Select(slot => $", {slot}"));
        var inheritedSlots = owner is ClassType && constructor.ChainKind != ConstructorChainKind.This ? BodyEmitter.BaseSlotValues(owner.BaseType, diagnostics) : [];
        if(!asyncChain && owner is ClassType { BaseType: { } baseType } && ProgramModel.Construction.Defaultability.DeclarationOf(baseType) is { } declaration)
        {
            inheritedSlots = [.. inheritedSlots, .. DefaultWitnesses.ConstructionArguments(declaration, baseType, forBase: true) ?? []];
        }

        var allocationChain = asyncChain && constructor.ChainKind != ConstructorChainKind.This
            ? $" : base({string.Join(", ", inheritedSlots.Prepend($"default(__Allocation_{AsyncConstruction.Suffix(chained!)})"))})"
            : asyncChain ? $" : this(default(__Allocation_{AsyncConstruction.Suffix(chained!)}){handed})"
            : ImplicitChain(owner, diagnostics);
        if(routed.Count == 0 || constructor.ChainKind == ConstructorChainKind.This)
        {
            writer.WriteLine($"{inherited} {name}({marker} _{hidden}) {allocationChain}{{ }}");
        }
        else
        {
            writer.WriteLine($"{inherited} {name}({marker} _{hidden}){allocationChain}");
            using(writer.Block())
            {
                ValueRouteEmitter.EmitAssignments(owner, writer);
            }
        }

        var task = TypeNames.Of("System.Threading.Tasks.Task");
        var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
        var accepted = string.Join(", ", SlotRoutes.HiddenParameters(routed).Append(parameters));
        var allocation = $"new {type}(default({marker}){handed})";
        var arguments = string.Join(", ", constructor.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)));
        var accessibility = MemberAccessibility.Spell(MemberAccessibility.Of(constructor.Modifiers.Accessibility, owner, constructor), owner, constructor);
        var owed = owner.BaseType is not null || ChainGuards.InitializersMayThrow(owner) ? ChainOperands.OwedAtEntry(constructor).ToList() : [];
        if(AsyncStructReceiver.NeedsCell(constructor))
        {
            writer.WriteLine($"{accessibility}static async {task}<{type}> {AsyncConstruction.Factory(constructor)}({accepted})");
            using(writer.Block())
            {
                EmitAllocation(owed, AsyncLentLocations.CellType(type), $"new {AsyncLentLocations.CellType(type)}({allocation})", writer);
                using var carried = ReceiverSpelling.Enter(RespelledGroups.OpenOwner(owner), qualifiesEveryMember: true, hasCell: true);
                using var receiver = DeclareReceiver(owner, writer);
                BodyEmitter.EmitMethodBody(constructor, constructor.Body!, writer, diagnostics, owner: owner);
                writer.WriteLine($"return {ReceiverSpelling.This};");
            }

            return;
        }

        var returnsValue = owner is StructType;
        writer.WriteLine($"{accessibility}static {(returnsValue ? "" : "async ")}{task}<{type}> {AsyncConstruction.Factory(constructor)}({accepted})");
        using(writer.Block())
        {
            if(returnsValue && owed.Count == 0)
            {
                writer.WriteLine($"return {allocation}.{initialize}({arguments});");
            }
            else if(returnsValue)
            {
                EmitAllocation(owed, type, allocation, writer);
                writer.WriteLine($"return @this.{initialize}({arguments});");
            }
            else
            {
                EmitAllocation(owed, type, allocation, writer);
                writer.WriteLine($"await @this.{initialize}({arguments});");
                writer.WriteLine("return @this;");
            }
        }

        writer.WriteLine($"{inherited} async {task}{(returnsValue ? $"<{type}>" : "")} {initialize}({parameters})");
        using(writer.Block())
        {
            if(asyncChain)
            {
                using var names = constructor.Body is { } chainedBody
                    ? LocalNames.Enter(chainedBody, constructor.ParametersList.Select(parameter => parameter.Name), constructor)
                    : null;
                writer.Write($"await {(constructor.ChainKind == ConstructorChainKind.This ? "this" : "base")}.__Initialize_{AsyncConstruction.Suffix(chained!)}(");
                ShiftedPackElements.Refuse(ChainCalls.Of(constructor), diagnostics);
                BodyEmitter.EmitArguments(constructor.ChainArgumentsList, chained!.ParametersList, constructor.ChainParameterTypes, writer, diagnostics, chained);
                writer.Append(");");
                writer.AppendLine();
            }

            if(constructor.ChainKind != ConstructorChainKind.This)
            {
                DefaultWitnesses.EmitInitializers(owner, writer, diagnostics);
            }

            if(constructor.Body is { } body)
            {
                using var receiver = DeclareReceiver(owner, writer);
                BodyEmitter.EmitMethodBody(constructor, body, writer, diagnostics, owner: owner);
            }

            if(returnsValue)
            {
                writer.WriteLine("return this;");
            }
        }
    }

    private static IDisposable? DeclareReceiver(ConcreteType owner, CSharpWriter writer)
    {
        return owner is StructType && ConstructionLowering.TracksStructFields(owner)
            ? BodyEmitter.DeclareConstructionReceiver(owner, $"{ConstructionLowering.Runtime()}.State.NewValue()", initializeFields: true, writer) : null;
    }

    private static string ImplicitChain(ConcreteType owner, DiagnosticBag diagnostics)
    {
        var chain = new CSharpWriter();
        if(owner is ClassType { BaseType: { } baseType })
        {
            ConstructorEmitter.EmitImplicitChain(owner, baseType, chain, diagnostics);
        }

        return chain.ToString();
    }

    private static void EmitAllocation(List<ChainOperands.Owed> owed, string type, string value, CSharpWriter writer)
    {
        if(owed.Count == 0)
        {
            writer.WriteLine($"var @this = {value};");
            return;
        }

        writer.WriteLine($"{type} @this;");
        ChainOperands.EmitAbandoned([], owed, writer, () => writer.WriteLine($"@this = {value};"));
    }

    private static string? Unsupported(Constructor constructor, ConcreteType owner, bool asyncChain, ReadonlyConstruction? readonlyConstruction)
    {
        if(constructor.Modifiers.IsStatic || constructor.ParametersList.Count == 0)
        {
            return "a static or parameterless constructor";
        }

        if(owner.Assembly.IsLibrary && constructor.Modifiers.Accessibility is Accessibility.Public or Accessibility.Protected)
        {
            return "an externally callable library constructor";
        }

        if(owner is StructType { IsRef: true } || constructor.ParametersList.Exists(parameter => RefStructs.Is(parameter.Type)))
        {
            return "a constructor with stack-bound storage";
        }

        if(constructor.ParametersList.Exists(parameter => parameter.Modifier.IsRef && parameter.Modifier.Direction is not (ByRefDirection.Ref or ByRefDirection.In)))
        {
            return "a constructor parameter with an unsupported passing direction for stack-bound storage";
        }

        if(readonlyConstruction is null && (owner.IsReadonly || owner.FieldsList.Exists(field => !field.Modifiers.IsStatic && field.Modifiers.IsReadonly)
            || owner.PropertiesList.Exists(property => property.HasBackingStorage && property.Setter is null or { IsInit: true })))
        {
            return "constructor-only storage";
        }

        if(constructor.ContextBindingsList.Count > 0 || DefaultWitnesses.Stored(owner).Count > 0 || ConstructorWitnesses.Stored(owner).Count > 0)
        {
            return "a constructor requiring hidden witnesses";
        }

        if(asyncChain && (constructor.ChainArgumentsList.Any(argument => argument is not LocalReferenceExpression and not LiteralExpression)
            || constructor.ParametersList.Exists(LendingConvention.RequiresOriginal) || AsyncConstruction.Chained(constructor)!.ParametersList.Exists(LendingConvention.RequiresOriginal)))
        {
            return "a constructor chain with a computed argument or a parameter passed by location";
        }

        if((asyncChain && AsyncConstruction.Chained(constructor) is { DeclaringType: ConcreteType parent } chained && ReadonlyConstruction.For(chained, parent) is not null)
            || (constructor.ChainKind != ConstructorChainKind.None && !asyncChain)
            || (owner is StructType && (asyncChain || owner.BaseType is not null || (constructor.Body is { } body && AsyncCallGraph.OwnNodes(body).Any(node => node is ReturnStatement)))))
        {
            return "a constructor chain or struct return requiring synchronous initialization";
        }

        return null;
    }
}