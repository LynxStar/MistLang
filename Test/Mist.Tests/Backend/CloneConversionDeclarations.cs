using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

internal sealed class CloneConversionDeclarations
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly assembly = new("Probe", MistAssemblyKind.Self);
    private readonly StructType integer = new("Int32", "Standard", null, null, null);
    private MemberType Text => built.Type("String");
    private MemberType Void => built.Type("Void");

    public string Emit(string name)
    {
        var declaration = name switch
        {
            "Jaguar" => Jaguar(),
            "Puma" => Puma(),
            "Score" => Score(),
            "IntCell" or "Celled<>" => Cell(name),
            "IntSpot" => IntSpot(),
            "WordSorted" => WordSorted(),
            "Ocelot" => Ocelot(),
            "Caracal" => Caracal(),
            "Chain" or "Twig<>" => Recursive(name),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(declaration, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private ClassType Jaguar()
    {
        var cat = DeclareClass("Cat");
        var lives = Field(cat, "lives", integer, Accessibility.Protected);
        var tiger = DeclareClass("Tiger", cat);
        var jaguar = CloneType("Jaguar", tiger);
        var tigerMade = Field(tiger, "made", integer, isStatic: true);
        var jaguarMade = Field(jaguar, "made", integer, isStatic: true);
        var tigerStripes = Field(tiger, "stripes", integer);
        var jaguarStripes = Field(jaguar, "stripes", integer);
        var tigerName = Property(tiger, "Name", Text, auto: true);
        var jaguarName = Property(jaguar, "Name", Text, auto: true);
        var tigerDoubled = Method(tiger, "Doubled", integer, Accessibility.Private);
        var jaguarDoubled = Method(jaguar, "Doubled", integer, Accessibility.Private);
        var tigerPrivate = Constructor(tiger, Accessibility.Private, new Parameter("stripes", integer));
        var jaguarPrivate = Constructor(jaguar, Accessibility.Private, new Parameter("stripes", integer));
        var tigerPublic = Constructor(tiger, Accessibility.Public, new Parameter("name", Text));
        var jaguarPublic = Constructor(jaguar, Accessibility.Public, new Parameter("name", Text));

        var (into, @out) = Conversions(jaguar, tiger, jaguar);
        into.Body!.Statements = TigerBody(tiger, jaguar, jaguarMade, tigerDoubled, lives, jaguarPrivate, jaguarPublic, tigerName, jaguarName, jaguarStripes).Statements;
        @out.Body!.Statements = TigerBody(jaguar, tiger, tigerMade, jaguarDoubled, lives, tigerPrivate, tigerPublic, jaguarName, tigerName, tigerStripes).Statements;
        return jaguar;
    }

    private Block TigerBody(IMistType from, IMistType to, Field made, Method doubled, Field lives,
        Constructor privateCtor, Constructor publicCtor, Property sourceName, Property targetName, Field stripes)
    {
        var copy = new LocalVariable("copy", to);
        var receiver = This(from);
        var name = Read(receiver, sourceName);
        var count = FieldRef(made);
        var allocation = New(to, privateCtor, Add(Call(doubled), FieldRef(lives)));
        var initializer = new ObjectInitializerAssignment(Node(), "stripes", Read(Ref(copy), stripes), integer,
            member: new FieldResult(stripes, to, []));
        var result = new NewExpression(Node(), to, [name], publicCtor, [initializer], [Text]);
        return Block(Write(count, Add(FieldRef(made), Number(1))), new LocalDeclarationStatement(copy, allocation),
            Write(Read(Ref(copy), targetName), name), new ReturnStatement(result, to));
    }

    private ClassType Puma()
    {
        var source = DeclareClass("Lion");
        var clone = CloneType("Puma", source);
        _ = Field(source, "Mate", Optional(source), Accessibility.Public);
        _ = Field(clone, "Mate", Optional(clone), Accessibility.Public);
        _ = Conversions(clone, source, clone, called: false);
        return clone;
    }

    private ClassType Score()
    {
        var domain = new StructType("Int64", "Standard", null, null, null);
        var tally = DeclareClass("Tally<>");
        var slot = new TypeParameter("N", 0, tally.Scope, tally) { IsDependent = true, Domain = domain };
        tally.TypeParametersList.Add(slot);
        var closing = new ConstructedType(tally, [built.Interner.LiftLiteral(domain, 3L)]);
        var score = CloneType("Score", tally, closing);
        var count = Field(tally, "count", domain);
        var copiedCount = Field(score, "count", domain);
        var incoming = Constructor(score, Accessibility.Private, new Parameter("count", domain));
        var outgoing = Constructor(tally, Accessibility.Private, new Parameter("count", domain));
        var (into, @out) = Conversions(score, closing, score);
        into.Body!.Statements = body(closing, score, count, incoming).Statements;
        @out.Body!.Statements = body(score, closing, copiedCount, outgoing).Statements;
        score.MethodsList.Add(new Method("Clone", score, [], Public)
        {
            DeclaringType = score,
            Body = body(score, score, copiedCount, incoming),
        });
        return score;

        Block body(IMistType from, IMistType to, Field field, Constructor ctor)
        {
            var step = new LocalVariable("step", domain);
            var projection = new TypeReferenceExpression(Node(), closing.TypeArguments[0]);
            var next = new BinaryExpression(Node(), Read(This(from), field), BinaryOperatorKind.Add, Ref(step), domain);
            return Block(new LocalDeclarationStatement(step, projection), new ReturnStatement(New(to, ctor, next), to));
        }
    }

    private ClassType Cell(string name)
    {
        var cell = DeclareClass("Cell<>");
        var cellItem = Parameter(cell, cell.Scope, "T");
        var clone = CloneType(name, cell);
        IMistType argument = name == "Celled<>" ? Parameter(clone, clone.Scope, "C") : integer;
        var from = new ConstructedType(cell, [argument]);
        IMistType to = name == "Celled<>" ? new ConstructedType(clone, [argument]) : clone;
        clone.CloneSourceType = from;
        var original = CellMembers(cell, cellItem);
        var copied = CellMembers(clone, argument);

        var (into, @out) = Conversions(clone, from, to);
        into.Body!.Statements = CellBody(to, from, copied, original.Content, argument).Statements;
        @out.Body!.Statements = CellBody(from, to, original, copied.Content, argument).Statements;
        return clone;
    }

    private (Field Made, Field Cloned, Field Content, Constructor Constructor) CellMembers(ClassType owner, IMistType item)
    {
        return (Field(owner, "made", integer, isStatic: true),
            Field(owner, "Cloned", integer, Accessibility.Public, isStatic: true),
            Field(owner, "content", item),
            Constructor(owner, Accessibility.Private, new Parameter("content", item), new Parameter("serial", integer)));
    }

    private Block CellBody(IMistType target, IMistType receiver,
        (Field Made, Field Cloned, Field Content, Constructor Constructor) members, Field content, IMistType item)
    {
        var made = Read(new TypeReferenceExpression(Node(), target), members.Made, type: integer);
        var cloned = Read(new TypeReferenceExpression(Node(), target), members.Cloned, type: integer);
        var result = new NewExpression(Node(), target, [Read(This(receiver), content, type: item), made],
            members.Constructor, [], [item, integer]);
        return Block(Write(made, Add(made, Number(1))), Write(cloned, Add(cloned, Number(1))), new ReturnStatement(result, target));
    }

    private ClassType IntSpot()
    {
        var spot = DeclareClass("Spot<>");
        var item = Parameter(spot, spot.Scope, "T");
        var held = new ConstructedType(spot, [integer]);
        var clone = CloneType("IntSpot", spot, held);
        var mark = Field(spot, "mark", item);
        var spots = Field(spot, "spots", integer);
        var copiedMark = Field(clone, "mark", integer);
        var copiedSpots = Field(clone, "spots", integer);
        var ctor = Constructor(spot, Accessibility.Public, new Parameter("mark", item));
        var cloneCtor = Constructor(clone, Accessibility.Public, new Parameter("mark", integer));
        var (into, @out) = Conversions(clone, held, clone);

        into.Body!.Statements = SpotBody(clone, held, cloneCtor, mark, copiedSpots).Statements;
        @out.Body!.Statements = SpotBody(held, clone, ctor, copiedMark, spots).Statements;
        return clone;
    }

    private Block SpotBody(IMistType to, IMistType from, Constructor ctor, Field mark, Field spots)
    {
        var copy = new LocalVariable("copy", to);
        var maybe = new LocalVariable("maybe", Optional(to));
        var read = Read(Ref(maybe), spots, conditional: true);
        return Block(new LocalDeclarationStatement(copy, new NewExpression(Node(), to, [Read(This(from), mark, type: integer)], ctor, [], [integer])),
            new LocalDeclarationStatement(maybe, Ref(copy)), Declare("read", read), new ReturnStatement(Ref(copy), to));
    }

    private ClassType WordSorted()
    {
        var show = Show();
        var word = DeclareClass("Word");
        word.BaseAbstractTypes.Add(show);
        var sorted = DeclareClass("Sorted<>");
        var item = Parameter(sorted, sorted.Scope, "T");
        item.ConstraintsList.Add(new TypeConstraint(show));
        var from = new ConstructedType(sorted, [word]);
        var clone = CloneType("WordSorted", sorted, from);
        var top = Field(sorted, "top", item);
        var copiedTop = Field(clone, "top", word);
        var ctor = Constructor(sorted, Accessibility.Public, new Parameter("top", item));
        var cloneCtor = Constructor(clone, Accessibility.Public, new Parameter("top", word));
        var (into, @out) = Conversions(clone, from, clone);
        into.Body!.Statements = Returning(New(clone, cloneCtor, Read(This(from), top, type: word))).Statements;
        @out.Body!.Statements = Returning(New(from, ctor, Read(This(clone), copiedTop))).Statements;
        return clone;
    }

    private ClassType Ocelot()
    {
        var lynx = DeclareClass("Lynx");
        var clone = CloneType("Ocelot", lynx);
        var show = Show();
        var word = DeclareClass("Word");
        word.BaseAbstractTypes.Add(show);
        var (into, @out) = Conversions(clone, lynx, clone);
        var source = LynxMembers(lynx, show);
        var target = LynxMembers(clone, show);
        into.Body!.Statements = LynxBody(lynx, clone, source, target, word).Statements;
        @out.Body!.Statements = LynxBody(clone, lynx, target, source, word).Statements;
        return clone;
    }

    private LynxAccess LynxMembers(ClassType owner, AbstractType show)
    {
        var spots = Field(owner, "spots", integer);
        var note = Property(owner, "Note", Optional(Text));
        var indexer = Indexer(owner, readable: true);
        var value = new TypeParameter("T", 0, owner.Scope, null);
        var echo = new Method("Echo", value, [new Parameter("value", value)], Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = owner,
        };
        value.DeclaringMethod = echo;
        echo.TypeParametersList.Add(value);
        owner.MethodsList.Add(echo);
        var three = Method(owner, "Three", integer, Accessibility.Private);
        var bump = Method(owner, "Bump", Void, Accessibility.Private);
        var shown = Method(owner, "Shown", Text, Accessibility.Private);
        var item = Parameter(shown, owner.Scope, "U");
        item.DeclaringMethod = shown;
        item.ConstraintsList.Add(new TypeConstraint(show));
        shown.ParametersList.Add(new Parameter("item", item));
        var ctor = Constructor(owner, Accessibility.Public, new Parameter("spots", integer));
        return new LynxAccess(spots, note, indexer, echo, three, bump, shown, ctor);
    }

    private Block LynxBody(ClassType from, ClassType to, LynxAccess source, LynxAccess target, ClassType word)
    {
        var copy = new LocalVariable("copy", to);
        var maybe = new LocalVariable("maybe", Optional(to));
        var echo = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), source.Echo, [integer]),
            [FieldRef(source.Spots)], integer, source.Echo, [integer]);
        var bump = new MemberAccessExpression(Node(), Ref(maybe), "Bump", Void, isConditional: true);
        var shown = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), source.Shown, [word]),
            [new NewExpression(Node(), word, [], null, [], [])], Text, source.Shown, [word]);
        var func = new FunctionType([], integer);
        return Block(new LocalDeclarationStatement(copy, New(to, target.Constructor, echo)),
            new LocalDeclarationStatement(maybe, Ref(copy)),
            Declare("read", Read(Ref(maybe), target.Spots, conditional: true)),
            new ExpressionStatement(new InvocationExpression(Node(), bump, [], Void, target.Bump, [])),
            new ExpressionStatement(new AssignmentExpression(Node(), new PropertyReferenceExpression(Node(), source.Note),
                Literal(Text, "self"), Text, isCoalescing: true)),
            Write(Element(Ref(copy), target.Indexer), Add(Element(This(from), source.Indexer), Number(10))),
            Declare("three", new FunctionReferenceExpression(Node(), null, source.Three, func)),
            Declare("copyThree", new FunctionReferenceExpression(Node(), Ref(copy), target.Three, func)),
            Declare("shown", shown), new ReturnStatement(Ref(copy), to));
    }

    private ClassType Caracal()
    {
        var serval = DeclareClass("Serval");
        var clone = CloneType("Caracal", serval);
        var servalMarks = Field(serval, "marks", integer, Accessibility.Public);
        var cloneMarks = Field(clone, "marks", integer, Accessibility.Public);
        var servalIndexer = Indexer(serval, readable: false);
        var cloneIndexer = Indexer(clone, readable: false);
        var servalCtor = Constructor(serval, Accessibility.Public, new Parameter("marks", integer));
        var cloneCtor = Constructor(clone, Accessibility.Public, new Parameter("marks", integer));
        var (into, @out) = Conversions(clone, serval, clone);
        into.Body!.Statements = ServalBody(clone, servalMarks, cloneIndexer, cloneCtor).Statements;
        @out.Body!.Statements = ServalBody(serval, cloneMarks, servalIndexer, servalCtor).Statements;
        return clone;
    }

    private Block ServalBody(ClassType target, Field sourceMarks, Indexer indexer, Constructor ctor)
    {
        var copy = new LocalVariable("copy", target);
        return Block(new LocalDeclarationStatement(copy, New(target, ctor, FieldRef(sourceMarks))),
            Write(Element(Ref(copy), indexer), Number(2)), new ReturnStatement(Ref(copy), target));
    }

    private ClassType Recursive(string name)
    {
        var generic = name == "Twig<>";
        var source = DeclareClass(generic ? "Branch<>" : "Link");
        var clone = CloneType(name, source);
        var sourceItem = generic ? Parameter(source, source.Scope, "T") : (IMistType)integer;
        var cloneItem = generic ? Parameter(clone, clone.Scope, "T") : (IMistType)integer;
        IMistType sourceDefinition = generic ? new ConstructedType(source, [sourceItem]) : source;
        IMistType from = generic ? new ConstructedType(source, [cloneItem]) : source;
        IMistType to = generic ? new ConstructedType(clone, [cloneItem]) : clone;
        clone.CloneSourceType = from;
        var original = RecursiveMembers(source, sourceDefinition, sourceItem, generic);
        var copied = RecursiveMembers(clone, to, cloneItem, generic);
        var (into, @out) = Conversions(clone, from, to);
        into.Body!.Statements = RecursiveBody(into, original, copied, cloneItem).Statements;
        @out.Body!.Statements = RecursiveBody(@out, copied, original, cloneItem).Statements;
        return clone;
    }

    private RecursiveAccess RecursiveMembers(ClassType owner, IMistType self, IMistType item, bool generic)
    {
        var next = Optional(self);
        return new RecursiveAccess(Field(owner, "Item", item, Accessibility.Public), Field(owner, "Next", next, Accessibility.Public),
            generic ? Field(owner, "tag", integer) : null,
            Constructor(owner, Accessibility.Public, new Parameter("item", item), new Parameter("next", next)));
    }

    private Block RecursiveBody(CastOperator conversion, RecursiveAccess source, RecursiveAccess target, IMistType item)
    {
        var from = conversion.SourceParameter.Type;
        var to = conversion.TargetType;
        var receiver = This(from);
        var held = Read(receiver, source.Item, type: item);
        var next = Read(receiver, source.Next, type: Optional(from));
        var function = new ConversionFunction(conversion, from, to);
        if(source.Tag is null)
        {
            var cast = new CastExpression(Node(), next, to, [function], Optional(to)) { IsConditional = true };
            return Returning(New(to, target.Constructor, held, cast));
        }

        var matched = new LocalVariable("next", from);
        var copy = new LocalVariable("copy", to);
        var test = new IsPatternExpression(Node(), next, new TypeTestPattern(Node(), from, matched), built.Type("Boolean"));
        var converted = new CastExpression(Node(), Ref(matched), to, [function], to);
        var thenBody = Block(new LocalDeclarationStatement(copy, New(to, target.Constructor, held, converted)),
            Write(Read(Ref(copy), target.Tag!), Add(Read(Ref(matched), source.Tag), Number(1))), new ReturnStatement(Ref(copy), to));
        var end = new LocalVariable("end", Optional(to));
        return Block(new IfStatement(test, thenBody, null, conditionBinds: true),
            new LocalDeclarationStatement(end, Literal(Void)), new ReturnStatement(New(to, target.Constructor, held, Ref(end)), to));
    }

    private ClassType DeclareClass(string name, MistType? baseType = null)
    {
        var type = Class(name, baseType);
        type.Assembly = assembly;
        type.Modifiers = Public;
        return type;
    }

    private ClassType CloneType(string name, ClassType origin, IMistType? source = null)
    {
        var clone = DeclareClass(name, origin.BaseType);
        clone.CloneSource = origin;
        clone.CloneSourceType = source ?? origin;
        return clone;
    }

    private static (CastOperator Into, CastOperator Out) Conversions(ClassType clone, IMistType from, IMistType to, bool called = true)
    {
        var method = new Method("Clone", from, [], Public) { DeclaringType = clone.CloneSource };
        CastOperator conversionFor(IMistType operand, IMistType result)
        {
            var conversion = new CastOperator(result, new Parameter("value", operand), isImplicit: false, Public with { IsStatic = true })
            {
                DeclaringType = clone,
                ClonesThrough = method,
                IsCalled = called,
                Body = Block(),
            };
            clone.CastOperatorsList.Add(conversion);
            return conversion;
        }

        return (conversionFor(from, to), conversionFor(to, from));
    }

    private AbstractType Show()
    {
        return new AbstractType("IShow", "Probe", null, null, null) { Assembly = assembly, Modifiers = Public };
    }

    private static Field Field(ClassType owner, string name, IMistType type,
        Accessibility access = Accessibility.Private, bool isStatic = false)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Public with { Accessibility = access, IsStatic = isStatic })
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Property Property(ClassType owner, string name, IMistType type, bool auto = false)
    {
        var property = new Property(name, type, Public with { Accessibility = auto ? Accessibility.Public : Accessibility.Private })
        {
            DeclaringType = owner,
            Getter = auto ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = Block() },
            Setter = auto ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = Block() },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private Indexer Indexer(ClassType owner, bool readable)
    {
        var indexer = new Indexer(integer, [new Parameter("index", integer)], Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = owner,
            Getter = readable ? new PropertyAccessor { Body = Block() } : null,
            Setter = new PropertyAccessor { Body = Block() },
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private static Constructor Constructor(ClassType owner, Accessibility access, params Parameter[] parameters)
    {
        var constructor = new Constructor(".ctor", owner, [.. parameters], Public with { Accessibility = access }) { DeclaringType = owner };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static Method Method(ClassType owner, string name, IMistType type, Accessibility access)
    {
        var method = new Method(name, type, [], Public with { Accessibility = access }) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private MemberAccessExpression Read(Expression receiver, Field member, bool conditional = false, IMistType? type = null)
    {
        return new MemberAccessExpression(Node(), receiver, member.Name, conditional ? Optional(type ?? member.Type) : type ?? member.Type,
            isConditional: conditional, member: new FieldResult(member, member.DeclaringType!, []));
    }

    private static MemberAccessExpression Read(Expression receiver, Property member)
    {
        return new MemberAccessExpression(Node(), receiver, member.Name, member.Type,
            member: new PropertyResult(member, member.DeclaringType!, []));
    }

    private IMistType Optional(IMistType type)
    {
        return built.Interner.GetOrCreateUnionType([type, Void]);
    }

    private LiteralExpression Number(long number)
    {
        return Literal(integer, number);
    }

    private BinaryExpression Add(Expression left, Expression right)
    {
        return new BinaryExpression(Node(), left, BinaryOperatorKind.Add, right, integer);
    }

    private IndexExpression Element(Expression receiver, Indexer indexer)
    {
        return new IndexExpression(Node(), receiver, Number(1), integer) { Indexer = indexer };
    }

    private static ThisExpression This(IMistType type)
    {
        return new ThisExpression(Node(), type);
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private static FieldReferenceExpression FieldRef(Field member)
    {
        return new FieldReferenceExpression(Node(), member);
    }

    private static LocalDeclarationStatement Declare(string name, Expression expression)
    {
        return new LocalDeclarationStatement(new LocalVariable(name, expression.Type), expression);
    }

    private static ExpressionStatement Write(Expression target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(Node(), target, value, target.Type));
    }

    private static InvocationExpression Call(Method method)
    {
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [], method.ReturnType, method, []);
    }

    private static NewExpression New(IMistType type, Constructor ctor, params Expression[] arguments)
    {
        return new NewExpression(Node(), type, arguments, ctor, [], arguments.Select(argument => argument.Type).ToList());
    }

    private sealed record LynxAccess(Field Spots, Property Note, Indexer Indexer, Method Echo, Method Three, Method Bump, Method Shown, Constructor Constructor);
    private sealed record RecursiveAccess(Field Item, Field Next, Field? Tag, Constructor Constructor);
}