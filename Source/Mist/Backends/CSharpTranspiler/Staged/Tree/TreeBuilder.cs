using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Safety;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder(Representation representation)
{
    private readonly Dictionary<LoweredLocal, CsLocal> locals = [];
    private readonly HashSet<MethodKey> cloneCalls = [.. Copies(representation).SelectMany(member => member.Body.References.Calls)];
    private readonly HashSet<(MemberType?, string)> copiedProperties = [.. Copies(representation)
        .SelectMany(member => StepWalk.Statements(member.Body.Block)).SelectMany(StepWalk.Operands)
        .OfType<MemberPlace>().Select(place => place.Property).OfType<Property>().Select(property => (property.DeclaringType, property.Name))];
    private readonly HashSet<Field> copiedFields = [.. Copies(representation).SelectMany(member => member.Body.References.Fields)];

    private static IEnumerable<ClosedMember> Copies(Representation representation)
    {
        return representation.Analysis.Program.Declarations.SelectMany(type => type.Members)
            .Where(member => member.Signature.Key.Declaration is CastOperator { CopiesClone: true } or CastOperator { ClonesThrough: not null });
    }

    public static CsProgram Build(WaitSafeProgram safe)
    {
        var layout = safe.Representation;
        var builder = new TreeBuilder(layout);
        var program = layout.Analysis.Program;
        var main = program.Entry is { } entry ? layout.Signatures[entry].Owner : null;
        return new CsProgram(main, [.. program.Declarations.Select(builder.FileOf)]);
    }

    private CsFile FileOf(ClosedType type)
    {
        var declared = type.Declaration;
        var layout = representation.Layouts[type.Type];
        if(declared is EnumType enumeration)
        {
            return EnumFile(type, enumeration, layout);
        }

        var modifiers = ((MemberType)declared).Modifiers;
        var fields = type.Fields.Select(field => new CsField(FieldAccess(field.Declaration),
            field.Declaration.Modifiers.IsStatic, field.Declaration.Modifiers.IsReadonly, representation.Types[field.Type], field.Declaration.Name,
            field.Initializer is { } key ? new CsCall(Target(key, null), []) : EnumInitializer(field.Type)));
        var owner = (CsNamed)representation.Types[type.Type];
        var methods = type.Members.Select(member => MethodOf(member) with { Override = type.Overrides.Contains(member.Signature.Key.Declaration) })
            .Concat(type.Signatures.Select(SignatureOf))
            .Concat(layout.Forwarders.Select(Forward)).Concat(layout.Conversions.Select(conversion => ConvertToBase(owner, conversion)));
        if(layout.Kind == CsKind.Struct && type.Fields.Any(field => !field.Declaration.Modifiers.IsStatic && field.Initializer is null
            && EnumInitializer(field.Type) is not null) && !type.Members.Any(member => member.Signature.Key.Declaration is Constructor))
        {
            methods = methods.Append(new CsMethod(Accessibility.Public,
                new CsSignature(owner, owner.Name, null, false, []), [], null, new CsBlock([])));
        }

        if(layout.Copy is { } copy)
        {
            methods = methods.Append(CopyMethod(copy));
        }

        if(layout.Backing is { } backing)
        {
            methods = methods.Append(WrapperConstructor(owner, backing, fields.Single().Type));
        }

        var access = TypeAccess(declared, modifiers.Accessibility);
        var declaration = new CsDeclaration(owner, access, layout.Kind, modifiers.IsStatic, modifiers.IsSealed,
            layout.Contracts, [.. fields], [.. methods]);
        return new CsFile(FacadeTypeSelection.OriginOf(declared.Assembly), declaration);
    }

    private static Accessibility TypeAccess(DeclaredType declared, Accessibility access)
    {
        return declared.DeclaringType is null || access == Accessibility.Public ? access : Accessibility.Internal;
    }

    private Accessibility FieldAccess(Field field)
    {
        var access = field.Modifiers.Accessibility;
        if((field.DeclaringType is StructType && access == Accessibility.Protected)
            || ((copiedFields.Contains(field) || copiedProperties.Contains((field.DeclaringType, field.Name)))
                && access is Accessibility.Private or Accessibility.Protected))
        {
            return Accessibility.Internal;
        }

        return access;
    }

    private CsMethod MethodOf(ClosedMember member)
    {
        var method = member.Signature.Key.Declaration;
        if(CapturesOwnStorage(member.Body))
        {
            throw new UnsupportedConstructException($"a struct's own storage captured by a function value ({method.Name})");
        }

        var signature = representation.Signatures[member.Signature.Key];
        var access = method.Modifiers.Accessibility;
        if(cloneCalls.Contains(member.Signature.Key) && access is Accessibility.Private or Accessibility.Protected)
        {
            access = Accessibility.Internal;
        }

        return new CsMethod(access, signature, [.. member.Body.Parameters.Select(Local)], null,
            Block(member.Body.Block), method is MemberBody { Origin: Property, DeclaringBlock: null });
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
            variable = new CsLocal(local.Name, Representation.Stored(representation.Types[local.Type]),
                local.Kind == LoweredLocalKind.Temporary && local.Passing == ArgumentPassing.Value)
            { Passing = local.Passing, Scoped = local.Scoped, Storage = Representation.Holds(local.Type) };
            locals.Add(local, variable);
        }

        return variable;
    }

    internal CsBlock Block(LoweredBlock block)
    {
        return new CsBlock([.. block.Statements.Select(Statement)]);
    }

    private CsStatement Statement(LoweredStatement step)
    {
        return step switch
        {
            LoweredBlock block => Block(block),
            Declare { Initial: null, Local.Origin: LocalVariable { IsPatternBound: true } } binding =>
                new CsDeclarationStatement(Local(binding.Local), new CsDefault(Local(binding.Local).Type)),
            Declare declaration => new CsDeclarationStatement(Local(declaration.Local), declaration.Initial is null ? null : Expression(declaration.Initial)),
            Store { Rebind: true } store => new CsAssign(Value(store.Target), new CsReference(Value(store.Value), ArgumentPassing.Reference)),
            Store store => new CsAssign(Value(store.Target), Value(store.Value)),
            Evaluate { Operation: Call { Target.Declaration: MemberBody { External: true, SetterFor: { } member } } setter } =>
                new CsAssign(ExternalAccess(setter, member), Value(setter.Arguments[^1].Value)),
            Evaluate evaluate => new CsEvaluate(Expression(evaluate.Operation)),
            Branch branch => new CsIf(Value(branch.Condition), Block(branch.Then), branch.Otherwise is null ? null : Block(branch.Otherwise)),
            Loop loop => new CsWhile(new CsLiteral(true, new CsNamed("System", "Boolean")), Block(loop.Body)),
            Break => new CsBreak(),
            Unreachable => new CsThrow(new CsNamed("System.Diagnostics", "UnreachableException")),
            Return { ByReference: true, Value: { } value } => new CsReturn(new CsReference(Value(value), ArgumentPassing.Reference)),
            Return result => new CsReturn(result.Value is null ? null : Value(result.Value)),
            DelegateConstruction chain => new CsDelegation(representation.Signatures[chain.Target], Arguments(chain.Arguments)),
            OnExit held => new CsTry(Block(held.During), Block(held.Cleanup)),
            Release release => Block(release.Action),
            Suspend { Result: null } wait => new CsEvaluate(TaskStorage.Wait(Expression(wait.Work))),
            Suspend { Result: { } result } wait => new CsDeclarationStatement(Local(result), TaskStorage.Wait(Expression(wait.Work))),
            _ => throw new UnsupportedConstructException($"step {step.GetType().Name}"),
        };
    }

    private CsExpression Expression(Operation operation)
    {
        return operation switch
        {
            Clone clone when representation.Layouts[TypeClasses.Unaliased(clone.Type)].Copy is { } method =>
                new CsCall(new CsMember(Value(clone.Value), method.Name), []),
            Copy copy => Value(copy.Value),
            Read read => Value(read.Place),
            Construct { Uninitialized: true } copy => Uninitialized(representation.Types[copy.Type]),
            Construct creation => new CsNew(representation.Types[creation.Type], Arguments(creation.Arguments)),
            StorageDefault storage => new CsDefault(representation.Types[storage.Type]),
            MakeFunction made => Lambda(made.Function),
            Start started => TaskStorage.Start(Lambda(started.Work)),
            Attempt attempt => Catch(attempt),
            Invoke invoke => FunctionStorage.Call(Value(invoke.Function), Arguments(invoke.Arguments)),
            AllocateArray array => Allocation(array),
            ArrayLength length => new CsMember(Value(length.Array), "Length"),
            Call { Target.Declaration: MemberBody { External: true, Origin: Indexer indexer } } getter => ExternalAccess(getter, indexer),
            Call call => new CsCall(Target(call.Target, call.Receiver), Arguments(call.Arguments)),
            GetProperty get => Target(get.Target, get.Receiver),
            BinaryOperation binary => Binary(binary),
            UnaryOperation { Kind: UnaryOperatorKind.LogicalNot } unary => new CsUnary(CsUnaryKind.Not, Value(unary.Operand)),
            UnaryOperation { Kind: UnaryOperatorKind.BitwiseNot } unary => Narrow(unary.Type, new CsUnary(CsUnaryKind.Complement, Value(unary.Operand))),
            UnaryOperation { Kind: UnaryOperatorKind.Negate } unary => Narrow(unary.Type, new CsUnary(CsUnaryKind.Negate, Value(unary.Operand))),
            Test { Kind: TestKind.Holds, Tested: { } held } test => new CsIs(Value(test.Value), representation.Types[held]),
            Conversion { Kind: ConvertKind.EnumValue } payload => EnumPayload(payload),
            Conversion { Kind: ConvertKind.EnumBits } bits => EnumBits(bits),
            Conversion { Kind: ConvertKind.Enter or ConvertKind.Spread } cast =>
                new CsCast(representation.Types[cast.Type], Value(cast.Value)),
            Conversion { Kind: ConvertKind.ResultValue } result => new CsMember(Value(result.Value), "Item2"),
            Conversion { Kind: ConvertKind.ResultTag } result => new CsMember(Value(result.Value), "Item1"),
            Conversion { Kind: ConvertKind.Take } take => new CsCast(representation.Types[take.Type], Value(take.Value)),
            Test { Kind: TestKind.IsPresent } test => Optional(test.Value).HasValue(Value(test.Value)),
            Test { Kind: TestKind.IsAbsent } test => new CsUnary(CsUnaryKind.Not, Optional(test.Value).HasValue(Value(test.Value))),
            Conversion { Kind: ConvertKind.Present } present => representation.Optionals[TypeClasses.Unaliased(present.Type)].Present(Value(present.Value)),
            Conversion { Kind: ConvertKind.Unwrap } unwrap => Optional(unwrap.Value).Unwrap(Value(unwrap.Value)),
            Conversion { Kind: ConvertKind.Text } text when TypeClasses.Unaliased(text.Value.Type) is EnumType =>
                InvariantText(new CsCast(ObjectType, Value(text.Value))),
            Conversion { Kind: ConvertKind.Text } text => InvariantText(Value(text.Value)),
            Conversion { Kind: ConvertKind.AsSpan } view =>
                new CsCall(new CsMember(new CsTypeName(new CsNamed("System", "MemoryExtensions")), "AsSpan"), [Value(view.Value)]),
            Conversion { Kind: ConvertKind.Retype } alias => Value(alias.Value),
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
            size = new CsCast(new CsNamed("System", "Int32"), size, Checked: true);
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
        return result is CsNamed { Namespace: "System", Name: "Byte" or "SByte" or "Int16" or "UInt16" }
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

        return new CsLambda([.. function.Parameters.Select(Local)], Block(function.Block), function.Waits, result);
    }

    private CsExpression Chosen(ChosenPlace chosen)
    {
        var choice = Value(chosen.Choice);
        var place = Value(chosen.Places[^1]);
        for(var i = chosen.Places.Count - 2; i >= 0; i--)
        {
            var picked = new CsBinary(CsBinaryKind.Equal, choice, new CsLiteral(i, new CsNamed("System", "Int32")));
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

    private static CsCall InvariantText(CsExpression value)
    {
        var convert = new CsTypeName(new CsNamed("System", "Convert"));
        var culture = new CsTypeName(new CsNamed("System.Globalization", "CultureInfo"));
        return new CsCall(new CsMember(convert, "ToString"), [value, new CsMember(culture, "InvariantCulture")]);
    }

    private CsExpression ExternalAccess(Call call, object member)
    {
        if(member is Indexer)
        {
            return new CsElement(Value(call.Receiver!), Value(call.Arguments[0].Value));
        }

        return Target(call.Target, call.Receiver) with { Name = ((Property)member).Name };
    }

    private CsMember Target(MethodKey key, Operand? receiver)
    {
        var method = representation.Signatures[key];
        var target = receiver is null ? new CsTypeName(method.Owner) : Value(receiver);
        return new CsMember(target, method.Name);
    }

    private ImmutableArray<CsExpression> Arguments(IReadOnlyList<LoweredArgument> arguments)
    {
        return [.. arguments.Select(argument => argument.Passing == ArgumentPassing.Value
            ? Value(argument.Value) : new CsReference(Value(argument.Value), argument.Passing))];
    }

    private CsExpression Value(Operand operand)
    {
        return operand switch
        {
            Constant { Kind: ConstantKind.LocalFunction, Value: LoweredLocal name } => Reference(name),
            Constant { Kind: ConstantKind.Unit } unit => new CsDefault(Representation.Stored(representation.Types[unit.Type])),
            Constant { Kind: ConstantKind.Absent } absent => Optional(absent).Absent,
            Constant { Value: { } value, Kind: ConstantKind.Value or ConstantKind.SourceText } literal =>
                new CsLiteral(value, representation.Types[literal.Type]),
            LocalValue local => Reference(local.Local),
            LocalPlace place => Reference(place.Local),
            MemberPlace { Property: { } property } member => new CsMember(Value(member.Holder), property.Name),
            StaticPlace { Property: { } property, Holder: { } owner } => new CsMember(new CsTypeName((CsNamed)representation.Types[owner]), property.Name),
            MemberPlace { Field: { } field } member => new CsMember(Value(member.Holder), field.Name),
            StaticPlace { Member: EnumMember member, Holder: { } owner } =>
                new CsMember(new CsTypeName((CsNamed)representation.Types[owner]), member.Name),
            StaticPlace { Field: { } field, Holder: { } holder } => new CsMember(new CsTypeName((CsNamed)representation.Types[holder]), field.Name),
            ElementPlace element => new CsElement(Value(element.Holder), Value(element.Index)),
            ChosenPlace chosen => Chosen(chosen),
            _ => throw new UnsupportedConstructException($"operand {operand.GetType().Name}"),
        };
    }

    private CsExpression Reference(LoweredLocal local)
    {
        return local.Kind == LoweredLocalKind.Self ? new CsThis() : new CsVariable(Local(local));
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