using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Safety;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder(Representation representation)
{
    private readonly Dictionary<LoweredLocal, CsLocal> locals = [];
    public static CsProgram Build(WaitSafeProgram safe, IReadOnlyDictionary<DeclaredType, string> sources)
    {
        var layout = safe.Representation;
        var builder = new TreeBuilder(layout);
        var program = layout.Analysis.Program;
        var main = program.Entry is { } entry ? (CsNamed)layout.Signatures[entry].Owner : null;
        var definitions = new HashSet<DeclaredType>();
        var files = program.Declarations
            .Where(type => layout.Types[type.Type] is not CsConstructed || definitions.Add(type.Declaration))
            .SelectMany(type => builder.FilesOf(type).Select(file =>
            {
                var root = type.Declaration;
                while(root.DeclaringType is DeclaredType parent)
                {
                    root = parent;
                }

                return sources.TryGetValue(root, out var path) ? file with { Origin = file.Origin with { SourcePath = path } } : file;
            })).ToList();
        var exchanges = program.Supplied.Select(item => layout.Signatures[item.Key]).Where(signature => signature.ExchangeBridge).ToArray();
        if(exchanges.Length > 0)
        {
            files.Add(builder.ExchangeFile(exchanges));
        }

        if(builder.invariantMethods.Count > 0)
        {
            files.Add(builder.TextFile());
        }

        if(builder.patterns.Count > 0)
        {
            files.Add(builder.PatternFile());
        }

        if(builder.contexts.Count > 0)
        {
            files.Add(builder.ContextFile());
        }

        return new CsProgram(main, [.. files, .. builder.stores, .. layout.Carriers.Values.OrderBy(carrier => carrier.Type.Name, StringComparer.Ordinal).Select(CarrierFile)]);
    }

    private IEnumerable<CsFile> FilesOf(ClosedType type)
    {
        if(type.IsView)
        {
            var owner = (CsNamed)representation.Types[type.Type];
            var slots = type.Signatures.OrderBy(slot => slot.Signature.Key.DeclarationOrder).Select(slot => new CsMethod(Accessibility.Public, representation.Signatures[slot.Signature.Key],
                Parameters(representation.Signatures[slot.Signature.Key]), null, new CsBlock([]),
                Getter: slot.Signature.Key.Declaration is MemberBody { Origin: Property }, Bodyless: true));
            var access = representation.Layouts[type.Type].Access;
            var view = new CsDeclaration(owner, access, CsKind.Interface, false, false, [], [], [.. slots, .. ViewFields(type, null)]);
            yield return new CsFile(FacadeTypeSelection.OriginOf(type.Declaration.Assembly), view);
            if(!type.InstantiatedView)
            {
                yield break;
            }
        }

        yield return FileOf(type);
    }

    private CsType InstanceType(IMistType type)
    {
        return representation.Layouts.GetValueOrDefault(type)?.Instance ?? representation.Types[type];
    }

    private CsFile FileOf(ClosedType type)
    {
        var declared = type.Declaration;
        var layout = representation.Layouts[type.Type];
        if(type.Companion)
        {
            var host = (CsNamed)representation.Signatures[type.Members[0].Signature.Key].Owner;
            var helpers = type.Members.OrderBy(member => member.Signature.Key.DeclarationOrder).Select(member => MethodOf(member, type.Overrides));
            return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(host, Accessibility.Internal, CsKind.Class, true, false, [], [], [.. helpers]));
        }

        if(declared is EnumType enumeration)
        {
            var file = EnumFile(type, enumeration, layout);
            return file with { Declaration = file.Declaration with { Attributes = layout.Attributes } };
        }

        var modifiers = ((MemberType)declared).Modifiers;
        if(representation.Types[type.Type] is CsConstructed generic)
        {
            var empty = new CsDeclaration(generic.Definition, modifiers.Accessibility, CsKind.Class, false, modifiers.IsSealed, [], [], [])
            {
                Arity = generic.Arguments.Length,
            };
            return new CsFile(FacadeTypeSelection.OriginOf(declared.Assembly), empty);
        }

        var dynamicSlots = ValueClosings.Fields(type.Type).Any();
        if(representation.Stores.ContainsKey((CsNamed)representation.Types[type.Type]))
        {
            stores.Add(StoreFile(type));
        }

        var fields = type.Fields.Where(field => !dynamicSlots || !field.Declaration.Modifiers.IsStatic).Select(field => new CsField(layout.Fields[field.Declaration].Access,
            field.Declaration.Modifiers.IsStatic, layout.Fields[field.Declaration].Readonly,
            layout.Fields[field.Declaration].Type, field.Declaration.Name,
            !dynamicSlots && field.Initializer is { } key ? new CsCall(Target(key, null), []) : EnumInitializer(field.Type))
        {
            Property = layout.Stored(field.Declaration),
            Attributes = CsAttribute.Project(field.Declaration.DeclaredAttributesList, source => representation.Types[source]),
        });
        var owner = (CsNamed)InstanceType(type.Type);
        var bodies = type.Members.Where(member => member.Signature.Key.Declaration is not Constructor { Modifiers.IsStatic: true }
                && representation.Signatures[member.Signature.Key].SharedReader is null)
            .Select(member => (member.Signature.Key, Method: MethodOf(member, type.Overrides)))
            .Concat(type.Bodyless.Select(item => (item.Signature.Key, Method: SignatureOf(item))))
            .OrderBy(item => item.Key.DeclarationOrder).ToArray();
        var setters = bodies.Where(item => item.Key.Declaration is MemberBody { SetterFor: not null }).ToDictionary(item => item.Key, item => item.Method);
        var methods = bodies.SelectMany(item => Surface(layout, item.Key, item.Method,
                item.Method.Signature.Accessor?.SetterKey is { } setter ? setters.GetValueOrDefault(setter) : null))
            .Concat(fields.Where(field => field.Property is { Automatic: true, Storage: { } name } && name != field.Name)
                .Select(field => StoredProperty(owner, field, field.Property!, field.Property!.Storage!)))
            .Concat(type.Fields.Where(field => representation.Transfers.ContainsKey(field.Declaration))
                .Select(field => TransferProperty(owner, field)))
            .Concat(layout.Forwarders.SelectMany(Forwarders)).Concat(layout.Conversions.Select(conversion => ConvertToBase(owner, conversion, layout)));
        var storage = fields.ToImmutableArray();
        var initialized = storage.Any(field => !field.Static && field.Initial is not null);
        if(((layout.Kind == CsKind.Class && !layout.Constructors.IsEmpty) || (layout.Kind == CsKind.Struct && initialized))
            && !type.Members.Any(member => member.Signature.Key.Declaration is Constructor { Modifiers.IsStatic: false }))
        {
            methods = methods.Append(new CsMethod(Accessibility.Public,
                new CsSignature(owner, owner.Name, null, false, []), [], null, new CsBlock([])));
        }

        if(!layout.Constructors.IsEmpty)
        {
            if(initialized)
            {
                var initial = storage.Where(field => !field.Static && field.Initial is not null)
                    .Select(field => new CsAssign(new CsMember(new CsThis(), field.Property?.Storage ?? field.Name), field.Initial!)).ToArray();
                methods = methods.Select(method => InitializeInstance(method, initial));
                storage = [.. storage.Select(field => field.Static ? field : field with { Initial = null })];
            }

            var byName = storage.ToDictionary(field => field.Name);
            methods = methods.Concat(layout.Constructors.Select(shape => StorageMethod(shape, byName)));
        }

        if(layout.Backing is { } backing)
        {
            methods = methods.Append(WrapperConstructor(owner, backing, fields.Single().Type)).Append(WrapperText(owner, backing));
        }
        else if(dynamicSlots && layout.Kind == CsKind.Struct && type.Type is ConstructedType closing
            && !type.Members.Any(member => member.Signature.Key.Declaration is { Name: "ToString", ParametersList.Count: 0 }))
        {
            var text = ClosingText(closing, argument => representation.Types[argument]);
            methods = methods.Append(new CsMethod(Accessibility.Public, new CsSignature(owner, "ToString", TextType, false, []),
                [], null, new CsBlock([new CsReturn(text)]), Override: true));
        }

        if(type.InstantiatedView)
        {
            methods = methods.Concat(ViewFields(type, owner));
        }

        methods = methods.Concat(type.Views.SelectMany(view => ViewFields(view, owner)));
        var access = representation.Layouts[type.Type].Access;
        var declaration = new CsDeclaration(owner, access, layout.Kind, modifiers.IsStatic, modifiers.IsSealed,
            layout.Contracts, storage, [.. methods])
        { Attributes = layout.Attributes, Readonly = layout.Readonly };
        return new CsFile(FacadeTypeSelection.OriginOf(declared.Assembly), layout.Regions.IsEmpty ? declaration : Pack(declaration, layout));
    }

    internal static bool SealedOverride(Method method, bool overrides)
    {
        return overrides && method.Modifiers.IsSealed;
    }

    private CsMethod MethodOf(ClosedMember member, ImmutableDictionary<object, object> overrides)
    {
        var method = member.Signature.Key.Declaration;
        var signature = representation.Signatures[member.Signature.Key];
        var layout = representation.Layouts[member.Signature.Key.Owner];
        var isOverride = method.IsDerivedClone ? layout.CloneOverride : signature.ObjectOverride || overrides.ContainsKey(method is MemberBody body ? body.Origin : method);
        var parameters = new List<CsLocal>();
        if(signature.Static && member.Body.Self is { } self)
        {
            var receiver = new CsLocal("receiver", signature.Parameters[0], false);
            locals.Add(self, receiver);
            parameters.Add(receiver);
        }

        parameters.AddRange(member.Body.Parameters.Select(Local));
        var bodyTree = MemberBlock(member.Body, signature.Blocks, signature.Readonly || layout.Readonly);
        return new CsMethod(signature.Access, signature, [.. parameters], null,
            bodyTree, signature.Parameters.IsEmpty && method is MemberBody { Origin: Property, DeclaringBlock: null },
            Override: isOverride)
        {
            ParameterAttributes = ParameterAttributes(method, source => representation.Types[source], signature.Static && member.Body.Self is not null),
            Virtual = method.IsDerivedClone && !isOverride && layout.CloneVirtual,
            Sealed = SealedOverride(method, isOverride),
        };
    }

    private CsBlock MemberBlock(LoweredBody body, bool blocks, bool readOnly = false)
    {
        if(!CapturesOwnStorage(body))
        {
            return Block(body.Block, blocks);
        }

        var self = body.Self!;
        if(Representation.Holds(self.Type) == Held.OnStackOnly)
        {
            throw new UnsupportedConstructException("capture of a stack-only receiver");
        }

        var shared = new CsLocal("receiver", representation.Types[self.Type], false);
        locals.Add(self, shared);
        if(readOnly)
        {
            return new CsBlock([new CsDeclarationStatement(shared, new CsThis()), .. Block(body.Block, blocks).Statements]);
        }

        var restore = new CsBlock([new CsAssign(new CsThis(), new CsVariable(shared))]);
        return new CsBlock([new CsDeclarationStatement(shared, new CsThis()), new CsTry(Block(body.Block, blocks), restore)]);
    }

    internal static bool CapturesOwnStorage(LoweredBody body)
    {
        return body.Self is { } self && Representation.Holds(self.Type) != Held.ByReference && Captures(body.Block, self);
    }

    private static bool Captures(LoweredBlock block, LoweredLocal local)
    {
        return StepWalk.Functions(block).Any(function => function.Captures.Contains(local) || Captures(function.Block, local));
    }

    private CsLocal Local(LoweredLocal local)
    {
        if(!locals.TryGetValue(local, out var variable))
        {
            variable = local.Kind == LoweredLocalKind.Parameter
                ? ParameterLocal(local.Name, Representation.Stored(representation.Types[local.Type]), local.Passing,
                    [.. ProgramFacts.LentParts(local.Origin as Parameter, local.Type).Select(part => representation.Types[part])], Representation.Holds(local.Type))
                : new CsLocal(local.Name, Representation.Stored(representation.Types[local.Type]),
                    local.Kind == LoweredLocalKind.Temporary && local.Passing == ArgumentPassing.Value)
                { Passing = local.Passing, Scoped = local.Scoped || (local.PatternBinding && Representation.Holds(local.Type) == Held.OnStackOnly), Storage = Representation.Holds(local.Type) };
            locals.Add(local, variable);
        }

        return variable;
    }

    internal CsBlock Block(LoweredBlock block, bool blocks = false)
    {
        return new CsBlock([.. block.Statements.Select(step => Statement(step, blocks))]);
    }

    private CsStatement Statement(LoweredStatement step, bool blocks)
    {
        return step switch
        {
            LoweredBlock block => Block(block, blocks),
            Declare { Initial: null, Local.Passing: ArgumentPassing.Value, Local.Origin: LocalVariable { IsPatternBound: true } } binding =>
                new CsDeclarationStatement(Local(binding.Local), new CsDefault(Local(binding.Local).Type)),
            Declare declaration => new CsDeclarationStatement(Local(declaration.Local), declaration.Initial is null ? null : Expression(declaration.Initial)),
            Store { Rebind: true } store => new CsAssign(Value(store.Target), new CsReference(Value(store.Value), ArgumentPassing.Reference)),
            Store store => Write(store),
            Evaluate { Operation: Call { Target.Declaration: MemberBody { SetterFor: { } member } } setter } when DirectAccess(setter) =>
                new CsAssign(AccessorTarget(setter, member), Value(setter.Arguments[^1].Value)),
            Evaluate evaluate => new CsEvaluate(Expression(evaluate.Operation)),
            Branch branch => new CsIf(Value(branch.Condition), Block(branch.Then, blocks), branch.Otherwise is null ? null : Block(branch.Otherwise, blocks)),
            Loop { FinishOnFailure: true } loop => CompleteLoop(Block(loop.Body, blocks)),
            Loop loop => new CsWhile(new CsLiteral(true, BooleanType), Block(loop.Body, blocks)),
            Break => new CsBreak(),
            Unreachable => new CsThrow(new CsNamed("System.Diagnostics", "UnreachableException")),
            Return { ByReference: true, Value: { } value } => new CsReturn(new CsReference(Value(value), ArgumentPassing.Reference)),
            Return result => new CsReturn(result.Value is null ? null : Value(result.Value)),
            DelegateConstruction chain => new CsDelegation(representation.Signatures[chain.Target], Arguments(chain.Arguments)),
            OnExit held => new CsTry(Block(held.During, blocks), Block(held.Cleanup, blocks)),
            Release release => Block(release.Action, blocks),
            Suspend { Result: null } wait => new CsEvaluate(Wait(wait.Work, blocks)),
            Suspend { Result: { } result } wait => new CsDeclarationStatement(Local(result), Wait(wait.Work, blocks)),
            _ => throw new UnsupportedConstructException($"step {step.GetType().Name}"),
        };
    }

    private static CsNamed TupleInterface => new("System.Runtime.CompilerServices", "ITuple");

    private CsExpression Wait(Operation work, bool blocks)
    {
        var value = OperationValue(work);
        if(work is Call call && representation.Signatures[call.Target].Blocks)
        {
            return value;
        }

        return blocks ? TaskStorage.Complete(value) : TaskStorage.Wait(value);
    }

    private CsExpression Expression(Operation operation)
    {
        var value = OperationValue(operation);
        var function = operation switch
        {
            Invoke { Function: Constant { Kind: ConstantKind.LocalFunction } } => null,
            Invoke invoke => invoke.Function,
            Attempt attempt => attempt.Function,
            _ => null,
        };
        return function is not null && representation.Function(function.Type) is { Waits: true }
            ? TaskStorage.Complete(value) : value;
    }

    private CsExpression OperationValue(Operation operation)
    {
        return operation switch
        {
            Clone { Target: { } target } clone => new CsCall(Target(target, clone.Value), []),
            Clone clone => new CsCast(InstanceType(clone.Type), new CsCall(new CsMember(Value(clone.Value), "MemberwiseClone"), [])),
            Copy copy => Value(copy.Value),
            Read { Place: PayloadPlace payload } => Optional(payload.Optional).Unwrap(Value(payload.Optional)),
            Read read => Value(read.Place),
            Construct { Uninitialized: true } copy => Uninitialized(InstanceType(copy.Type)),
            Construct { StorageFields: { } fields } creation => StorageInstance(creation, fields),
            Construct { Arguments: [var pattern] } creation when TypeClasses.Is(creation.Type, WellKnownTypes.Regex) =>
                CompiledRegex(representation.Types[creation.Type], Value(pattern.Value)),
            Construct { Type: ITupleType } tuple => TupleStorage.Construct(representation.Types[tuple.Type], Arguments(tuple.Arguments)),
            Construct creation => new CsNew(InstanceType(creation.Type), Arguments(creation.Arguments)),
            StorageDefault storage => new CsDefault(representation.Types[storage.Type]),
            MakeFunction made => Lambda(made.Function) with { Quoted = made.Quoted },
            Start started => TaskStorage.Start(Lambda(started.Work)),
            Attempt attempt => Catch(attempt),
            Invoke invoke => FunctionStorage.Call(Value(invoke.Function), Arguments(invoke.Arguments)),
            AllocateArray array => Allocation(array),
            RangeOffset offset => new CsCall(new CsMember(new CsMember(Value(offset.Range), offset.Start ? "Start" : "End"), "GetOffset"),
                [Value(offset.Length)]),
            ArrayLength length => new CsMember(Value(length.Array), "Length"),
            Call { Target.Declaration: MemberBody { Origin: Indexer indexer } } getter when DirectAccess(getter) => AccessorTarget(getter, indexer),
            Call { Target.Declaration: { Modifiers.IsIntrinsic: true, Name: "Of" }, Arguments: [var input] } intrinsic
                when TypeClasses.Is(intrinsic.Target.Owner, WellKnownTypes.Type) =>
                new CsCall(new CsMember(Value(input.Value), "GetType"), []),
            Call
            {
                Target.Declaration:
                {
                    DeclaringBlock: { Assembly.Kind: MistAssemblyKind.Standard, ResolvedReceiverType: UnknownType },
                    Name: "ToString" or "GetHashCode"
                }, Arguments: [var receiver]
            } universal =>
                universal.Target.Declaration.Name == "ToString" ? InvariantText(Value(receiver.Value))
                    : new CsCall(new CsMember(Value(receiver.Value), universal.Target.Declaration.Name), []),
            Call call when call.Target.Declaration.Name is "IsMatch" or "IsFullMatch" && TypeClasses.Is(call.Target.Owner, WellKnownTypes.Regex) => RegexCall(call),
            GetProperty { Receiver: { } regex } get when TypeClasses.Is(get.Target.Owner, WellKnownTypes.Regex) => RegexText(Value(regex)),
            Call call => InvokeMember(call),
            GetProperty get => Target(get.Target, get.Receiver),
            BinaryOperation binary => Binary(binary),
            UnaryOperation { Kind: UnaryOperatorKind.LogicalNot } unary => new CsUnary(CsUnaryKind.Not, Value(unary.Operand)),
            UnaryOperation { Kind: UnaryOperatorKind.BitwiseNot } unary => Narrow(unary.Type, new CsUnary(CsUnaryKind.Complement, Value(unary.Operand))),
            UnaryOperation { Kind: UnaryOperatorKind.Negate } unary => Narrow(unary.Type, new CsUnary(CsUnaryKind.Negate, Value(unary.Operand))),
            Test { Kind: TestKind.Regex, Pattern: { } body } regex => PatternTest(body, Value(regex.Value)),
            Test { Kind: TestKind.Closing, Tested: { } target } probe => HoldsClosing(probe.Value, target),
            Conversion { Kind: ConvertKind.ClosingSlot } slot => ClosingSlot(slot),
            Test { Kind: TestKind.IsTuple } tuple => new CsIs(Value(tuple.Value), TupleInterface),
            Conversion { Kind: ConvertKind.TupleLength } tuple => new CsMember(new CsCast(TupleInterface, Value(tuple.Value)), "Length"),
            Conversion { Kind: ConvertKind.TupleItem, Position: { } index } tuple =>
                new CsElement(new CsCast(TupleInterface, Value(tuple.Value)), new CsLiteral(index, IntegerType)),
            Test { Kind: TestKind.HasProperty, Property: { } name } test =>
                new CsBinary(CsBinaryKind.AndAlso, new CsNotNull(Value(test.Value)), new CsNotNull(PropertyInfo(test.Value, name))),
            Test { Kind: TestKind.Holds or TestKind.IsType, Tested: { } held } test =>
                new CsIs(Boxed(test.Value), representation.Types[held]),
            Test { Kind: TestKind.Entry, Tested: { } entry } test =>
                new CsBinary(CsBinaryKind.Equal, Tag(test.Value), TagOf(test.Entry ?? entry)),
            Conversion { Kind: ConvertKind.PackNumber or ConvertKind.UnpackNumber } packet => PackedCast(packet),
            Conversion { Kind: ConvertKind.EnumValue } payload => EnumPayload(payload),
            Conversion { Kind: ConvertKind.EnumBits } bits => EnumBits(bits),
            Conversion { Kind: ConvertKind.Enter or ConvertKind.Spread or ConvertKind.Success or ConvertKind.Failure } wrap => Wrap(wrap),
            Conversion { Kind: ConvertKind.ResultValue or ConvertKind.Take or ConvertKind.TakeClosing or ConvertKind.Narrow } take => Extract(take),
            Conversion { Kind: ConvertKind.UnitType } => new CsTypeOf(new CsVoid()),
            Conversion { Kind: ConvertKind.ResultTag } result => new CsMember(Value(result.Value), "Success"),
            Test { Kind: TestKind.IsPresent } test => Presence(test.Value),
            Test { Kind: TestKind.IsAbsent } test => new CsUnary(CsUnaryKind.Not, Presence(test.Value)),
            Conversion { Kind: ConvertKind.Present } present => representation.Optionals[TypeClasses.Unaliased(present.Type)].Present(Value(present.Value)),
            Conversion { Kind: ConvertKind.Unwrap } unwrap => Optional(unwrap.Value).Unwrap(Value(unwrap.Value)),
            Conversion { Kind: ConvertKind.Text } text when TypeClasses.Is(text.Value.Type, WellKnownTypes.Regex) => RegexText(Value(text.Value)),
            Conversion { Kind: ConvertKind.Text } text when representation.Types[text.Value.Type] is CsVoid =>
                new CsLiteral("Void", representation.Types[text.Type]),
            Conversion { Kind: ConvertKind.Text } text => InvariantText(Value(text.Value)),
            Conversion { Kind: ConvertKind.AsSpan } view =>
                new CsCall(new CsMember(new CsTypeName(new CsNamed("System", "MemoryExtensions")), "AsSpan"), [Value(view.Value)]),
            Conversion { Kind: ConvertKind.Retype } alias => Retype(alias.Value, alias.Type),
            Conversion { Kind: ConvertKind.Upcast } cast when representation.Types[cast.Type] == ObjectType => Boxed(cast.Value),
            Conversion { Kind: ConvertKind.Widen or ConvertKind.Number or ConvertKind.Upcast } cast =>
                new CsCast(representation.Types[cast.Type], Value(cast.Value)),
            _ => throw new UnsupportedConstructException($"operation {operation.GetType().Name}"),
        };
    }

    private CsNewArray Allocation(AllocateArray array)
    {
        var size = Value(array.Size);
        if(array.OnStack && representation.Types[array.Size.Type] is not CsNamed { Namespace: "System", Name: "Int32" })
        {
            size = new CsCast(IntegerType, size, Checked: true);
        }

        return new CsNewArray(Representation.Stored(representation.Types[array.Element]), size, array.OnStack);
    }

    private static CsExpression Uninitialized(CsType type)
    {
        var runtime = new CsTypeName(new CsNamed("System.Runtime.CompilerServices", "RuntimeHelpers"));
        return new CsCast(type, new CsCall(new CsMember(runtime, "GetUninitializedObject"), [new CsTypeOf(type)]));
    }

    private CsExpression Binary(BinaryOperation operation)
    {
        if(operation.ValueEquality)
        {
            var equal = Equal(Value(operation.Left), Value(operation.Right));
            return operation.Kind == BinaryOperatorKind.NotEqual ? new CsUnary(CsUnaryKind.Not, equal) : equal;
        }

        var wrap = TypeClasses.IsInteger(operation.Type)
            && operation.Kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply;
        var expression = new CsBinary(Operator(operation.Kind), Value(operation.Left), Value(operation.Right), wrap);
        return Narrow(operation.Type, expression);
    }

    private CsExpression Narrow(IMistType type, CsExpression expression)
    {
        var result = representation.Types[type];
        return CsCast.Narrows(result)
            ? new CsCast(result, expression) : expression;
    }

    private CsLambda Lambda(LoweredFunction function)
    {
        CsType? result = null;
        if(function.Origin is Method)
        {
            result = representation.Types[function.Result];
            if(function.Waits)
            {
                result = TaskStorage.Of(result).Type;
            }
        }

        var declaration = function.Origin as Method;
        return new CsLambda([.. function.Parameters.Select(Local)], Block(function.Block), function.Waits, result,
            declaration?.Modifiers.IsRef == true, declaration?.Modifiers.ReturnsReadonlyRef == true);
    }

    private CsCall PropertyInfo(Operand holder, string name)
    {
        var type = new CsCall(new CsMember(Value(holder), "GetType"), []);
        return new CsCall(new CsMember(type, "GetProperty"), [new CsLiteral(name, TextType)]);
    }

    private CsCast PropertyValue(MemberPlace member, string name)
    {
        var read = new CsMember(PropertyInfo(member.Holder, name), "GetValue");
        return new CsCast(Representation.Stored(representation.Types[member.Type]), new CsCall(read, [Value(member.Holder)]));
    }

    private CsExpression Chosen(ChosenPlace chosen)
    {
        var choice = Value(chosen.Choice);
        var place = Value(chosen.Places[^1]);
        for(var i = chosen.Places.Count - 2; i >= 0; i--)
        {
            var picked = new CsBinary(CsBinaryKind.Equal, choice, new CsLiteral(i, IntegerType));
            place = new CsChoose(picked, Value(chosen.Places[i]), place);
        }

        return place;
    }

    private OptionalStorage Optional(Operand operand)
    {
        return representation.Optionals.TryGetValue(TypeClasses.Unaliased(operand.Type), out var storage) ? storage
            : Representation.Holds(operand.Type) == Held.ByReference ? OptionalStorage.Choose(operand.Type, representation.Types[operand.Type])
            : throw new UnsupportedConstructException($"presence check on {operand.Type.Name}");
    }

    private bool DirectAccess(Call call)
    {
        var signature = representation.Signatures[call.Target];
        return signature.External || (signature.Accessor is { } shape
            && (call.Target.Declaration is not MemberBody { SetterFor: not null } || !shape.SetterHelper));
    }

    private CsExpression AccessorTarget(Call call, object member)
    {
        if(member is Indexer)
        {
            return new CsElement(Target(call.Target, call.Receiver).Receiver, Value(call.Arguments[0].Value));
        }

        var property = representation.Signatures[call.Target].Accessor;
        var name = property?.WriteName ?? ((Property)member).Name;
        return Target(call.Target, call.Receiver) with { Name = name };
    }

    private CsMember Target(MethodKey key, Operand? receiver)
    {
        var method = representation.Signatures[key];
        var target = receiver is null ? new CsTypeName(method.Owner) : Value(receiver);
        if(receiver is not null && TypeClasses.NativeContract(key.Owner) && !Defaultability.ClosingComparer.Equals(receiver.Type, key.Owner))
        {
            target = new CsCast(method.Owner, target);
        }
        else if(method.External && Backing(key.Owner) is { } field)
        {
            target = receiver is null ? new CsTypeName(representation.Types[field.Type]) : new CsMember(target, field.Name);
        }

        return new CsMember(target, method.Name) { TypeArguments = method.TypeArguments };
    }

    private ImmutableArray<CsExpression> Arguments(IReadOnlyList<LoweredArgument> arguments, bool supplied = false)
    {
        return [.. arguments.SelectMany(argument => Expand(argument, supplied))];
    }

    private static CsExpression Argument(CsExpression value, ArgumentPassing passing)
    {
        return passing == ArgumentPassing.Value ? value : new CsReference(value, passing);
    }

    private CsExpression Value(Operand operand)
    {
        return operand switch
        {
            Constant { Kind: ConstantKind.TypeObject, Value: IMistType type } => new CsTypeOf(representation.Types[type]),
            Constant { Kind: ConstantKind.LocalFunction, Value: LoweredLocal name } => Reference(name),
            Constant { Kind: ConstantKind.Unit } unit => new CsDefault(Representation.Stored(representation.Types[unit.Type])),
            Constant { Kind: ConstantKind.Absent } absent => new CsDefault(representation.Types[absent.Type]),
            Constant { Value: { } value, Kind: ConstantKind.Value or ConstantKind.SourceText } literal =>
                new CsLiteral(value, representation.Types[literal.Type]),
            LocalValue local => Reference(local.Local),
            LocalPlace place => Reference(place.Local),
            PayloadPlace payload => Optional(payload.Optional).Address(Value(payload.Optional)),
            MemberPlace { Member: LentPart part, Holder: LocalPlace source } => new CsVariable(Local(source.Local).Loans[part.Index]),
            MemberPlace { Property: { } property } member => new CsMember(Value(member.Holder), AccessorLayout.BackingName(property, member.Holder.Type)),
            StaticPlace { Initializing: true } initial => new CsMember(new CsThis(), $"value_{initial.Property?.Name ?? initial.Field!.Name}"),
            StaticPlace { Keys.Count: > 0, Holder: { } holder } keyed =>
                Stored((CsNamed)representation.Types[holder], keyed.Property?.Name ?? keyed.Field!.Name, keyed.Keys.Select(Value)),
            StaticPlace { Member: ContextCell cell } place => ContextValue(cell, place),
            StaticPlace { Property: { } property, Holder: { } owner } => new CsMember(new CsTypeName(representation.Types[owner]), AccessorLayout.BackingName(property, owner)),
            MemberPlace { Member: PropertySubpattern sub } member => PropertyValue(member, sub.MemberName),
            MemberPlace { Holder.Type: AnonymousType, Field: { } field } member => PropertyValue(member, field.Name),
            MemberPlace { Field: { } field, Transfer: true } member when representation.Transfers.TryGetValue(field, out var bridge) =>
                new CsMember(Value(member.Holder), bridge),
            MemberPlace { Field: { } field } member => new CsMember(Value(member.Holder), field.Name),
            StaticPlace { Member: EnumMember member, Holder: { } owner } =>
                new CsMember(new CsTypeName(representation.Types[owner]), member.Name),
            StaticPlace { Field: { } field, Holder: { } holder } => new CsMember(new CsTypeName(representation.Types[holder]), field.Name),
            ElementPlace element => new CsElement(Value(element.Holder), Value(element.Index)),
            ChosenPlace chosen => Chosen(chosen),
            _ => throw new UnsupportedConstructException($"operand {operand.GetType().Name}"),
        };
    }

    private CsExpression Reference(LoweredLocal local)
    {
        return local.Kind == LoweredLocalKind.Self && !locals.ContainsKey(local) ? new CsThis() : new CsVariable(Local(local));
    }

    private static CsBinaryKind Operator(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.LeftShift => CsBinaryKind.LeftShift,
            BinaryOperatorKind.RightShift => CsBinaryKind.RightShift,
            BinaryOperatorKind.BitwiseAnd => CsBinaryKind.BitwiseAnd,
            BinaryOperatorKind.BitwiseOr => CsBinaryKind.BitwiseOr,
            BinaryOperatorKind.ExclusiveOr => CsBinaryKind.ExclusiveOr,
            BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate => CsBinaryKind.Add,
            BinaryOperatorKind.Subtract => CsBinaryKind.Subtract,
            BinaryOperatorKind.Multiply => CsBinaryKind.Multiply,
            BinaryOperatorKind.Divide => CsBinaryKind.Divide,
            BinaryOperatorKind.Modulo => CsBinaryKind.Remainder,
            BinaryOperatorKind.Equal => CsBinaryKind.Equal,
            BinaryOperatorKind.NotEqual => CsBinaryKind.NotEqual,
            BinaryOperatorKind.LessThan => CsBinaryKind.Less,
            BinaryOperatorKind.GreaterThan => CsBinaryKind.Greater,
            BinaryOperatorKind.LessThanOrEqual => CsBinaryKind.LessOrEqual,
            BinaryOperatorKind.GreaterThanOrEqual => CsBinaryKind.GreaterOrEqual,
            _ => throw new UnsupportedConstructException($"binary operator {kind}"),
        };
    }
}