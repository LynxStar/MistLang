using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The holder <see cref="StaticHolders"/> describes, written inside the value-routed type it belongs to, with the
/// table and the lookup beside it. A member of the holder is reached from the type's own members and from every
/// other type, so it is public where the static was public or protected and internal otherwise, and an accessor the
/// static narrowed to private is narrowed only as far as the holder's own reach allows.
/// </summary>
internal static class StaticHolderEmitter
{
    public static bool HasNativeStorage(Property property)
    {
        return property.Modifiers.IsStatic && (StaticDefaults.Initializer(property) is not null || property.HasBackingStorage);
    }

    public static void EmitNativeStructStorage(
        StructType type, FlattenedStruct flattened, bool initializeInConstructor,
        IReadOnlyList<InheritedSlot> inheritedSlots, ReadonlyEmission readonlyMembers,
        bool inReadonlyType, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, bool deferInstanceInitializers)
    {
        foreach(var field in flattened.Fields.Where(field => !field.Field.Modifiers.IsStatic))
        {
            FieldEmitter.Emit(field, type, inReadonlyType, writer, diagnostics, deferInitializer: deferInstanceInitializers);
            anyEmitted = true;
        }

        var fields = flattened.Fields.Where(field => field.Field.Modifiers.IsStatic)
            .ToDictionary<FlattenedField, Field>(field => field.Field, ReferenceEqualityComparer.Instance);
        var properties = flattened.Properties.Where(HasNativeStorage).ToList();
        using var statics = SlotReach.OfInheritedStatics(inheritedSlots);

        foreach(var member in StaticHolders.InitializerOrder(flattened, [.. fields.Keys], properties))
        {
            if(member is Field field)
            {
                using var copy = BodyEmitter.CopyingStatics(type, field.DeclaringType);
                FieldEmitter.Emit(fields[field], type, inReadonlyType, writer, diagnostics, deferInitializer: initializeInConstructor);
                anyEmitted = true;
            }
            else if(member is Property property)
            {
                using var inherited = TypeEmitter.Substituting(StaticHolders.InheritedPath(flattened, property));
                using var copy = BodyEmitter.CopyingStatics(type, property.DeclaringType);
                using var reached = UnsafeReach.Within(property.DeclaringType, UnsafeReach.Bodies(property.Getter, property.Setter).Append(StaticDefaults.Initializer(property)));
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                PropertyEmitter.Emit(property, readonlyMembers.OnProperty(property), readonlyMembers.OnGetterOf(property),
                    writer, diagnostics, deferInitializer: initializeInConstructor);
            }
        }

        if(initializeInConstructor)
        {
            var hosted = new List<HostedInitializer>();
            using var construction = ConstructorWitnesses.NativeScope();
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"static {TypeEmitter.CleanName(type)}()");

            using(writer.Block())
            {
                var order = StaticHolders.InitializerOrder(flattened, [.. fields.Keys], properties, StaticHolders.Constructors(type, flattened));
                EmitInitializers(type, flattened, order, hosted, writer, diagnostics, inHolder: false);
            }

            EmitHosted(type, hosted, writer, diagnostics, inHolder: false);
        }
    }

    public static void Emit(ConcreteType type, FlattenedStruct? flattened, bool inReadonlyType, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var held = (flattened?.Fields.Select(field => field.Field) ?? type.FieldsList).Where(field => StaticHolders.IsHeld(field, type)).ToList();
        var heldProperties = (flattened?.Properties ?? (IReadOnlyList<Property>)type.PropertiesList).Where(property => StaticHolders.IsHeld(property, type)).ToList();
        var bodies = StaticHolders.Keeps(type) ? StaticHolders.Constructors(type, flattened).ToList() : [];

        if(held.Count == 0 && heldProperties.Count == 0 && bodies.Count == 0)
        {
            return;
        }

        var slots = SlotRoutes.Carried(type);
        var factories = StaticHolders.Factories(type);
        var parameters = string.Join(", ", SlotRoutes.HiddenParameters(slots).Concat(ConstructorWitnesses.Parameters(factories)));
        using var building = StaticHolders.Building(type);
        using var within = BodyEmitter.Within(type);
        using var construction = ConstructorWitnesses.NativeScope();
        var hosted = new List<HostedInitializer>();

        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"public sealed class {StaticHolders.Holder}");

        using(writer.Block())
        {
            foreach(var slot in slots)
            {
                writer.WriteLine($"public readonly {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)};");
            }

            foreach(var factory in factories)
            {
                writer.WriteLine($"private readonly {ConstructorWitnesses.Parameter(factory)};");
            }

            foreach(var field in held)
            {
                using var inherited = TypeEmitter.Substituting(StaticHolders.InheritedPath(flattened, field));
                EmitField(field, inReadonlyType, writer, diagnostics);
            }

            foreach(var property in heldProperties)
            {
                using var inherited = TypeEmitter.Substituting(StaticHolders.InheritedPath(flattened, property));
                using var copy = BodyEmitter.CopyingStatics(type, property.DeclaringType);
                writer.WriteBlankLine();
                EmitProperty(property, writer, diagnostics);
            }

            var projected = true;
            SpreadProjectionEmitter.Emit(type, flattened, writer, ref projected, inHolder: true);

            writer.WriteBlankLine();
            writer.WriteLine($"public {StaticHolders.Holder}({parameters})");

            using(writer.Block())
            {
                foreach(var slot in slots)
                {
                    writer.WriteLine($"this.{SlotRoutes.Hidden(slot)} = {SlotRoutes.Hidden(slot)};");
                }

                foreach(var factory in factories)
                {
                    writer.WriteLine($"this.{ConstructorWitnesses.Name(factory)} = {ConstructorWitnesses.Name(factory)};");
                }

                writer.WriteLine($"{StaticHolders.Table}.Enter({StaticHolders.Key(slots)}, this);");

                var order = StaticHolders.InitializerOrder(flattened, held, heldProperties.Where(HasNativeStorage), bodies);
                EmitInitializers(type, flattened, order, hosted, writer, diagnostics, inHolder: true);
            }

            EmitHosted(type, hosted, writer, diagnostics, inHolder: true);
        }

        var key = StaticHolders.KeyType(slots);
        var table = $"{StaticHolders.Runtime()}.Table<{key}, {StaticHolders.Holder}>";

        var shared = SlotAnchors.Own(type).Count > 0 ? $"{SlotAnchors.Canonical(type)}." : "";
        var arguments = string.Join(", ", ConstructorWitnesses.Names(factories).Prepend(StaticHolders.Unpacked(slots, "key")));
        var built = $"new {StaticHolders.Holder}({arguments})";

        writer.WriteBlankLine();
        writer.WriteLine($"private static readonly {table} {StaticHolders.Table} = new {table}({(factories.Count == 0 ? $"static key => {built}" : "null!")});");
        writer.WriteBlankLine();
        writer.WriteLine($"public static {shared}{StaticHolders.Holder} {StaticHolders.Lookup}({parameters})");

        using(writer.Block())
        {
            writer.WriteLine(factories.Count == 0
                ? $"return {shared}{StaticHolders.Table}.Of({StaticHolders.Key(slots)});"
                : $"return {shared}{StaticHolders.Table}.Of({StaticHolders.Key(slots)}, key => new {shared}{StaticHolders.Holder}({arguments}));");
        }
    }

    public static void Touch(MemberType? type, CSharpWriter writer, StructType? absorbing = null)
    {
        if(StaticHolders.HasStaticConstructor(type))
        {
            var routed = SlotRoutes.Carried(type);
            var values = absorbing is null ? SlotRoutes.HiddenNames(routed) : routed.Select(StaticHolders.AbsorbingParameter);
            var factories = StaticHolders.Factories(type).Select(factory => absorbing is null ? ConstructorWitnesses.Name(factory) : StaticHolders.AbsorbingFactory(factory));
            writer.WriteLine($"_ = {StaticHolders.Through(TypeNameEmitter.Emit(new ConstructedType(type!, type!.TypeParametersList)), values.Concat(factories))};");
        }
    }

    private static void EmitInitializers(
        ConcreteType type, FlattenedStruct? flattened, IEnumerable<object> order,
        List<HostedInitializer> hosted,
        CSharpWriter writer, DiagnosticBag diagnostics, bool inHolder)
    {
        var receiver = inHolder ? "this." : "";
        var constructorIndex = 0;

        foreach(var member in order)
        {
            switch(member)
            {
                case Field field:
                    {
                        var fieldPath = StaticHolders.InheritedPath(flattened, field);
                        using var copy = BodyEmitter.CopyingStatics(type, field.DeclaringType);
                        using var reached = UnsafeReach.Within(field.DeclaringType, StaticDefaults.Initializer(field));
                        string? flag;
                        using(TypeEmitter.Substituting(fieldPath))
                        {
                            flag = ConstructionLowering.Tracks(field, TypeNameEmitter.Closed(field.Type))
                                ? receiver + ConstructionLowering.FieldName(field) : null;
                        }

                        Initialize(receiver + IdentifierSpelling.Of(field.Name), field.Name, StaticDefaults.Initializer(field), field.Type, fieldPath, field.DeclaringType, hosted, writer, diagnostics, flag);
                        break;
                    }
                case Property property:
                    {
                        var propertyPath = StaticHolders.InheritedPath(flattened, property);
                        var target = BackingStorage.DeclaredField(property) ?? IdentifierSpelling.Of(property.Name);
                        using var copy = BodyEmitter.CopyingStatics(type, property.DeclaringType);
                        using var substitution = TypeEmitter.Substituting(propertyPath);
                        using var reached = UnsafeReach.Within(property.DeclaringType, StaticDefaults.Initializer(property));
                        var state = ConstructionLowering.TracksPropertyStorage(property) ? receiver + ConstructionLowering.PropertyState(property) : null;
                        Initialize(receiver + target, property.Name, StaticDefaults.Initializer(property), property.Type, propertyPath, property.DeclaringType, hosted, writer, diagnostics, state);
                        break;
                    }
                case Constructor { Body: { } body } constructor:
                    {
                        var ancestor = flattened?.Ancestors.FirstOrDefault(candidate => ReferenceEquals(candidate.Definition, constructor.DeclaringType));
                        using var inherited = TypeEmitter.Substituting(ancestor?.Path);
                        using var copied = BodyEmitter.CopyingStatics(type, constructor.DeclaringType);
                        using var reached = UnsafeReach.Within(constructor.DeclaringType, body);
                        if(ancestor is null && constructorIndex == 0)
                        {
                            BodyEmitter.EmitMethodBody(constructor, body, writer, diagnostics, owner: type);
                        }
                        else
                        {
                            // C# permits writes to readonly storage only in the constructor itself.
                            var exit = ancestor is null ? null : new BodyEmitter.ConstructorExit(constructorIndex++);
                            using(writer.Block())
                            {
                                BodyEmitter.EmitMethodBody(constructor, body, writer, diagnostics, owner: type, constructorExit: exit);
                            }

                            if(exit is { Used: true })
                            {
                                writer.WriteLine($"{exit.Label}: ;");
                            }
                        }
                    }

                    break;
            }
        }
    }

    private static void EmitHosted(
        ConcreteType type, List<HostedInitializer> hosted,
        CSharpWriter writer, DiagnosticBag diagnostics, bool inHolder)
    {
        foreach(var (method, path, declaring) in hosted)
        {
            using var inherited = TypeEmitter.Substituting(path);
            using var copied = BodyEmitter.CopyingStatics(type, declaring);
            StatementHost.EmitMethods([method], writer, diagnostics, instance: inHolder);
        }
    }

    private static void EmitField(Field field, bool inReadonlyType, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.Tracks(field, TypeNameEmitter.Closed(field.Type)))
        {
            ConstructionLowering.EmitFieldState(field, isStatic: false, writer);
        }

        AttributeEmitter.EmitLines(field.DeclaredAttributesList, writer, diagnostics);

        if(StaticDefaults.Initializer(field) is null && field.DeclaringType is ClassType
            && !TypeNameEmitter.IsValueKind(field.Type)
            && Defaultability.IsUndecided(TypeNameEmitter.Closed(field.Type)))
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Diagnostics.CodeAnalysis.AllowNull")}]");
        }

        var modifiers = MemberModifierEmitter.Emit(
            new MemberModifiers { Accessibility = StaticHolders.Reach(field.Modifiers.Accessibility) }, emitReadonly: FieldEmitter.IsReadonly(field, inReadonlyType));

        writer.WriteLine($"{modifiers}{TypeNameEmitter.Emit(field.Type)} {IdentifierSpelling.Of(field.Name)};");
    }

    private static void EmitProperty(Property property, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var access = AccessorAccess.Of(property, holder: true);
        var typeName = TypeNameEmitter.Emit(property.Type);
        var declaration = $"{access.Member}{typeName} {IdentifierSpelling.Of(property.Name)}";
        var storage = BackingStorage.DeclaredField(property);

        var tracked = ConstructionLowering.TracksPropertyStorage(property);
        if(tracked)
        {
            TrackedPropertyEmitter.EmitState(property, isStatic: false, writer);
        }

        AttributeEmitter.EmitLines(property.DeclaredAttributesList, writer, diagnostics);

        if(storage is not null)
        {
            writer.WriteLine($"internal {typeName} {storage};");
        }

        if(!tracked && !TrackedPropertyEmitter.Replaces(property) && storage is null && AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter))
        {
            var accessors = new List<string>(2);

            if(property.Getter is { } bodilessGetter)
            {
                accessors.Add(AccessorEmitter.EmitBodiless(bodilessGetter, isSetter: false, access.Getter));
            }

            if(property.Setter is { } bodilessSetter)
            {
                accessors.Add(AccessorEmitter.EmitBodiless(bodilessSetter, isSetter: true, access.Setter));
            }

            writer.WriteLine($"{declaration} {{ {string.Join(" ", accessors)} }}");
            return;
        }

        writer.WriteLine(declaration);

        using(writer.Block())
        {
            if(property.Getter is { } getter)
            {
                if(tracked && getter.IsAuto)
                {
                    var header = AccessorEmitter.Header(getter, isSetter: false, isReadonly: false, access.Getter);
                    TrackedPropertyEmitter.EmitGetter(header, property, storage ?? "field", writer);
                }
                else if(storage is not null && AccessorEmitter.IsBodiless(getter))
                {
                    AccessorEmitter.EmitOverStorage(getter, isSetter: false, isReadonly: false, storage, writer, access.Getter);
                }
                else
                {
                    AccessorEmitter.Emit(getter, property, isSetter: false, isReadonly: false, writer, diagnostics, property.Type, access.Getter);
                }
            }

            if(property.Setter is { } setter)
            {
                if(setter.IsAuto && (tracked || TrackedPropertyEmitter.Replaces(property)))
                {
                    var header = AccessorEmitter.Header(setter, isSetter: true, isReadonly: false, access.Setter);
                    TrackedPropertyEmitter.EmitSetter(header, property, storage ?? "field", writer);
                }
                else if(storage is not null && AccessorEmitter.IsBodiless(setter))
                {
                    AccessorEmitter.EmitOverStorage(setter, isSetter: true, isReadonly: false, storage, writer, access.Setter);
                }
                else
                {
                    AccessorEmitter.Emit(setter, property, isSetter: true, isReadonly: false, writer, diagnostics, access: access.Setter);
                }
            }
        }

        if(tracked)
        {
            TrackedPropertyEmitter.EmitStore(property, IdentifierSpelling.Of(property.Name), isStatic: false, init: false, writer);
        }
    }

    private static void Initialize(
        string target, string name, ProgramModel.Model.Expressions.Expression? initializer, ProgramModel.Contracts.Types.IMistType type,
        IReadOnlyList<ConstructedType>? path, MemberType? declaring, List<HostedInitializer> hosted,
        CSharpWriter writer, DiagnosticBag diagnostics, string? construction = null)
    {
        using var inherited = TypeEmitter.Substituting(path);

        if(initializer is null)
        {
            if(StructStamp.ForStaticStorage(type, diagnostics) is { } stamp)
            {
                writer.WriteLine($"{target} = {stamp};");
            }

            return;
        }

        writer.Write($"{target} = ");

        if(StatementHost.Emit(initializer, $"__Initialize{name}", type, [], writer, diagnostics, construction) is { } host)
        {
            hosted.Add(new HostedInitializer(host, path, declaring));
        }

        writer.Append(";");
        writer.AppendLine();
    }

    private sealed record HostedInitializer(StatementHost.Hosted Method, IReadOnlyList<ConstructedType>? Path, MemberType? Declaring);
}