namespace Mist.Common.Diagnostics;

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic UseAfterMove = new(
        DiagnosticNumber.Mint("MIST0227"),
        Title: "Use after move",
        Template: "Variable '{variable}' has been {state} and cannot be accessed here.",
        Description: "The variable's value has been moved or otherwise consumed earlier on this path, so the binding no longer holds anything. Reassign the variable before using it, or clone instead of moving.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variable", SlotKind.Name), new Slot("state", SlotKind.Enum)]);

    public static readonly MistDiagnostic LoopMove = new(
        DiagnosticNumber.Mint("MIST0228"),
        Title: "Owned variable moved in loop",
        Template: "Owned variable '{variable}' is moved inside a loop. Re-assign it before the next iteration or remove the move.",
        Description: "An owned variable moved inside a loop body is empty on the next iteration, which would then move nothing. Reassign the variable before the iteration ends, or hoist the move out of the loop.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variable", SlotKind.Name)]);

    public static readonly MistDiagnostic LeaseViolation = new(
        DiagnosticNumber.Mint("MIST0229"),
        Title: "Lease violation",
        Template: "Cannot {action} '{variable}' while a {lease} lease of it is outstanding.{reading? {reading}.}",
        Description: "A lease of this variable is still outstanding, and the operation would conflict with the access the lease grants. A call of a member that reads an owned value from context lends that value too, frozen when the members it reaches only read it and borrowed when one changes it, until the call returns or its task is awaited. Perform the operation after the lease ends, or take a lease of a compatible kind.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variable", SlotKind.Name), new Slot("action", SlotKind.Enum), new Slot("lease", SlotKind.Enum), new Slot("reading", SlotKind.Optional, SlotKind.Text)]);

    public static readonly MistDiagnostic IncompatibleLend = new(
        DiagnosticNumber.Mint("MIST0230"),
        Title: "Incompatible lend",
        Template: "Cannot lend {sourceKind} {source} to {targetKind} {target} '{parameter}': a {targetKind} {target} needs at least {targetKind} access.",
        Description: "A value is lent, as an argument to a parameter or as the initializer of a declared lease local, with less access than that parameter or local requires. Lend a binding that offers at least that access, or weaken the requirement.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("sourceKind", SlotKind.Enum), new Slot("source", SlotKind.Name), new Slot("targetKind", SlotKind.Enum), new Slot("parameter", SlotKind.Name), new Slot("target", SlotKind.Enum)]);

    public static readonly MistDiagnostic ThisTierMismatch = new(
        DiagnosticNumber.Mint("MIST0231"),
        Title: "Insufficient this access for call",
        Template: "Cannot {action} '{member}', which requires {required} access to 'this': {receiver} provides {available} access.",
        Description: "The method requires a certain access tier to 'this', and its receiver offers a lower one: the tier of the receiver's binding, or frozen where an interpolation lends the value to .NET formatting, which only reads it. Call it through a receiver with sufficient access, or lower the method's declared tier if its body permits; a formatter that an interpolation calls must not need more than frozen.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("required", SlotKind.Enum), new Slot("receiver", SlotKind.Text), new Slot("available", SlotKind.Enum)]);

    public static readonly MistDiagnostic ThisTierInsufficient = new(
        DiagnosticNumber.Mint("MIST0232"),
        Title: "Declared this tier too low",
        Template: "Method '{member}' declares 'with {declared}' but its body requires at least {required} access to '{receiver}'.",
        Description: "The method's 'with' clause declares one access tier to its receiver ('this', or an extension block's receiver), but the operations in its body need a higher one. Raise the declared tier, or remove the operations that need more access.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("declared", SlotKind.Enum), new Slot("required", SlotKind.Enum), new Slot("receiver", SlotKind.Name)]);

    public static readonly MistDiagnostic AccessorChangesThis = new(
        DiagnosticNumber.Mint("MIST0571"),
        Title: "Getter changes its receiver",
        Template: "Cannot change '{target}' in a getter of '{member}': a getter holds '{receiver}' at readonly ref, and this change needs {required} access. Make the change in a method or a setter.",
        Description: "Reading a property or an indexer must not change the value it is read from, so a getter of an owned type holds its receiver at readonly ref, as a 'with readonly ref' method does. This getter writes a field of its receiver, or lends one to code that may. Move the change into a method or a setter, which may hold the receiver at borrowed.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("target", SlotKind.Name), new Slot("member", SlotKind.Name), new Slot("receiver", SlotKind.Name), new Slot("required", SlotKind.Enum)]);

    public static readonly MistDiagnostic CompositeState = new(
        DiagnosticNumber.Mint("MIST0234"),
        Title: "Composite state conflict",
        Template: "Cannot {action} '{variable}' as a whole while its owned field '{field}' is {state}.",
        Description: "The whole value is being moved, lent, or otherwise used while one of its owned fields has been moved out or is leased, so the composite is not currently whole. Restore the field or end its lease before using the holder as a whole.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("variable", SlotKind.Name), new Slot("field", SlotKind.Name), new Slot("state", SlotKind.Enum)]);

    public static readonly MistDiagnostic FieldStateCall = new(
        DiagnosticNumber.Mint("MIST0235"),
        Title: "Call touches unavailable field",
        Template: "Cannot call '{member}' on '{receiver}': it {action} owned field '{field}', which is {state}.",
        Description: "The called method reads or writes an owned field of the receiver that is currently moved out or leased. Restore the field or end the lease before the call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("receiver", SlotKind.Name), new Slot("action", SlotKind.Enum), new Slot("field", SlotKind.Name), new Slot("state", SlotKind.Enum)]);

    public static readonly MistDiagnostic OwnedAbstract = new(
        DiagnosticNumber.Mint("MIST0236"),
        Title: "Owned abstract type",
        Template: "The 'owned' modifier cannot be applied to abstract type '{type}'.",
        Description: "An abstract type does not own a concrete graph of storage, so 'owned' has nothing to govern there. Apply the modifier to the concrete class or struct instead.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic OwnedFieldType = new(
        DiagnosticNumber.Mint("MIST0237"),
        Title: "Owned type field not ownable",
        Template: "{kind} '{member}' of owned type '{type}' has type '{memberType}', {reason}. Every field of an owned type must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine', so that the owned type owns its whole graph.",
        Description: "An owned type must own its whole graph, so every field must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine', judged from the standing the field type's own declaration settled. A linear or affine type follows the same rule. Declare the field's type 'owned', or give the field a type that cannot change.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("memberType", SlotKind.Type), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic ConflictingDiscipline = new(
        DiagnosticNumber.Mint("MIST0239"),
        Title: "Conflicting disciplines",
        Template: "'{member}' cannot be both {discipline} and 'owned': {reason}.",
        Description: "A declaration combines 'owned' with another discipline whose rules cannot both hold at once. Keep the one discipline the type is meant to have.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("discipline", SlotKind.Enum), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic FieldDisciplineContainment = new(
        DiagnosticNumber.Mint("MIST0240"),
        Title: "Field discipline containment",
        Template: "Type '{type}' ({discipline}) cannot contain {fieldDiscipline} field '{field}': {reason}.",
        Description: "A type may contain fields only of disciplines it can enforce, and this field's discipline is stronger than its container's, which may have none. Move the field to a type of a matching discipline, or change the container's discipline.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("fieldDiscipline", SlotKind.Enum), new Slot("field", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic FieldTypeParameterUnconstrained = new(
        DiagnosticNumber.Mint("MIST0241"),
        Title: "Unconstrained type parameter field",
        Template: "{discipline} type '{type}' contains field '{field}' of unconstrained type parameter '{parameter}'. Add a substructural constraint, such as 'where {parameter} : {required}'.",
        Description: "A disciplined type contains a field whose type parameter has no substructural constraint, so an argument could carry a discipline the container cannot enforce. Add a constraint such as 'where T : affine' matching the container.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("field", SlotKind.Name), new Slot("parameter", SlotKind.Name), new Slot("required", SlotKind.Enum)]);

    public static readonly MistDiagnostic ArrayElementDiscipline = new(
        DiagnosticNumber.Mint("MIST0458"),
        Title: "Disciplined array element",
        Template: "An array cannot hold {discipline} elements of type '{type}': an array has no substructural discipline and cannot guarantee its elements' drops.",
        Description: "An array is a container with no discipline and no drop of its own, so it can neither guarantee a linear element its single drop nor keep an affine element to one holder. Manage the disciplined values individually, or hold them in a container whose discipline enforces their rules.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic RefOnClass = new(
        DiagnosticNumber.Mint("MIST0242"),
        Title: "Ref modifier on class",
        Template: "The 'ref' modifier is only valid on struct declarations; '{type}' is a class.",
        Description: "Only structs can be confined to the stack, so 'ref' has no meaning on a class declaration. Remove the modifier, or declare the type as a struct.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructField = new(
        DiagnosticNumber.Mint("MIST0243"),
        Title: "Ref struct field in non-ref type",
        Template: "Ref struct '{type}' cannot be a field of '{container}', which is not a ref struct.",
        Description: "A ref struct must stay on the stack, and storing it in a field of an ordinary type would let it live on the heap. Make the containing type a ref struct, or store a non-ref value.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("container", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructTypeArgument = new(
        DiagnosticNumber.Mint("MIST0244"),
        Title: "Ref struct as type argument",
        Template: "Ref struct '{type}' cannot be a type argument.",
        Description: "Generic instantiations may place their type arguments on the heap, which a ref struct cannot survive. Use a non-ref type, or write a specialized non-generic type.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructProperty = new(
        DiagnosticNumber.Mint("MIST0245"),
        Title: "Ref struct property in non-ref type",
        Template: "Ref struct '{type}' cannot be a property of '{container}', which is not a ref struct.",
        Description: "A property backed by a ref struct in a type that is not a ref struct could escape the stack. Make the containing type a ref struct, or expose a non-ref value.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("container", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructStaticStorage = new(
        DiagnosticNumber.Mint("MIST0246"),
        Title: "Ref struct in static storage",
        Template: "Ref struct '{type}' cannot be stored statically in '{container}': static storage lives on the heap.",
        Description: "Static storage lives on the heap for the program's lifetime, and a ref struct is confined to the stack. Store a non-ref type statically, or create the ref struct locally where it is used.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("container", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructUnionConstituent = new(
        DiagnosticNumber.Mint("MIST0247"),
        Title: "Ref struct in union",
        Template: "Ref struct '{type}' cannot be a union constituent: a union value can be boxed, and a ref struct cannot leave the stack.",
        Description: "A union value may be boxed, which would move a ref struct constituent to the heap. Remove the ref struct from the union, or use a non-ref wrapper.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructOptional = new(
        DiagnosticNumber.Mint("MIST0248"),
        Title: "Optional ref struct",
        Template: "Ref struct '{type}' cannot be optional: an optional value can be boxed, and a ref struct cannot leave the stack.",
        Description: "An optional may be boxed, so a ref struct cannot be the value it wraps. Use a non-ref type, or signal absence another way such as an empty span.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic RefStructElement = new(
        DiagnosticNumber.Mint("MIST0249"),
        Title: "Ref struct as element",
        Template: "Ref struct '{type}' cannot be {position}: {reason}.",
        Description: "The ref struct is used as an element of a collection or sequence type whose storage can leave the stack. Use a stack span of the ref struct, or a non-ref element type.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("position", SlotKind.Enum), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic RefStructBoxed = new(
        DiagnosticNumber.Mint("MIST0250"),
        Title: "Ref struct boxed by conversion",
        Template: "Ref struct '{source}' cannot be converted to '{target}': the conversion would box it, and a ref struct cannot leave the stack.",
        Description: "Converting a ref struct to this type would box it onto the heap, which a stack-confined value cannot allow. Keep the value in its ref struct type, or convert a copy of the data it refers to.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("source", SlotKind.Type), new Slot("target", SlotKind.Type)]);

    public static readonly MistDiagnostic FieldAssignedInReadonlyMember = new(
        DiagnosticNumber.Mint("MIST0251"),
        Title: "Field assigned in readonly member",
        Template: "Cannot assign to field '{field}' within readonly member '{member}'.",
        Description: "A readonly member promises not to mutate its instance, and its body writes a field. Remove the write, or drop the readonly modifier from the member.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("member", SlotKind.Name)]);

    public static readonly MistDiagnostic FieldAssignedOnReadonlyParameter = new(
        DiagnosticNumber.Mint("MIST0252"),
        Title: "Field assigned on readonly parameter",
        Template: "Cannot assign to field '{field}' of {receiver}.",
        Description: "The parameter is passed readonly, so the fields of the value it names cannot be written. Take the parameter mutably, or copy the value before modifying it.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("receiver", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyParameterCallsMutable = new(
        DiagnosticNumber.Mint("MIST0253"),
        Title: "Mutating call on readonly parameter",
        Template: "Cannot call '{member}' on {receiver}: it is not readonly.",
        Description: "A readonly parameter may only invoke members that are themselves readonly, and the called member is not. Call a readonly member, or take the parameter mutably.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("receiver", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyParameterSetsProperty = new(
        DiagnosticNumber.Mint("MIST0254"),
        Title: "Property set on readonly parameter",
        Template: "Cannot set '{member}' on {receiver}: a readonly parameter admits no setter.",
        Description: "Setting a property runs a setter that mutates the instance, which a readonly parameter forbids. Take the parameter mutably, or set the property on a copy.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("receiver", SlotKind.Name)]);

    public static readonly MistDiagnostic FieldAssignedInReadonlyBlock = new(
        DiagnosticNumber.Mint("MIST0255"),
        Title: "Field assigned in readonly block",
        Template: "Cannot assign to field '{field}' inside a readonly block, which admits no field write and suspends a constructor's privilege to make one.",
        Description: "Inside a readonly block no field may be written, even in a constructor that could otherwise assign freely. Move the assignment outside the block.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyContextWritesThroughIndex = new(
        DiagnosticNumber.Mint("MIST0256"),
        Title: "Index write in readonly context",
        Template: "Cannot write through an index into '{receiver}' from readonly {scope}: a readonly context mutates nothing the value reaches.",
        Description: "A readonly context must leave everything reachable from the value untouched, and an indexed assignment into it mutates reachable storage. Perform the write outside the readonly context, or on an owned copy.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("receiver", SlotKind.Name), new Slot("scope", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyContextCallsMutable = new(
        DiagnosticNumber.Mint("MIST0257"),
        Title: "Mutating call in readonly context",
        Template: "Cannot call '{member}' from readonly {scope}: it is not readonly. A non-readonly call requires a local member on an owned receiver.",
        Description: "A readonly context may call non-readonly members only on receivers it owns locally, and this receiver is not one. Call a readonly member, or make the receiver a local owned value.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("scope", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyContextFormatsMutable = new(
        DiagnosticNumber.Mint("MIST0258"),
        Title: "Formatting mutable type in readonly context",
        Template: "Cannot use '{argument}' as type argument '{parameter}': readonly {scope} formats it, and the 'ToString' of '{type}' is not readonly.",
        Description: "Formatting runs the type argument's 'ToString', which in this case is not readonly and so cannot run inside a readonly context. Mark that 'ToString' readonly, or format outside the context.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("argument", SlotKind.Type), new Slot("parameter", SlotKind.Name), new Slot("scope", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic ReadonlyContextSetsProperty = new(
        DiagnosticNumber.Mint("MIST0259"),
        Title: "Property set in readonly context",
        Template: "Cannot set '{member}' from readonly {scope}: a readonly context calls no setter.",
        Description: "Running a setter mutates its instance, which a readonly context forbids. Move the assignment outside the context, or set the property on an owned local.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("scope", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyContextAllocatesMutable = new(
        DiagnosticNumber.Mint("MIST0260"),
        Title: "Allocation in readonly context",
        Template: "Cannot allocate '{type}' from readonly {scope}: its constructor is not readonly.",
        Description: "Constructing the type runs a constructor that is not readonly, so the allocation cannot happen inside a readonly context. Mark the constructor readonly, or allocate outside the context.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("scope", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyContextWritesThroughRef = new(
        DiagnosticNumber.Mint("MIST0261"),
        Title: "Ref write in readonly context",
        Template: "Cannot write through '{reference}' from readonly {scope}: it aliases storage outside what the context owns, and a readonly context writes nothing external.",
        Description: "The reference aliases storage the readonly context does not own, and writing through it would mutate something external. Write through the reference outside the context, or operate on an owned local.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("reference", SlotKind.Name), new Slot("scope", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyFieldAssigned = new(
        DiagnosticNumber.Mint("MIST0262"),
        Title: "Readonly field assigned",
        Template: "Cannot assign to readonly field '{field}' outside a constructor of '{type}'.",
        Description: "A readonly field is assigned only while its declaring type is being constructed, and this write is elsewhere. Move the assignment into a constructor or initializer, or remove 'readonly' from the field.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic OwnedReturnNotOwned = new(
        DiagnosticNumber.Mint("MIST0263"),
        Title: "Returned value not owned",
        Template: "'{member}' returns owned but this value is not: {reason}. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.",
        Description: "The member promises an owned result, meaning nothing else holds it, and the returned expression does not qualify. Return a fresh construction, a clone, a move from an owned binding, a call returning owned, or a value of an immutable type.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic OwnedSourceNotOwned = new(
        DiagnosticNumber.Mint("MIST0264"),
        Title: "Moved value not owned",
        Template: "Cannot move this value into {destination}: {reason}. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.",
        Description: "An owned destination may receive only a value nothing else holds, and the source expression could be aliased. Clone the value, construct a fresh one, or move it from an owned binding.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("destination", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic NotClonable = new(
        DiagnosticNumber.Mint("MIST0506"),
        Title: "Type cannot be cloned",
        Template: "Cannot clone this '{type}': {reason}.",
        Description: "The compiler supplies a 'Clone()' only for a type whose every field it can copy without a decision from the author, and this instantiation has a field that does not qualify. Declare the field's type owned, and the type that holds it, give the type a 'Clone()' of its own, or clone an instantiation whose arguments can be copied.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic StackSpanReturned = new(
        DiagnosticNumber.Mint("MIST0265"),
        Title: "Stack span returned",
        Template: "This '{type}' refers to {origin}, so it cannot be returned: it would outlive its stack frame.",
        Description: "The span refers to stack memory of the current frame and would dangle once the frame returns. Return a heap-backed span or a copy of the data instead.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("origin", SlotKind.Name)]);

    public static readonly MistDiagnostic StackSpanStored = new(
        DiagnosticNumber.Mint("MIST0266"),
        Title: "Stack span stored",
        Template: "This '{type}' refers to {origin}, so it cannot be stored in {destination}: {reason}.",
        Description: "The span refers to stack memory and the storage it is being written to outlives the current frame. Copy the data to heap storage, or keep the span in a local.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("origin", SlotKind.Name), new Slot("destination", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic StackSpanPassed = new(
        DiagnosticNumber.Mint("MIST0267"),
        Title: "Stack span passed with sink",
        Template: "This '{type}' refers to {origin}, so it cannot be passed to '{member}' alongside {sink}, which '{member}' could store it in: {reason}.",
        Description: "The span refers to stack memory and is passed alongside an argument through which the callee could store it, so the callee might make the span outlive its frame. Pass a heap-backed span, or do not pass the storage target in the same call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("origin", SlotKind.Name), new Slot("member", SlotKind.Name), new Slot("sink", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic RefReturnEscapes = new(
        DiagnosticNumber.Mint("MIST0268"),
        Title: "Ref return escapes frame",
        Template: "Cannot return {value} by reference: it refers to {origin}, which does not outlive the call.",
        Description: "The reference points at storage that ends with the call, so returning it by reference would leave the caller with a dangling reference. Return the value by copy, or reference storage that outlives the call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("origin", SlotKind.Name)]);

    public static readonly MistDiagnostic CapturedBinding = new(
        DiagnosticNumber.Mint("MIST0269"),
        Title: "Disciplined binding captured",
        Template: "Cannot capture {discipline} variable '{variable}' in a {closure}: {reason}.",
        Description: "A lambda or local function captures a binding whose discipline, such as owned or ref, cannot be enforced across the capture. Pass the value as a parameter, clone it, or avoid the capture.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("discipline", SlotKind.Enum), new Slot("variable", SlotKind.Name), new Slot("closure", SlotKind.Enum), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic InstalledValueConsumed = new(
        DiagnosticNumber.Mint("MIST0479"),
        Title: "Installed value consumed",
        Template: "Cannot {action} '{variable}' {standing}.",
        Description: "A with scope owns an owned value it installs that is not a lease, and releases it when the scope ends if its type has a Drop(). So that value may not be dropped, moved to an owned destination, returned, or otherwise consumed inside the scope, and after the scope it has been released. A member's own 'with' clause binding is such a value too: the caller's with scope installed it and still owns it, so the member may read and lend it but not move, drop or replace it. Use it without consuming it, lend it, or install a clone or a lease of it instead.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("variable", SlotKind.Name), new Slot("standing", SlotKind.Text)]);

    public static readonly MistDiagnostic OwnedValueShared = new(
        DiagnosticNumber.Mint("MIST0486"),
        Title: "Owned value handed out shared",
        Template: "Cannot hand {value}, an owned value of type '{type}', to '{destination}': there it would be a shared reference, and an owned value has exactly one holder.",
        Description: "A value of an owned type that is not a copyable value has one holder at a time, so it cannot be bound, stored, passed, returned or captured where a reference with no ownership tier is expected: an interface or other abstract type, 'unknown', a function type, an unconstrained type parameter, an anonymous object, or 'this' inside a default implementation or an extension of such a type. Use the owned type itself with a tier, generic code constrained 'owned', or a member the owned type declares. A 'Clone()' is an owned value too, so it is refused at the same place. The refused hand-out leaves the value where it was.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("destination", SlotKind.Type)]);

    public static readonly MistDiagnostic UnprovenOwnedValue = new(
        DiagnosticNumber.Mint("MIST0566"),
        Title: "Owned value from an unproven source",
        Template: "Cannot narrow {value} of type '{from}' to the owned value type '{to}': a value of '{from}' may have other holders, so nothing proves the result owned.",
        Description: "A value of an ordinary type, such as an interface, 'unknown' or an unconstrained type parameter, is a shared reference that any number of places may reach. A cast, an 'as' or a type pattern that narrows it to an owned value type would make one of those references look like the value's one owner. Keep owned values in owned places from their creation, and test or convert the owned value itself.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("from", SlotKind.Type), new Slot("to", SlotKind.Type)]);

    public static readonly MistDiagnostic TupleDisciplineGap = new(
        DiagnosticNumber.Mint("MIST0567"),
        Title: "Tuple holding a disciplined value",
        Template: "Cannot hold a value whose discipline is {discipline} in {holder} of tuple type '{type}': a tuple carries no discipline of its own, so the value would be neither tracked nor dropped as its discipline requires.",
        Description: "A linear, affine or relevant value must be tracked and dropped as its discipline says, and a tuple carries no discipline of its own, so a tuple holding such a value would lose it. Take the tuple apart where it is written, as in 'var (n, t) = (3, new Ticket(3));', or hold the value in a field of an owned, linear or affine class. Tuples do not yet carry their members' disciplines.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("holder", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("discipline", SlotKind.Enum)]);

    public static readonly MistDiagnostic LeaseOfUnownedValue = new(
        DiagnosticNumber.Mint("MIST0568"),
        Title: "Lease of a value nothing owns",
        Template: "Cannot give {tier} '{variable}' {value}: a lease refers to a value its owner keeps, and nothing owns this one, so it would never be dropped or given back.",
        Description: "A borrowed or frozen binding refers to an owned value without owning it. A fresh value, such as a construction, a clone, 'default', a call returning owned or the old value a replace yields, and an element of a tuple that a deconstruction consumes, have no owner but the place they are put, so a lease cannot hold them. Declare the binding owned, or give the value an owned binding first and lend that.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("tier", SlotKind.Enum), new Slot("variable", SlotKind.Name), new Slot("value", SlotKind.Name)]);

    public static readonly MistDiagnostic NoTierFits = new(
        DiagnosticNumber.Mint("MIST0569"),
        Title: "No tier fits a local",
        Template: "No ownership tier fits local '{variable}': {reason}.",
        Description: "A local of an owned value type declared with no tier takes the first of owned, borrowed, frozen and readonly ref that its value can grant and its uses allow, and is never a shared reference. When none fits, the first use that readonly ref cannot serve is refused; when its value comes from a source that proves no owner, such as an untiered context binding or a construction whose constructor lets 'this' escape, the local is refused at its initializer. Declare the local with the tier it needs, give it a value that grants that tier, or use the place the value comes from directly.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variable", SlotKind.Name), new Slot("reason", SlotKind.Name)]);

    public static readonly MistDiagnostic LentConstructionNotFresh = new(
        DiagnosticNumber.Mint("MIST0507"),
        Title: "Lent construction not fresh",
        Template: "Cannot lend this value as {tier} to '{target}': it is neither fresh, moved from an owned binding, nor of a type that cannot change, because the constructor of '{type}' lets 'this' escape. A {tier} lend needs exclusive access, which only an owned binding, an owned field through an owned parent, a construction that keeps 'this' private, or a call returning owned can give.",
        Description: "A borrowed or frozen lend promises the recipient exclusive access, and a construction gives that only when its constructor chain keeps 'this' private. This constructor stores or hands out 'this', so something else may already reach the new object. Make the constructor keep 'this' private, or hold the object as a shared reference and lend it readonly ref.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("tier", SlotKind.Enum), new Slot("target", SlotKind.Name), new Slot("type", SlotKind.Type)],
        Related: [IncompatibleLend.Number, OwnedSourceNotOwned.Number]);

    public static readonly MistDiagnostic LentReferenceEscapes = new(
        DiagnosticNumber.Mint("MIST0508"),
        Title: "Lent reference escapes",
        Template: "Cannot {action} {tier} '{variable}' {destination}: a {tier} reference is lent only until the scope it was given to ends, so it cannot be stored, returned or passed where it could be kept.",
        Description: "A borrowed, frozen or readonly ref binding is non-storable: its lender gets full access back when the lend ends, so the reference may not reach a field, a collection element, a return or a shared-reference parameter, and may be lent on only to a parameter of the same tier or a weaker one. Lend it on, read what you need out of it, or clone it into an owned destination.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("tier", SlotKind.Enum), new Slot("variable", SlotKind.Name), new Slot("destination", SlotKind.Name)],
        Related: [IncompatibleLend.Number, CapturedBinding.Number]);

    public static readonly MistDiagnostic OwnedPassedByRef = new(
        DiagnosticNumber.Mint("MIST0509"),
        Title: "Owned value passed by bare ref",
        Template: "Cannot pass {kind} '{name}' to bare ref parameter '{parameter}': a bare 'ref' carries no ownership, so the callee could keep the object or store a shared one in its place, and the object would gain a holder no tier accounts for. {remedy}",
        Description: "An owned binding, an owned field and a local of an owned type with no tier are each their value's sole owner, a borrowed or frozen lease stands for that owner, and a bare 'ref' parameter, a projected CLR 'ref' or 'out' included, promises nothing about ownership: the callee may keep the object or write a shared one back. Only a copyable value may be passed by bare 'ref': one whose type cannot change, is neither linear nor affine and has no 'Drop()'. Lend the value as 'borrowed' to change it in place or as 'borrowed ref' to let the callee leave another value in its slot, or move it to an 'owned' parameter and receive its replacement from an 'owned' return. A lease has no location of its own to lend, so it is lent on at its own tier or a weaker one, and a field or a 'borrowed ref' slot is never moved out. A generic parameter takes an owned value once its type parameter is constrained 'owned', 'affine' or 'linear'. A .NET member's parameter cannot be changed, so write a Mist member that does the same through a 'borrowed ref' parameter, and call it instead.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("name", SlotKind.Name), new Slot("parameter", SlotKind.Name), new Slot("remedy", SlotKind.Text)],
        Related: [IncompatibleLend.Number]);

    public static readonly MistDiagnostic StaticOwnedField = new(
        DiagnosticNumber.Mint("MIST0510"),
        Title: "Static field owned",
        Template: "Static field '{field}' of '{type}' cannot be marked 'owned' or hold an owned value: a static field is reachable from everywhere, so its value would be shared.",
        Description: "An owned value has exactly one owner, and a static field is reachable from every member of the program, so whatever it holds is shared. A static field can neither be marked 'owned' nor have a type whose values are owned. Make the field an instance field of an owned type, or give it a type that cannot change.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic OwnedValueInOrdinaryType = new(
        DiagnosticNumber.Mint("MIST0531"),
        Title: "Owned value in ordinary type",
        Template: "Field '{field}' of '{type}' has owned value type '{fieldType}', but '{type}' is not an owned type, and an ordinary type holds no owned value. {remedy}",
        Description: "An owned field reached through a parent that is not itself owned can be aliased through that parent, so only an owned type may hold an owned value. Where the holding type and its base classes are Mist classes or structs that are not relevant, declare them 'owned', 'linear' or 'affine'; otherwise give the field a type whose values are not owned.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("fieldType", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic OwnedCompositeMember = new(
        DiagnosticNumber.Mint("MIST0532"),
        Title: "Owned composite member not ownable",
        Template: "This {kind} has owned value member '{owned}', so it is owned, and its member '{member}' {reason}. Every other member of an owned union or tuple must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine'.",
        Description: "A union or tuple with an owned value among its members is owned, so it must own everything it holds, as an owned type's fields must. Give the other member a type that is owned or cannot change, or keep the owned value apart from it.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("owned", SlotKind.Type), new Slot("member", SlotKind.Type), new Slot("reason", SlotKind.Name)]);
}