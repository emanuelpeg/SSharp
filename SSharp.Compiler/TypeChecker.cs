using System;
using System.Collections.Generic;

namespace SSharp.Compiler;

public abstract record SSharpType
{
    public static SSharpType Int { get; } = new PrimitiveType("Int");
    public static SSharpType Double { get; } = new PrimitiveType("Double");
    public static SSharpType String { get; } = new PrimitiveType("String");
    public static SSharpType Boolean { get; } = new PrimitiveType("Boolean");
    public static SSharpType Unit { get; } = new PrimitiveType("Unit");
    public static SSharpType Any { get; } = new PrimitiveType("Any");
}

public record PrimitiveType(string Name) : SSharpType
{
    public override string ToString() => Name;
}

public record GenericType(string Name, List<SSharpType> TypeArgs) : SSharpType
{
    public override string ToString() => TypeArgs.Count == 0 ? Name : $"{Name}[{string.Join(", ", TypeArgs)}]";
}

public record FunctionType(List<SSharpType> ParamTypes, SSharpType ReturnType) : SSharpType
{
    public override string ToString() => $"({string.Join(", ", ParamTypes)}) => {ReturnType}";
}

public record ByNameType(SSharpType UnderType) : SSharpType
{
    public override string ToString() => $"=> {UnderType}";
}

public class TypeChecker
{
    private class Env
    {
        private readonly Env? _parent;
        private readonly Dictionary<string, SSharpType> _bindings = new();

        public Env(Env? parent = null)
        {
            _parent = parent;
        }

        public void Define(string name, SSharpType type)
        {
            _bindings[name] = type;
        }

        public bool Lookup(string name, out SSharpType type)
        {
            if (_bindings.TryGetValue(name, out type!))
            {
                return true;
            }
            if (_parent != null)
            {
                return _parent.Lookup(name, out type);
            }
            return false;
        }
    }

    private Env _env = new();
    public List<string> Errors { get; } = new();

    private readonly Dictionary<string, ClassDecl> _classes = new();
    private readonly Dictionary<string, TraitDecl> _traits = new();

    /// <summary>
    /// Stores type alias declarations registered by the first pass of Check().
    /// Key: alias name. Value: the TypeAliasDecl (with TypeParams and Target).
    /// </summary>
    private readonly Dictionary<string, TypeAliasDecl> _typeAliases = new();

    public TypeChecker()
    {
        // Add predefined functions from Runtime Predef
        _env.Define("print", new FunctionType(new List<SSharpType> { SSharpType.Any }, SSharpType.Unit));
        _env.Define("println", new FunctionType(new List<SSharpType> { SSharpType.Any }, SSharpType.Unit));
        _env.Define("readLine", new FunctionType(new List<SSharpType>(), SSharpType.String));

        var listGenericParam = new List<SSharpType> { new GenericType("List", new List<SSharpType> { new PrimitiveType("A") }) };
        _env.Define("head", new FunctionType(listGenericParam, new PrimitiveType("A")));
        _env.Define("tail", new FunctionType(listGenericParam, new GenericType("List", new List<SSharpType> { new PrimitiveType("A") })));

        // Register List and Option in types if needed
        // Register List trait
        _traits["List"] = new TraitDecl("List", new List<TypeParam> { new TypeParam("A", Variance.Covariant) }, 0, 0);

        // Register Cons class
        var consParams = new List<Param>
        {
            new Param("head", new TypeNode("A"), 0, 0),
            new Param("tail", new TypeNode("List", new List<TypeNode> { new TypeNode("A") }), 0, 0)
        };
        _classes["Cons"] = new ClassDecl("Cons", new List<TypeParam> { new TypeParam("A", Variance.Covariant) }, consParams, new TypeNode("List", new List<TypeNode> { new TypeNode("A") }), IsCase: true, 0, 0);

        var consParamTypes = new List<SSharpType>
        {
            new PrimitiveType("A"),
            new GenericType("List", new List<SSharpType> { new PrimitiveType("A") })
        };
        var consRetType = new GenericType("List", new List<SSharpType> { new PrimitiveType("A") });
        _env.Define("Cons", new FunctionType(consParamTypes, consRetType));

        // Register Nil case object
        _classes["Nil"] = new ClassDecl("Nil", new List<TypeParam>(), new List<Param>(), new TypeNode("List", new List<TypeNode> { new TypeNode("Any") }), IsCase: true, 0, 0);
        _env.Define("Nil", new GenericType("List", new List<SSharpType> { SSharpType.Any }));
        _env.Define("List", new PrimitiveType("ListFactory"));

        // Register Option trait
        _traits["Option"] = new TraitDecl("Option", new List<TypeParam> { new TypeParam("A", Variance.Covariant) }, 0, 0);

        // Register Some class
        var someParams = new List<Param>
        {
            new Param("value", new TypeNode("A"), 0, 0)
        };
        _classes["Some"] = new ClassDecl("Some", new List<TypeParam> { new TypeParam("A", Variance.Covariant) }, someParams, new TypeNode("Option", new List<TypeNode> { new TypeNode("A") }), IsCase: true, 0, 0);

        var someParamTypes = new List<SSharpType> { new PrimitiveType("A") };
        var someRetType = new GenericType("Option", new List<SSharpType> { new PrimitiveType("A") });
        _env.Define("Some", new FunctionType(someParamTypes, someRetType));

        // Register None case object
        _classes["None"] = new ClassDecl("None", new List<TypeParam>(), new List<Param>(), new TypeNode("Option", new List<TypeNode> { new TypeNode("Any") }), IsCase: true, 0, 0);
        _env.Define("None", new GenericType("Option", new List<SSharpType> { SSharpType.Any }));

        // Register Either trait
        _traits["Either"] = new TraitDecl("Either", new List<TypeParam> { new TypeParam("L", Variance.Covariant), new TypeParam("R", Variance.Covariant) }, 0, 0);

        // Register Left class
        var leftParams = new List<Param> { new Param("value", new TypeNode("L"), 0, 0) };
        _classes["Left"] = new ClassDecl("Left", new List<TypeParam> { new TypeParam("L", Variance.Covariant), new TypeParam("R", Variance.Covariant) }, leftParams, new TypeNode("Either", new List<TypeNode> { new TypeNode("L"), new TypeNode("R") }), IsCase: true, 0, 0);
        _env.Define("Left", new FunctionType(new List<SSharpType> { new PrimitiveType("L") }, new GenericType("Either", new List<SSharpType> { new PrimitiveType("L"), SSharpType.Any })));

        // Register Right class
        var rightParams = new List<Param> { new Param("value", new TypeNode("R"), 0, 0) };
        _classes["Right"] = new ClassDecl("Right", new List<TypeParam> { new TypeParam("L", Variance.Covariant), new TypeParam("R", Variance.Covariant) }, rightParams, new TypeNode("Either", new List<TypeNode> { new TypeNode("L"), new TypeNode("R") }), IsCase: true, 0, 0);
        _env.Define("Right", new FunctionType(new List<SSharpType> { new PrimitiveType("R") }, new GenericType("Either", new List<SSharpType> { SSharpType.Any, new PrimitiveType("R") })));



        // Register Set factory
        _env.Define("Set", new PrimitiveType("SetFactory"));

        // Register Map factory
        _env.Define("Map", new PrimitiveType("MapFactory"));

        // Register Tuple2 - Tuple8 factories
        for (int arity = 2; arity <= 8; arity++)
        {
            var tupleParams = new List<SSharpType>();
            for (int i = 0; i < arity; i++)
            {
                tupleParams.Add(new PrimitiveType(((char)('A' + i)).ToString()));
            }
            var tupleRet = new GenericType($"Tuple{arity}", tupleParams);
            _env.Define($"Tuple{arity}", new FunctionType(tupleParams, tupleRet));
        }

        // Register Option factory
        _env.Define("Option", new PrimitiveType("OptionFactory"));

        // ── Free higher-order functions (Prelude) ─────────────────────────────
        // These delegate to the static methods in Predef and are accessible
        // via `using static SSharp.Runtime.Predef` in the generated C# output.

        var listA = new GenericType("List", new List<SSharpType> { new PrimitiveType("A") });
        var listB = new GenericType("List", new List<SSharpType> { new PrimitiveType("B") });
        var listC = new GenericType("List", new List<SSharpType> { new PrimitiveType("C") });
        var listAny = new GenericType("List", new List<SSharpType> { SSharpType.Any });
        var typeA = new PrimitiveType("A");
        var typeB = new PrimitiveType("B");

        // Inspection
        _env.Define("length", new FunctionType(new List<SSharpType> { listA }, SSharpType.Int));
        _env.Define("size", new FunctionType(new List<SSharpType> { listA }, SSharpType.Int));
        _env.Define("isEmpty", new FunctionType(new List<SSharpType> { listA }, SSharpType.Boolean));
        _env.Define("contains", new FunctionType(new List<SSharpType> { typeA, listA }, SSharpType.Boolean));

        // Transformation
        var mapFuncType = new FunctionType(new List<SSharpType> { typeA }, typeB);
        _env.Define("map", new FunctionType(new List<SSharpType> { mapFuncType, listA }, listB));

        var filterFuncType = new FunctionType(new List<SSharpType> { typeA }, SSharpType.Boolean);
        _env.Define("filter", new FunctionType(new List<SSharpType> { filterFuncType, listA }, listA));

        var flatMapFuncType = new FunctionType(new List<SSharpType> { typeA }, listB);
        _env.Define("flatMap", new FunctionType(new List<SSharpType> { flatMapFuncType, listA }, listB));

        _env.Define("reverse", new FunctionType(new List<SSharpType> { listA }, listA));
        _env.Define("concat", new FunctionType(new List<SSharpType> { listA, listA }, listA));

        // Reduction
        var foldLeftFuncType = new FunctionType(new List<SSharpType> { typeB, typeA }, typeB);
        _env.Define("foldLeft", new FunctionType(new List<SSharpType> { typeB, foldLeftFuncType, listA }, typeB));

        var foldRightFuncType = new FunctionType(new List<SSharpType> { typeA, typeB }, typeB);
        _env.Define("foldRight", new FunctionType(new List<SSharpType> { typeB, foldRightFuncType, listA }, typeB));

        _env.Define("sum", new FunctionType(new List<SSharpType> { listAny }, SSharpType.Int));
        _env.Define("product", new FunctionType(new List<SSharpType> { listAny }, SSharpType.Int));

        var reduceFuncType = new FunctionType(new List<SSharpType> { typeA, typeA }, typeA);
        _env.Define("reduce", new FunctionType(new List<SSharpType> { reduceFuncType, listA }, typeA));

        // Subsets
        _env.Define("take", new FunctionType(new List<SSharpType> { SSharpType.Int, listA }, listA));
        _env.Define("drop", new FunctionType(new List<SSharpType> { SSharpType.Int, listA }, listA));

        var predicateType = new FunctionType(new List<SSharpType> { typeA }, SSharpType.Boolean);
        _env.Define("takeWhile", new FunctionType(new List<SSharpType> { predicateType, listA }, listA));
        _env.Define("dropWhile", new FunctionType(new List<SSharpType> { predicateType, listA }, listA));

        // Combination
        var tuple2AB = new GenericType("Tuple2", new List<SSharpType> { typeA, typeB });
        var listTuple2 = new GenericType("List", new List<SSharpType> { tuple2AB });
        _env.Define("zip", new FunctionType(new List<SSharpType> { listA, listB }, listTuple2));

        var zipWithFuncType = new FunctionType(new List<SSharpType> { typeA, typeB }, listC);
        _env.Define("zipWith", new FunctionType(new List<SSharpType> { zipWithFuncType, listA, listB }, listC));

        // Extended Prelude Functions for List, Option, Set, Map, Tuple & Combinators
        var optA = new GenericType("Option", new List<SSharpType> { typeA });
        var setA = new GenericType("Set", new List<SSharpType> { typeA });
        var mapAB = new GenericType("Map", new List<SSharpType> { typeA, typeB });

        _env.Define("headOption", new FunctionType(new List<SSharpType> { listA }, optA));
        _env.Define("tailOption", new FunctionType(new List<SSharpType> { listA }, new GenericType("Option", new List<SSharpType> { listA })));
        _env.Define("uncons", new FunctionType(new List<SSharpType> { listA }, new GenericType("Option", new List<SSharpType> { tuple2AB })));
        _env.Define("init", new FunctionType(new List<SSharpType> { listA }, listA));
        _env.Define("last", new FunctionType(new List<SSharpType> { listA }, typeA));
        _env.Define("forall", new FunctionType(new List<SSharpType> { predicateType, listA }, SSharpType.Boolean));
        _env.Define("exists", new FunctionType(new List<SSharpType> { predicateType, listA }, SSharpType.Boolean));
        _env.Define("append", new FunctionType(new List<SSharpType> { typeA, listA }, listA));
        _env.Define("appended", new FunctionType(new List<SSharpType> { typeA, listA }, listA));
        _env.Define("prepend", new FunctionType(new List<SSharpType> { typeA, listA }, listA));
        _env.Define("prepended", new FunctionType(new List<SSharpType> { typeA, listA }, listA));
        _env.Define("flatten", new FunctionType(new List<SSharpType> { SSharpType.Any }, SSharpType.Any));

        _env.Define("isDefined", new FunctionType(new List<SSharpType> { optA }, SSharpType.Boolean));
        _env.Define("isSome", new FunctionType(new List<SSharpType> { optA }, SSharpType.Boolean));
        _env.Define("isNone", new FunctionType(new List<SSharpType> { optA }, SSharpType.Boolean));
        _env.Define("getOrElse", new FunctionType(new List<SSharpType> { typeA, optA }, typeA));

        var eitherLR = new GenericType("Either", new List<SSharpType> { typeA, typeB });
        _env.Define("isLeft", new FunctionType(new List<SSharpType> { eitherLR }, SSharpType.Boolean));
        _env.Define("isRight", new FunctionType(new List<SSharpType> { eitherLR }, SSharpType.Boolean));
        _env.Define("mapEither", new FunctionType(new List<SSharpType> { new FunctionType(new List<SSharpType> { typeB }, listC), eitherLR }, new GenericType("Either", new List<SSharpType> { typeA, listC })));
        _env.Define("mapLeft", new FunctionType(new List<SSharpType> { new FunctionType(new List<SSharpType> { typeA }, listC), eitherLR }, new GenericType("Either", new List<SSharpType> { listC, typeB })));


        _env.Define("insert", new FunctionType(new List<SSharpType> { typeA, setA }, setA));
        _env.Define("incl", new FunctionType(new List<SSharpType> { typeA, setA }, setA));
        _env.Define("delete", new FunctionType(new List<SSharpType> { typeA, setA }, setA));
        _env.Define("excl", new FunctionType(new List<SSharpType> { typeA, setA }, setA));
        _env.Define("union", new FunctionType(new List<SSharpType> { setA, setA }, setA));
        _env.Define("intersect", new FunctionType(new List<SSharpType> { setA, setA }, setA));
        _env.Define("diff", new FunctionType(new List<SSharpType> { setA, setA }, setA));
        _env.Define("toList", new FunctionType(new List<SSharpType> { SSharpType.Any }, listA));

        _env.Define("get", new FunctionType(new List<SSharpType> { typeA, mapAB }, optA));
        _env.Define("updated", new FunctionType(new List<SSharpType> { typeA, typeB, mapAB }, mapAB));
        _env.Define("removed", new FunctionType(new List<SSharpType> { typeA, mapAB }, mapAB));
        _env.Define("keys", new FunctionType(new List<SSharpType> { mapAB }, setA));
        _env.Define("values", new FunctionType(new List<SSharpType> { mapAB }, listB));

        _env.Define("fst", new FunctionType(new List<SSharpType> { tuple2AB }, typeA));
        _env.Define("snd", new FunctionType(new List<SSharpType> { tuple2AB }, typeB));
        _env.Define("id", new FunctionType(new List<SSharpType> { typeA }, typeA));
        _env.Define("constVal", new FunctionType(new List<SSharpType> { typeA, typeB }, typeA));

        var funcBC = new FunctionType(new List<SSharpType> { typeB }, listC);
        var funcAB = new FunctionType(new List<SSharpType> { typeA }, typeB);
        var funcAC = new FunctionType(new List<SSharpType> { typeA }, listC);
        _env.Define("compose", new FunctionType(new List<SSharpType> { funcBC, funcAB }, funcAC));
    }

    private void Error(int line, int col, string message)
    {
        Errors.Add($"[{line}:{col}] Type Error: {message}");
    }

    public void Check(Program program)
    {
        // First pass: Register all traits and classes
        foreach (var decl in program.Decls)
        {
            if (decl is TraitDecl trait)
            {
                _traits[trait.Name] = trait;
            }
            else if (decl is ClassDecl cls)
            {
                _classes[cls.Name] = cls;

                // If it is a case class, register constructor function/method in env
                // e.g. Cons(head: T, tail: List[T]) has constructor function
                if (cls.IsCase && cls.ConstructorParams.Count > 0)
                {
                    // For generics, we can represent constructor type
                    // In SSharp, case class constructor can be called like a function
                    // Let's assume generic params are mapped. SSharp Type Checker simplified:
                    // We bind constructor name to a function type or special constructor type.
                    // For simplified v1, we can bind to a FunctionType taking the constructor params
                    // mapping parameter types to SSharpType.
                    var paramTypes = new List<SSharpType>();
                    foreach (var p in cls.ConstructorParams)
                    {
                        paramTypes.Add(ResolveType(p.Type));
                    }
                    var retType = cls.TypeParams.Count > 0
                        ? new GenericType(cls.Name, cls.TypeParams.ConvertAll(tp => (SSharpType)new PrimitiveType(tp.Name)))
                        : (SSharpType)new PrimitiveType(cls.Name);

                    _env.Define(cls.Name, new FunctionType(paramTypes, retType));
                }
                else if (cls.IsCase && cls.ConstructorParams.Count == 0)
                {
                    // Case object Nil: registered as value Nil: List[Nothing] / List[Any]
                    var retType = cls.ExtendsType != null ? ResolveType(cls.ExtendsType) : new PrimitiveType(cls.Name);
                    _env.Define(cls.Name, retType);
                }
            }
            else if (decl is TypeAliasDecl alias)
            {
                // Register type alias for transparent expansion in ResolveType
                _typeAliases[alias.Name] = alias;
            }
            else if (decl is DataDecl data)
            {
                // Register native ADT sum type as a trait
                _traits[data.Name] = new TraitDecl(data.Name, data.TypeParams, data.Line, data.Column);

                var extendsNode = new TypeNode(data.Name, data.TypeParams.ConvertAll(tp => new TypeNode(tp.Name)));
                var dataRetType = data.TypeParams.Count > 0
                    ? (SSharpType)new GenericType(data.Name, data.TypeParams.ConvertAll(tp => (SSharpType)new PrimitiveType(tp.Name)))
                    : (SSharpType)new PrimitiveType(data.Name);

                foreach (var ctor in data.Constructors)
                {
                    var clsDecl = new ClassDecl(ctor.Name, data.TypeParams, ctor.Params, extendsNode, IsCase: true, ctor.Line, ctor.Column);
                    _classes[ctor.Name] = clsDecl;

                    if (ctor.Params.Count > 0)
                    {
                        var paramTypes = new List<SSharpType>();
                        foreach (var p in ctor.Params)
                        {
                            paramTypes.Add(ResolveType(p.Type));
                        }
                        _env.Define(ctor.Name, new FunctionType(paramTypes, dataRetType));

                        // Generate pure selector functions: fieldName(adt: Data) -> FieldType
                        foreach (var p in ctor.Params)
                        {
                            SSharpType fieldType = ResolveType(p.Type);
                            _env.Define(p.Name, new FunctionType(new List<SSharpType> { dataRetType }, fieldType));
                        }
                    }
                    else
                    {
                        // Parameterless constructor (e.g. Nil, Empty)
                        _env.Define(ctor.Name, dataRetType);
                    }
                }
            }
        }


        // Validate variance positions for all traits and classes
        foreach (var decl in program.Decls)
        {
            if (decl is TraitDecl traitDecl)
            {
                ValidateVariancePositions(traitDecl.TypeParams, traitDecl.Line, traitDecl.Column);
            }
            else if (decl is ClassDecl classDecl)
            {
                ValidateClassVariancePositions(classDecl);
            }
        }

        // Second pass: Check declarations
        foreach (var decl in program.Decls)
        {
            CheckDecl(decl);
        }
    }

    private void CheckDecl(Decl decl)
    {
        switch (decl)
        {
            case ImportDecl:
                break; // Handled dynamically or by compiler code generation

            case TraitDecl:
                break; // Registered in first pass

            case ClassDecl:
                break; // Registered in first pass

            case ValDecl valDecl:
                SSharpType valType = CheckExpr(valDecl.Value);
                if (valDecl.Type != null)
                {
                    SSharpType expectedType = ResolveType(valDecl.Type);
                    SpecializeNilOrNone(valDecl.Value, expectedType);
                    if (valDecl.Value is IdentifierExpr valId && (valId.Name == "Nil" || valId.Name == "None"))
                    {
                        ResolvedTypes[valDecl.Value] = expectedType;
                        valType = expectedType;
                    }
                    if (!IsSubtype(valType, expectedType))
                    {
                        Error(valDecl.Line, valDecl.Column, $"Type mismatch: Val '{valDecl.Name}' expected {expectedType}, but got {valType}.");
                    }
                    _env.Define(valDecl.Name, expectedType);
                }
                else
                {
                    _env.Define(valDecl.Name, valType);
                }
                break;

            case FunDecl funDecl:
                // Create function environment
                var prevEnv = _env;
                _env = new Env(prevEnv);

                // Define type parameters in local env as any/primitive types
                foreach (var tp in funDecl.TypeParams)
                {
                    _env.Define(tp.Name, new PrimitiveType(tp.Name));
                }

                // Define params in function environment
                var paramTypesList = new List<SSharpType>();
                foreach (var param in funDecl.Params)
                {
                    SSharpType pType = ResolveType(param.Type);
                    SSharpType pBodyType = pType is ByNameType bt ? bt.UnderType : pType;
                    _env.Define(param.Name, pBodyType);
                    paramTypesList.Add(pType);
                }

                // If return type is specified, resolve it
                SSharpType? expectedRetType = funDecl.ReturnType != null ? ResolveType(funDecl.ReturnType) : null;

                // Define function in outer environment beforehand to support recursion
                if (expectedRetType != null)
                {
                    prevEnv.Define(funDecl.Name, new FunctionType(paramTypesList, expectedRetType));
                }

                // Check function body
                SSharpType bodyType = CheckExpr(funDecl.Body);

                if (expectedRetType != null)
                {
                    SpecializeNilOrNone(funDecl.Body, expectedRetType);

                    if (!IsSubtype(bodyType, expectedRetType))
                    {
                        Error(funDecl.Line, funDecl.Column, $"Type mismatch in function '{funDecl.Name}': expected return type {expectedRetType}, but got {bodyType}.");
                    }
                }
                else
                {
                    expectedRetType = bodyType;
                }

                if (funDecl.IsTailRec)
                {
                    int recursiveCallCount = 0;
                    ValidateTailCalls(funDecl.Body, funDecl.Name, true, ref recursiveCallCount);
                    if (recursiveCallCount == 0)
                    {
                        Error(funDecl.Line, funDecl.Column, $"Could not optimize @tailrec annotated function '{funDecl.Name}': it contains no recursive calls.");
                    }
                }

                // Restore environment
                _env = prevEnv;

                // Bind function in outer environment
                _env.Define(funDecl.Name, new FunctionType(paramTypesList, expectedRetType));
                break;

            case ExprDecl exprDecl:
                CheckExpr(exprDecl.Expression);
                break;

            case TypeAliasDecl:
                break; // Registered in first pass; transparent — no code emitted

            case DataDecl:
                break; // Registered in first pass; generates constructors and selectors

            default:
                throw new Exception($"Unknown declaration type: {decl.GetType().Name}");
        }
    }

    public Dictionary<Expr, SSharpType> ResolvedTypes { get; } = new();

    private SSharpType CheckExpr(Expr expr)
    {
        SSharpType result = CheckExprInternal(expr);
        ResolvedTypes[expr] = result;
        return result;
    }

    private SSharpType CheckExprInternal(Expr expr)
    {
        switch (expr)
        {
            case LiteralExpr lit:
                return lit.Type switch
                {
                    TokenType.IntLiteral => SSharpType.Int,
                    TokenType.DoubleLiteral => SSharpType.Double,
                    TokenType.StringLiteral => SSharpType.String,
                    TokenType.True or TokenType.False => SSharpType.Boolean,
                    _ => SSharpType.Any
                };

            case UnitExpr:
                return SSharpType.Unit;

            case TupleExpr tup:
                {
                    if (tup.Elements.Count < 2 || tup.Elements.Count > 8)
                    {
                        Error(tup.Line, tup.Column, $"Tuples must have between 2 and 8 elements, got {tup.Elements.Count}.");
                    }
                    var elemTypes = new List<SSharpType>();
                    foreach (var elem in tup.Elements)
                    {
                        elemTypes.Add(CheckExpr(elem));
                    }
                    return new GenericType($"Tuple{tup.Elements.Count}", elemTypes);
                }

            case IdentifierExpr id:
                // 'null' is a special built-in literal
                if (id.Name == "null")
                    return SSharpType.Any;

                if (_env.Lookup(id.Name, out SSharpType type))
                {
                    return type;
                }
                // Check if it matches a case object or class name
                if (_classes.TryGetValue(id.Name, out var cls) && cls.IsCase && cls.ConstructorParams.Count == 0)
                {
                    return new PrimitiveType(cls.Name);
                }
                Error(id.Line, id.Column, $"Identifier '{id.Name}' not found in current scope.");
                return SSharpType.Any;

            case BinaryExpr bin:
                SSharpType lhsType = CheckExpr(bin.Lhs);
                SSharpType rhsType = bin.Op.Type == TokenType.Dot ? SSharpType.Any : CheckExpr(bin.Rhs);

                // Arithmetic operators
                if (bin.Op.Type is TokenType.Plus or TokenType.Minus or TokenType.Asterisk or TokenType.Slash or TokenType.Percent)
                {
                    if (lhsType == SSharpType.Int && rhsType == SSharpType.Int) return SSharpType.Int;
                    if (lhsType == SSharpType.Double || rhsType == SSharpType.Double)
                    {
                        if ((lhsType == SSharpType.Int || lhsType == SSharpType.Double) &&
                            (rhsType == SSharpType.Int || rhsType == SSharpType.Double))
                        {
                            return SSharpType.Double;
                        }
                    }
                    if (bin.Op.Type == TokenType.Plus && (lhsType == SSharpType.String || rhsType == SSharpType.String))
                    {
                        return SSharpType.String; // String concatenation
                    }
                    Error(bin.Op.Line, bin.Op.Column, $"Operator '{bin.Op.Lexeme}' cannot be applied to types {lhsType} and {rhsType}.");
                    return SSharpType.Any;
                }

                // Comparison operators
                if (bin.Op.Type is TokenType.LessThan or TokenType.LessOrEqual or TokenType.GreaterThan or TokenType.GreaterOrEqual)
                {
                    if ((lhsType == SSharpType.Int || lhsType == SSharpType.Double) &&
                        (rhsType == SSharpType.Int || rhsType == SSharpType.Double))
                    {
                        return SSharpType.Boolean;
                    }
                    Error(bin.Op.Line, bin.Op.Column, $"Operator '{bin.Op.Lexeme}' cannot be applied to types {lhsType} and {rhsType}.");
                    return SSharpType.Boolean;
                }

                // Equality operators
                if (bin.Op.Type is TokenType.Equals or TokenType.NotEquals)
                {
                    return SSharpType.Boolean;
                }

                // Cons operator (::)
                if (bin.Op.Type == TokenType.ColonColon)
                {
                    if (bin.Rhs is IdentifierExpr rhsId && (rhsId.Name == "Nil" || rhsId.Name == "None"))
                    {
                        var inferredListType = new GenericType("List", new List<SSharpType> { lhsType });
                        ResolvedTypes[rhsId] = inferredListType;
                        rhsType = inferredListType;
                    }

                    if (rhsType is GenericType rhsGt && (rhsGt.Name == "List" || rhsGt.Name == "Cons" || rhsGt.Name == "Nil"))
                    {
                        SSharpType listElemType = rhsGt.TypeArgs.Count > 0 ? rhsGt.TypeArgs[0] : SSharpType.Any;
                        if (listElemType == SSharpType.Any)
                        {
                            var updatedListType = new GenericType("List", new List<SSharpType> { lhsType });
                            ResolvedTypes[bin.Rhs] = updatedListType;
                            return updatedListType;
                        }
                        if (IsSubtype(lhsType, listElemType))
                        {
                            return new GenericType("List", new List<SSharpType> { listElemType });
                        }
                        if (IsSubtype(listElemType, lhsType))
                        {
                            return new GenericType("List", new List<SSharpType> { lhsType });
                        }
                        return new GenericType("List", new List<SSharpType> { SSharpType.Any });
                    }
                    if (rhsType == SSharpType.Any)
                    {
                        return new GenericType("List", new List<SSharpType> { lhsType });
                    }
                    Error(bin.Op.Line, bin.Op.Column, $"Operator '::' expects a List on the right-hand side, but got {rhsType}.");
                    return new GenericType("List", new List<SSharpType> { lhsType });
                }

                // Dot operator (.) - function composition or field access
                if (bin.Op.Type == TokenType.Dot)
                {
                    // If RHS is an identifier, check first if LHS is a class/record/tuple that contains this member
                    if (bin.Rhs is IdentifierExpr memberId)
                    {
                        string member = memberId.Name;
                        if (lhsType is PrimitiveType pt && _classes.TryGetValue(pt.Name, out var receiverClass))
                        {
                            var field = receiverClass.ConstructorParams.FirstOrDefault(p => p.Name == member);
                            if (field != null) return ResolveType(field.Type);
                        }
                        else if (lhsType is GenericType gt && _classes.TryGetValue(gt.Name, out var receiverGenericClass))
                        {
                            var field = receiverGenericClass.ConstructorParams.FirstOrDefault(p => p.Name == member);
                            if (field != null)
                            {
                                var fieldType = ResolveType(field.Type);
                                var typeMap = new Dictionary<string, SSharpType>();
                                for (int i = 0; i < Math.Min(receiverGenericClass.TypeParams.Count, gt.TypeArgs.Count); i++)
                                {
                                    typeMap[receiverGenericClass.TypeParams[i].Name] = gt.TypeArgs[i];
                                }
                                return InstantiateType(fieldType, typeMap);
                            }
                        }
                        else if (lhsType is GenericType gtTuple && gtTuple.Name.StartsWith("Tuple") &&
                                 member.StartsWith("_") && int.TryParse(member.Substring(1), out int tupleIdx))
                        {
                            if (tupleIdx >= 1 && tupleIdx <= gtTuple.TypeArgs.Count)
                            {
                                return gtTuple.TypeArgs[tupleIdx - 1];
                            }
                        }
                    }

                    // Otherwise, it must be function composition: f . g
                    rhsType = CheckExpr(bin.Rhs);
                    if (lhsType is FunctionType fFt && rhsType is FunctionType gFt)
                    {
                        if (gFt.ParamTypes.Count == 0 || fFt.ParamTypes.Count == 0)
                        {
                            Error(bin.Op.Line, bin.Op.Column, "Cannot compose parameterless functions.");
                            return SSharpType.Any;
                        }
                        // f(g(x)): g's return type must match f's input parameter type
                        if (!IsSubtype(gFt.ReturnType, fFt.ParamTypes[0]))
                        {
                            Error(bin.Op.Line, bin.Op.Column,
                                $"Function composition type mismatch: cannot pass result of type {gFt.ReturnType} into parameter of type {fFt.ParamTypes[0]}.");
                        }
                        return new FunctionType(gFt.ParamTypes, fFt.ReturnType);
                    }

                    if (bin.Rhs is IdentifierExpr memberNotFoundId)
                    {
                        Error(bin.Op.Line, bin.Op.Column,
                            $"Member '{memberNotFoundId.Name}' not found on type '{lhsType}'. SSharp does not have instance methods; use free functions instead.");
                        return SSharpType.Any;
                    }

                    Error(bin.Op.Line, bin.Op.Column,
                        $"Operator '.' cannot be applied to types {lhsType} and {rhsType}.");
                    return SSharpType.Any;
                }

                Error(bin.Op.Line, bin.Op.Column, $"Unknown binary operator '{bin.Op.Lexeme}'.");
                return SSharpType.Any;

            case UnaryExpr unary:
                SSharpType operandType = CheckExpr(unary.Expr);
                if (unary.Op.Type == TokenType.Minus)
                {
                    if (operandType == SSharpType.Int) return SSharpType.Int;
                    if (operandType == SSharpType.Double) return SSharpType.Double;
                    Error(unary.Op.Line, unary.Op.Column, $"Operator '-' cannot be applied to type {operandType}.");
                    return SSharpType.Any;
                }
                if (unary.Op.Type == TokenType.Bang)
                {
                    if (operandType == SSharpType.Boolean) return SSharpType.Boolean;
                    Error(unary.Op.Line, unary.Op.Column, $"Operator '!' cannot be applied to type {operandType}.");
                    return SSharpType.Boolean;
                }
                Error(unary.Op.Line, unary.Op.Column, $"Unknown unary operator '{unary.Op.Lexeme}'.");
                return SSharpType.Any;

            case BlockExpr block:
                var blockEnv = new Env(_env);
                var prevEnv = _env;
                _env = blockEnv;

                foreach (var elem in block.Elements)
                {
                    if (elem is Decl d) CheckDecl(d);
                    else if (elem is Expr e) CheckExpr(e);
                }

                SSharpType result = block.FinalExpr != null ? CheckExpr(block.FinalExpr) : SSharpType.Unit;
                _env = prevEnv;
                return result;

            case IfExpr condExpr:
                SSharpType condType = CheckExpr(condExpr.Condition);
                if (condType != SSharpType.Boolean)
                {
                    Error(condExpr.Line, condExpr.Column, $"If condition must be Boolean, but got {condType}.");
                }
                SSharpType thenType = CheckExpr(condExpr.ThenBranch);
                SSharpType elseType = CheckExpr(condExpr.ElseBranch);

                // If one branch is None/Nil and the other is Option[T]/List[T], specialize None/Nil to match
                if (condExpr.ThenBranch is IdentifierExpr thenId && (thenId.Name == "Nil" || thenId.Name == "None") && elseType is GenericType gtElse && gtElse.TypeArgs.Count > 0)
                {
                    ResolvedTypes[condExpr.ThenBranch] = gtElse;
                    thenType = gtElse;
                }
                if (condExpr.ElseBranch is IdentifierExpr elseId && (elseId.Name == "Nil" || elseId.Name == "None") && thenType is GenericType gtThen && gtThen.TypeArgs.Count > 0)
                {
                    ResolvedTypes[condExpr.ElseBranch] = gtThen;
                    elseType = gtThen;
                }

                return FindCommonSupertype(thenType, elseType);

            case CallExpr call:
                SSharpType calleeType = CheckExpr(call.Callee);
                if (calleeType is PrimitiveType factoryPt && factoryPt.Name == "ListFactory")
                {
                    SSharpType elementCommonType = SSharpType.Any;
                    if (call.Arguments.Count > 0)
                    {
                        elementCommonType = CheckExpr(call.Arguments[0]);
                        for (int i = 1; i < call.Arguments.Count; i++)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[i]);
                            if (IsSubtype(argType, elementCommonType)) { }
                            else if (IsSubtype(elementCommonType, argType))
                            {
                                elementCommonType = argType;
                            }
                            else
                            {
                                elementCommonType = SSharpType.Any;
                            }
                        }
                    }
                    return new GenericType("List", new List<SSharpType> { elementCommonType });
                }
                if (calleeType is PrimitiveType setPt && setPt.Name == "SetFactory")
                {
                    SSharpType elementType = SSharpType.Any;
                    if (call.Arguments.Count > 0)
                    {
                        elementType = CheckExpr(call.Arguments[0]);
                        for (int i = 1; i < call.Arguments.Count; i++)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[i]);
                            if (!IsSubtype(argType, elementType))
                            {
                                if (IsSubtype(elementType, argType)) elementType = argType;
                                else elementType = SSharpType.Any;
                            }
                        }
                    }
                    return new GenericType("Set", new List<SSharpType> { elementType });
                }
                if (calleeType is PrimitiveType mapPt && mapPt.Name == "MapFactory")
                {
                    // Arguments are Tuple2[K,V] calls; infer K and V from first entry
                    SSharpType keyType = SSharpType.Any;
                    SSharpType valType = SSharpType.Any;
                    if (call.Arguments.Count > 0)
                    {
                        SSharpType firstArgType = CheckExpr(call.Arguments[0]);
                        if (firstArgType is GenericType gt2 && gt2.Name == "Tuple2" && gt2.TypeArgs.Count == 2)
                        {
                            keyType = gt2.TypeArgs[0];
                            valType = gt2.TypeArgs[1];
                        }
                        for (int i = 1; i < call.Arguments.Count; i++)
                        {
                            CheckExpr(call.Arguments[i]);
                        }
                    }
                    return new GenericType("Map", new List<SSharpType> { keyType, valType });
                }
                if (calleeType is PrimitiveType optPt && optPt.Name == "OptionFactory")
                {
                    SSharpType valType = SSharpType.Any;
                    if (call.Arguments.Count > 0)
                    {
                        valType = CheckExpr(call.Arguments[0]);
                    }
                    return new GenericType("Option", new List<SSharpType> { valType });
                }
                if (call.Callee is IdentifierExpr calleeIdent)
                {
                    string fnName = calleeIdent.Name;
                    if (fnName == "head")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List" && gt.TypeArgs.Count > 0)
                            {
                                return gt.TypeArgs[0];
                            }
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "tail")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List")
                            {
                                return argType;
                            }
                        }
                        return new GenericType("List", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "headOption")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List" && gt.TypeArgs.Count > 0)
                            {
                                return new GenericType("Option", new List<SSharpType> { gt.TypeArgs[0] });
                            }
                        }
                        return new GenericType("Option", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "tailOption")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List")
                            {
                                return new GenericType("Option", new List<SSharpType> { argType });
                            }
                        }
                        return new GenericType("Option", new List<SSharpType> { new GenericType("List", new List<SSharpType> { SSharpType.Any }) });
                    }
                    if (fnName == "uncons")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List" && gt.TypeArgs.Count > 0)
                            {
                                var tupleType = new GenericType("Tuple2", new List<SSharpType> { gt.TypeArgs[0], gt });
                                return new GenericType("Option", new List<SSharpType> { tupleType });
                            }
                        }
                        return new GenericType("Option", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "init")
                    {
                        if (call.Arguments.Count > 0) return CheckExpr(call.Arguments[0]);
                        return new GenericType("List", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "last")
                    {
                        if (call.Arguments.Count > 0)
                        {
                            SSharpType argType = CheckExpr(call.Arguments[0]);
                            if (argType is GenericType gt && gt.Name == "List" && gt.TypeArgs.Count > 0)
                            {
                                return gt.TypeArgs[0];
                            }
                        }
                        return SSharpType.Any;
                    }
                    if (fnName is "size" or "length")
                    {
                        if (call.Arguments.Count > 0) CheckExpr(call.Arguments[0]);
                        return SSharpType.Int;
                    }
                    if (fnName is "isEmpty")
                    {
                        if (call.Arguments.Count > 0) CheckExpr(call.Arguments[0]);
                        return SSharpType.Boolean;
                    }
                    if (fnName is "isDefined" or "isSome" or "isNone" or "isLeft" or "isRight")
                    {
                        if (call.Arguments.Count > 0) CheckExpr(call.Arguments[0]);
                        return SSharpType.Boolean;
                    }
                    if (fnName is "forall" or "exists")
                    {
                        if (call.Arguments.Count > 0) CheckExpr(call.Arguments[0]);
                        if (call.Arguments.Count > 1) CheckExpr(call.Arguments[1]);
                        return SSharpType.Boolean;
                    }
                    if (fnName == "contains")
                    {
                        if (call.Arguments.Count > 0) CheckExpr(call.Arguments[0]);
                        if (call.Arguments.Count > 1) CheckExpr(call.Arguments[1]);
                        return SSharpType.Boolean;
                    }
                    if (fnName == "getOrElse")
                    {
                        if (call.Arguments.Count > 1)
                        {
                            SSharpType defType = CheckExpr(call.Arguments[0]);
                            SSharpType containerType = CheckExpr(call.Arguments[1]);
                            if (containerType is GenericType gt && gt.Name == "Option" && gt.TypeArgs.Count > 0)
                            {
                                return gt.TypeArgs[0];
                            }
                            if (containerType is GenericType gtEither && gtEither.Name == "Either" && gtEither.TypeArgs.Count > 1)
                            {
                                return gtEither.TypeArgs[1];
                            }
                            return defType;
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "mapEither")
                    {
                        if (call.Arguments.Count > 1)
                        {
                            SSharpType funcType = CheckExpr(call.Arguments[0]);
                            SSharpType eitherType = CheckExpr(call.Arguments[1]);
                            if (eitherType is GenericType gt && gt.Name == "Either" && gt.TypeArgs.Count == 2 && funcType is FunctionType ft)
                            {
                                return new GenericType("Either", new List<SSharpType> { gt.TypeArgs[0], ft.ReturnType });
                            }
                        }
                        return new GenericType("Either", new List<SSharpType> { SSharpType.Any, SSharpType.Any });
                    }
                    if (fnName == "mapLeft")
                    {
                        if (call.Arguments.Count > 1)
                        {
                            SSharpType funcType = CheckExpr(call.Arguments[0]);
                            SSharpType eitherType = CheckExpr(call.Arguments[1]);
                            if (eitherType is GenericType gt && gt.Name == "Either" && gt.TypeArgs.Count == 2 && funcType is FunctionType ft)
                            {
                                return new GenericType("Either", new List<SSharpType> { ft.ReturnType, gt.TypeArgs[1] });
                            }
                        }
                        return new GenericType("Either", new List<SSharpType> { SSharpType.Any, SSharpType.Any });
                    }
                    if (fnName is "append" or "appended")
                    {
                        if (call.Arguments.Count == 2)
                        {
                            SSharpType t1 = CheckExpr(call.Arguments[0]);
                            SSharpType t2 = CheckExpr(call.Arguments[1]);
                            if (t1 is GenericType gt1 && gt1.Name == "List") return t1;
                            if (t2 is GenericType gt2 && gt2.Name == "List") return t2;
                            return new GenericType("List", new List<SSharpType> { t1 });
                        }
                    }
                    if (fnName is "prepend" or "prepended")
                    {
                        if (call.Arguments.Count == 2)
                        {
                            SSharpType elemType = CheckExpr(call.Arguments[0]);
                            SSharpType listType = CheckExpr(call.Arguments[1]);
                            if (listType is GenericType gt && gt.Name == "List") return listType;
                            return new GenericType("List", new List<SSharpType> { elemType });
                        }
                    }
                    if (fnName is "insert" or "incl")
                    {
                        if (call.Arguments.Count == 2)
                        {
                            CheckExpr(call.Arguments[0]);
                            SSharpType setType = CheckExpr(call.Arguments[1]);
                            if (setType is GenericType gt && gt.Name == "Set") return setType;
                            return new GenericType("Set", new List<SSharpType> { SSharpType.Any });
                        }
                        if (call.Arguments.Count == 3)
                        {
                            CheckExpr(call.Arguments[0]);
                            CheckExpr(call.Arguments[1]);
                            SSharpType mapType = CheckExpr(call.Arguments[2]);
                            if (mapType is GenericType gt && gt.Name == "Map") return mapType;
                            return new GenericType("Map", new List<SSharpType> { SSharpType.Any, SSharpType.Any });
                        }
                    }
                    if (fnName == "updated")
                    {
                        if (call.Arguments.Count == 3)
                        {
                            CheckExpr(call.Arguments[0]);
                            CheckExpr(call.Arguments[1]);
                            SSharpType mapType = CheckExpr(call.Arguments[2]);
                            if (mapType is GenericType gt && gt.Name == "Map") return mapType;
                            return new GenericType("Map", new List<SSharpType> { SSharpType.Any, SSharpType.Any });
                        }
                    }
                    if (fnName is "delete" or "excl" or "removed")
                    {
                        if (call.Arguments.Count == 2)
                        {
                            CheckExpr(call.Arguments[0]);
                            SSharpType containerType = CheckExpr(call.Arguments[1]);
                            return containerType;
                        }
                    }
                    if (fnName is "union" or "intersect" or "diff")
                    {
                        if (call.Arguments.Count >= 2)
                        {
                            SSharpType s1 = CheckExpr(call.Arguments[0]);
                            CheckExpr(call.Arguments[1]);
                            return s1;
                        }
                    }
                    if (fnName == "get")
                    {
                        if (call.Arguments.Count >= 2)
                        {
                            CheckExpr(call.Arguments[0]);
                            SSharpType mapType = CheckExpr(call.Arguments[1]);
                            if (mapType is GenericType gt && gt.Name == "Map" && gt.TypeArgs.Count >= 2)
                            {
                                return new GenericType("Option", new List<SSharpType> { gt.TypeArgs[1] });
                            }
                        }
                        return new GenericType("Option", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "keys")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType mapType = CheckExpr(call.Arguments[0]);
                            if (mapType is GenericType gt && gt.Name == "Map" && gt.TypeArgs.Count >= 1)
                            {
                                return new GenericType("Set", new List<SSharpType> { gt.TypeArgs[0] });
                            }
                        }
                        return new GenericType("Set", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "values")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType mapType = CheckExpr(call.Arguments[0]);
                            if (mapType is GenericType gt && gt.Name == "Map" && gt.TypeArgs.Count >= 2)
                            {
                                return new GenericType("List", new List<SSharpType> { gt.TypeArgs[1] });
                            }
                        }
                        return new GenericType("List", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "toList")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType cType = CheckExpr(call.Arguments[0]);
                            if (cType is GenericType gt)
                            {
                                if (gt.Name == "Set" && gt.TypeArgs.Count >= 1)
                                {
                                    return new GenericType("List", new List<SSharpType> { gt.TypeArgs[0] });
                                }
                                if (gt.Name == "Map" && gt.TypeArgs.Count >= 2)
                                {
                                    var tupleType = new GenericType("Tuple2", new List<SSharpType> { gt.TypeArgs[0], gt.TypeArgs[1] });
                                    return new GenericType("List", new List<SSharpType> { tupleType });
                                }
                                if (gt.Name == "List") return cType;
                            }
                        }
                        return new GenericType("List", new List<SSharpType> { SSharpType.Any });
                    }
                    if (fnName == "flatten")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType outerType = CheckExpr(call.Arguments[0]);
                            if (outerType is GenericType gt && gt.TypeArgs.Count >= 1 && gt.TypeArgs[0] is GenericType innerGt)
                            {
                                return innerGt;
                            }
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "fst")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType tType = CheckExpr(call.Arguments[0]);
                            if (tType is GenericType gt && gt.Name.StartsWith("Tuple") && gt.TypeArgs.Count >= 1)
                            {
                                return gt.TypeArgs[0];
                            }
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "snd")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType tType = CheckExpr(call.Arguments[0]);
                            if (tType is GenericType gt && gt.Name.StartsWith("Tuple") && gt.TypeArgs.Count >= 2)
                            {
                                return gt.TypeArgs[1];
                            }
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "id")
                    {
                        if (call.Arguments.Count >= 1) return CheckExpr(call.Arguments[0]);
                        return SSharpType.Any;
                    }
                    if (fnName == "constVal")
                    {
                        if (call.Arguments.Count >= 1)
                        {
                            SSharpType a = CheckExpr(call.Arguments[0]);
                            if (call.Arguments.Count >= 2) CheckExpr(call.Arguments[1]);
                            return a;
                        }
                        return SSharpType.Any;
                    }
                    if (fnName == "compose")
                    {
                        if (call.Arguments.Count >= 2)
                        {
                            SSharpType fType = CheckExpr(call.Arguments[0]);
                            SSharpType gType = CheckExpr(call.Arguments[1]);
                            if (fType is FunctionType fFt && gType is FunctionType gFt)
                            {
                                if (fFt.ParamTypes.Count == 0 || gFt.ParamTypes.Count == 0)
                                {
                                    Error(call.Line, call.Column, "Cannot compose parameterless functions.");
                                    return SSharpType.Any;
                                }
                                if (!IsSubtype(gFt.ReturnType, fFt.ParamTypes[0]))
                                {
                                    Error(call.Line, call.Column,
                                        $"Function composition type mismatch: cannot pass result of type {gFt.ReturnType} into parameter of type {fFt.ParamTypes[0]}.");
                                }
                                return new FunctionType(gFt.ParamTypes, fFt.ReturnType);
                            }
                        }
                    }
                    if (fnName is "map" or "filter" or "flatMap")
                    {
                        if (call.Arguments.Count >= 2)
                        {
                            SSharpType arg1 = CheckExpr(call.Arguments[0]);
                            SSharpType container = CheckExpr(call.Arguments[1]);
                            if (container is GenericType cGt)
                            {
                                if (cGt.Name == "Option")
                                {
                                    if (fnName == "filter") return container;
                                    if (arg1 is FunctionType ft)
                                    {
                                        if (fnName == "map") return new GenericType("Option", new List<SSharpType> { ft.ReturnType });
                                        if (fnName == "flatMap") return ft.ReturnType;
                                    }
                                    return container;
                                }
                                if (cGt.Name == "Set")
                                {
                                    if (fnName == "filter") return container;
                                    if (arg1 is FunctionType ft)
                                    {
                                        if (fnName == "map") return new GenericType("Set", new List<SSharpType> { ft.ReturnType });
                                        if (fnName == "flatMap" && ft.ReturnType is GenericType retGt && retGt.Name == "Set") return retGt;
                                    }
                                    return container;
                                }
                                if (cGt.Name == "Map")
                                {
                                    if (fnName == "filter") return container;
                                    if (arg1 is FunctionType ft)
                                    {
                                        if (fnName == "map" && ft.ReturnType is GenericType retTuple && retTuple.Name == "Tuple2" && retTuple.TypeArgs.Count >= 2)
                                        {
                                            return new GenericType("Map", new List<SSharpType> { retTuple.TypeArgs[0], retTuple.TypeArgs[1] });
                                        }
                                        if (fnName == "flatMap" && ft.ReturnType is GenericType retMap && retMap.Name == "Map") return retMap;
                                    }
                                    return container;
                                }
                                if (cGt.Name == "Either" && cGt.TypeArgs.Count == 2)
                                {
                                    if (arg1 is FunctionType ft)
                                    {
                                        if (fnName == "map") return new GenericType("Either", new List<SSharpType> { cGt.TypeArgs[0], ft.ReturnType });
                                        if (fnName == "flatMap" && ft.ReturnType is GenericType retEither && retEither.Name == "Either") return retEither;
                                    }
                                    return container;
                                }
                            }
                        }
                    }
                }
                if (calleeType is FunctionType funType)
                {
                    int expectedCount = funType.ParamTypes.Count;
                    int actualCount = call.Arguments.Count;

                    if (actualCount > expectedCount)
                    {
                        Error(call.Line, call.Column, $"Function expected {expectedCount} arguments, but got {actualCount}.");
                    }

                    var typeSubst = new Dictionary<string, SSharpType>();

                    for (int i = 0; i < Math.Min(expectedCount, actualCount); i++)
                    {
                        SSharpType argType = CheckExpr(call.Arguments[i]);
                        SSharpType expected = funType.ParamTypes[i];
                        SSharpType expectedCheck = expected is ByNameType bt ? bt.UnderType : expected;
                        if (!MatchType(expectedCheck, argType, typeSubst))
                        {
                            Error(call.Line, call.Column, $"Argument {i + 1} type mismatch: expected {expectedCheck}, but got {argType}.");
                        }
                    }

                    SSharpType instantiatedRetType = typeSubst.Count > 0 
                        ? InstantiateType(funType.ReturnType, typeSubst) 
                        : funType.ReturnType;

                    if (actualCount < expectedCount)
                    {
                        var remainingParams = funType.ParamTypes.GetRange(actualCount, expectedCount - actualCount);
                        if (typeSubst.Count > 0)
                        {
                            remainingParams = remainingParams.ConvertAll(p => InstantiateType(p, typeSubst));
                        }
                        return new FunctionType(remainingParams, instantiatedRetType);
                    }

                    return instantiatedRetType;
                }
                // If it is a generic constructor check (e.g. Cons(1, Nil)), or a direct Type constructor call
                // represented by custom PrimitiveType (like List or Cons)
                if (calleeType is PrimitiveType ptType && _classes.TryGetValue(ptType.Name, out var targetCls))
                {
                    return new GenericType(targetCls.Name, new List<SSharpType>());
                }
                Error(call.Line, call.Column, $"Callee expression of type {calleeType} is not callable.");
                return SSharpType.Any;

            case LambdaExpr lambda:
                var lambdaEnv = new Env(_env);
                var prevLambdaEnv = _env;
                _env = lambdaEnv;

                var paramTypes = new List<SSharpType>();
                foreach (var p in lambda.Params)
                {
                    SSharpType pt = ResolveType(p.Type);
                    _env.Define(p.Name, pt);
                    paramTypes.Add(pt);
                }

                SSharpType returnType = CheckExpr(lambda.Body);
                _env = prevLambdaEnv;
                return new FunctionType(paramTypes, returnType);

            case MatchExpr match:
                SSharpType matchedType = CheckExpr(match.Expression);

                SSharpType? casesCommonType = null;
                foreach (var c in match.Cases)
                {
                    var caseEnv = new Env(_env);
                    var prevCaseEnv = _env;
                    _env = caseEnv;

                    BindPatternVariables(c.Pattern, matchedType);

                    // Type-check the guard expression (must be Boolean)
                    if (c.Guard != null)
                    {
                        CheckExpr(c.Guard);
                    }

                    SSharpType caseBodyType = CheckExpr(c.Body);

                    _env = prevCaseEnv;

                    casesCommonType = casesCommonType == null 
                        ? caseBodyType 
                        : FindCommonSupertype(casesCommonType, caseBodyType);
                }

                if (casesCommonType is GenericType commonGt && commonGt.TypeArgs.Count > 0 && commonGt.TypeArgs[0] != SSharpType.Any)
                {
                    foreach (var c in match.Cases)
                    {
                        SpecializeNilOrNone(c.Body, commonGt);
                    }
                }

                return casesCommonType ?? SSharpType.Unit;

            case ForExpr forExpr:
                {
                    if (forExpr.Enumerators.Count == 0 || forExpr.Enumerators[0] is not ForGenerator)
                    {
                        Error(forExpr.Line, forExpr.Column, "A for-comprehension must begin with a generator.");
                        return SSharpType.Any;
                    }

                    var forEnv = new Env(_env);
                    var prevForEnv = _env;
                    _env = forEnv;

                    string containerName = "List";

                    foreach (var enumerator in forExpr.Enumerators)
                    {
                        if (enumerator is ForGenerator gen)
                        {
                            SSharpType srcType = CheckExpr(gen.Source);
                            SSharpType elemType = SSharpType.Any;
                            if (srcType is GenericType gt && gt.TypeArgs.Count > 0)
                            {
                                containerName = gt.Name;
                                elemType = gt.TypeArgs[0];
                            }
                            else if (srcType is PrimitiveType pt && pt.Name == "Nil")
                            {
                                containerName = "List";
                                elemType = SSharpType.Any;
                            }
                            BindPatternVariables(gen.Pattern, elemType);
                        }
                        else if (enumerator is ForFilter filter)
                        {
                            SSharpType filterCondType = CheckExpr(filter.Condition);
                            if (filterCondType != SSharpType.Boolean)
                            {
                                Error(filter.Line, filter.Column, $"Filter condition in for-comprehension must be Boolean, but got {filterCondType}.");
                            }
                        }
                    }

                    SSharpType yieldType = CheckExpr(forExpr.YieldExpr);
                    _env = prevForEnv;

                    return new GenericType(containerName, new List<SSharpType> { yieldType });
                }


            case MemberAccessExpr memberAccess:
                {
                    SSharpType receiverType = CheckExpr(memberAccess.Receiver);
                    if (memberAccess.Arguments != null)
                    {
                        foreach (var arg in memberAccess.Arguments)
                        {
                            CheckExpr(arg);
                        }
                    }

                    // SSharp is purely functional: no OO methods on objects (like xs.map, xs.filter, xs.size, etc.).
                    // The only dot access permitted is field access on Case Classes / Records / ADTs.
                    if (memberAccess.Arguments != null)
                    {
                        Error(memberAccess.Line, memberAccess.Column,
                            $"Methods on objects are not supported in SSharp (found '{memberAccess.Member}(...)'). SSharp is purely functional; use free functions instead (e.g. {memberAccess.Member}(..., receiver)).");
                        return SSharpType.Any;
                    }

                    if (receiverType is PrimitiveType pt && _classes.TryGetValue(pt.Name, out var receiverClass))
                    {
                        var field = receiverClass.ConstructorParams.FirstOrDefault(p => p.Name == memberAccess.Member);
                        if (field != null)
                            return ResolveType(field.Type);
                    }
                    else if (receiverType is GenericType gt && _classes.TryGetValue(gt.Name, out var receiverGenericClass))
                    {
                        var field = receiverGenericClass.ConstructorParams.FirstOrDefault(p => p.Name == memberAccess.Member);
                        if (field != null)
                        {
                            var fieldType = ResolveType(field.Type);
                            var typeMap = new Dictionary<string, SSharpType>();
                            for (int i = 0; i < Math.Min(receiverGenericClass.TypeParams.Count, gt.TypeArgs.Count); i++)
                            {
                                typeMap[receiverGenericClass.TypeParams[i].Name] = gt.TypeArgs[i];
                            }
                            return InstantiateType(fieldType, typeMap);
                        }
                    }

                    if (receiverType is GenericType gtTuple && gtTuple.Name.StartsWith("Tuple") &&
                        memberAccess.Member.StartsWith("_") && int.TryParse(memberAccess.Member.Substring(1), out int tupleIdx))
                    {
                        if (tupleIdx >= 1 && tupleIdx <= gtTuple.TypeArgs.Count)
                        {
                            return gtTuple.TypeArgs[tupleIdx - 1];
                        }
                    }

                    Error(memberAccess.Line, memberAccess.Column,
                        $"Member '{memberAccess.Member}' not found on type '{receiverType}'. SSharp does not have instance methods; use free functions instead.");
                    return SSharpType.Any;
                }

            default:
                throw new Exception($"Unknown expression type: {expr.GetType().Name}");
        }
    }

    private void BindPatternVariables(Pattern pattern, SSharpType type)
    {
        switch (pattern)
        {
            case WildcardPattern:
                break;

            case LiteralPattern:
                break;

            case IdentifierPattern idPat:
                // Lowercase identifier binds the value of the match type
                _env.Define(idPat.Name, type);
                break;

            case ConstructorPattern consPat:
                // e.g. Cons(head, tail) matching against List[Int]
                // We lookup the case class definition
                if (_classes.TryGetValue(consPat.Name, out var clsDecl))
                {
                    // If matching List[Int] with Cons(h, t):
                    // head type is Int, tail type is List[Int].
                    // SSharp type checker retrieves constructor parameter types and binds subpatterns.
                    // For simple v1, we extract types from the case class declaration
                    // If the matched type is a GenericType (like List[Int]), we map the type parameters (like A -> Int)
                    var typeMap = new Dictionary<string, SSharpType>();
                    if (type is GenericType gt && clsDecl.ExtendsType != null && clsDecl.ExtendsType.TypeArgs.Count > 0)
                    {
                        // Match class type parameters
                        // Cons[A](head: A, tail: List[A]) extends List[A]
                        // Match Type is List[Int] -> A maps to Int
                        for (int i = 0; i < Math.Min(clsDecl.ExtendsType.TypeArgs.Count, gt.TypeArgs.Count); i++)
                        {
                            var extendsArg = clsDecl.ExtendsType.TypeArgs[i];
                            typeMap[extendsArg.Name] = gt.TypeArgs[i];
                        }
                    }

                    for (int i = 0; i < Math.Min(consPat.SubPatterns.Count, clsDecl.ConstructorParams.Count); i++)
                    {
                        var paramDecl = clsDecl.ConstructorParams[i];
                        SSharpType resolvedParamType = ResolveType(paramDecl.Type);
                        if (resolvedParamType is PrimitiveType pt && typeMap.TryGetValue(pt.Name, out var mappedType))
                        {
                            resolvedParamType = mappedType;
                        }
                        else if (resolvedParamType is GenericType genType)
                        {
                            // Map type parameters inside generic arguments e.g., List[A] -> List[Int]
                            var mappedArgs = new List<SSharpType>();
                            foreach (var arg in genType.TypeArgs)
                            {
                                if (arg is PrimitiveType argPt && typeMap.TryGetValue(argPt.Name, out var mArg))
                                {
                                    mappedArgs.Add(mArg);
                                }
                                else
                                {
                                    mappedArgs.Add(arg);
                                }
                            }
                            resolvedParamType = new GenericType(genType.Name, mappedArgs);
                        }

                        BindPatternVariables(consPat.SubPatterns[i], resolvedParamType);
                    }
                }
                else if (consPat.Name.StartsWith("Tuple") && type is GenericType tupGt && tupGt.Name == consPat.Name)
                {
                    for (int i = 0; i < Math.Min(consPat.SubPatterns.Count, tupGt.TypeArgs.Count); i++)
                    {
                        BindPatternVariables(consPat.SubPatterns[i], tupGt.TypeArgs[i]);
                    }
                }
                break;

            case TuplePattern tupPat:
                {
                    int arity = tupPat.Elements.Count;
                    if (type is GenericType gt && (gt.Name == $"Tuple{arity}" || gt.Name == "Tuple" + arity))
                    {
                        for (int i = 0; i < Math.Min(arity, gt.TypeArgs.Count); i++)
                        {
                            BindPatternVariables(tupPat.Elements[i], gt.TypeArgs[i]);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < arity; i++)
                        {
                            BindPatternVariables(tupPat.Elements[i], SSharpType.Any);
                        }
                    }
                    break;
                }

            case AsPattern asPat:
                // Bind the whole matched value to the alias name, then recurse into the sub-pattern.
                _env.Define(asPat.Name, type);
                BindPatternVariables(asPat.SubPattern, type);
                break;
        }
    }


    private SSharpType ResolveType(TypeNode node)
    {
        if (node.IsLazy)
        {
            var nonLazyNode = node with { IsLazy = false };
            return new ByNameType(ResolveType(nonLazyNode));
        }

        // Transparent type alias expansion (e.g. Predicate[Int] → Fun[Int, Boolean])
        if (_typeAliases.TryGetValue(node.Name, out var alias))
        {
            TypeNode target = alias.Target;
            // If the alias has type parameters, substitute them with the provided type args
            if (alias.TypeParams.Count > 0 && node.TypeArgs.Count == alias.TypeParams.Count)
            {
                var subst = new Dictionary<string, TypeNode>();
                for (int i = 0; i < alias.TypeParams.Count; i++)
                {
                    subst[alias.TypeParams[i].Name] = node.TypeArgs[i];
                }
                target = SubstituteTypeNode(target, subst);
            }
            return ResolveType(target);
        }

        if (node.Name == "Int") return SSharpType.Int;
        if (node.Name == "Double") return SSharpType.Double;
        if (node.Name == "String") return SSharpType.String;
        if (node.Name == "Boolean") return SSharpType.Boolean;
        if (node.Name == "Unit") return SSharpType.Unit;
        if (node.Name == "Any") return SSharpType.Any;

        // Function type: Fun[ParamTypes..., ReturnType]
        if (node.Name == "Fun" && node.TypeArgs.Count >= 2)
        {
            var paramTypes = new List<SSharpType>();
            for (int i = 0; i < node.TypeArgs.Count - 1; i++)
            {
                paramTypes.Add(ResolveType(node.TypeArgs[i]));
            }
            var retType = ResolveType(node.TypeArgs[^1]);
            return new FunctionType(paramTypes, retType);
        }

        var args = new List<SSharpType>();
        foreach (var arg in node.TypeArgs)
        {
            args.Add(ResolveType(arg));
        }

        if (args.Count > 0)
        {
            return new GenericType(node.Name, args);
        }
        return new PrimitiveType(node.Name);
    }

    /// <summary>
    /// Recursively substitutes free type variable names in a TypeNode using the given map.
    /// Used when expanding parameterized type aliases.
    /// </summary>
    private static TypeNode SubstituteTypeNode(TypeNode node, Dictionary<string, TypeNode> subst)
    {
        // Substitute a bare type variable (no type args)
        if (node.TypeArgs.Count == 0 && subst.TryGetValue(node.Name, out var replacement))
        {
            return node.IsLazy ? replacement with { IsLazy = true } : replacement;
        }
        // Recursively substitute inside type args
        var newArgs = node.TypeArgs.ConvertAll(arg => SubstituteTypeNode(arg, subst));
        return node with { TypeArgs = newArgs };
    }


    private bool IsSubtype(SSharpType sub, SSharpType super)
    {
        if (super == SSharpType.Any) return true;
        if (super is PrimitiveType pt && pt.Name.Length == 1 && char.IsUpper(pt.Name[0])) return true;
        if (sub == super) return true;

        if (sub is PrimitiveType subPt && super is PrimitiveType superPt)
        {
            // Number conversion
            if (subPt == SSharpType.Int && superPt == SSharpType.Double) return true;

            // Class inheritance: non-generic class extends non-generic parent
            if (_classes.TryGetValue(subPt.Name, out var cls) && cls.ExtendsType != null)
            {
                if (cls.ExtendsType.Name == superPt.Name) return true;
                // Transitive: check if parent is also a subtype of super
                var parentType = ResolveType(cls.ExtendsType);
                if (IsSubtype(parentType, super)) return true;
            }
        }

        if (sub is GenericType subGt && super is GenericType superGt)
        {
            if (subGt.Name != superGt.Name)
            {
                // e.g. Cons[Int] <: List[Int]: instantiate the parent type and compare
                if (_classes.TryGetValue(subGt.Name, out var cls) && cls.ExtendsType != null)
                {
                    // Build a substitution map: class type params -> actual type args of sub
                    var typeMap = new System.Collections.Generic.Dictionary<string, SSharpType>();
                    for (int i = 0; i < Math.Min(cls.TypeParams.Count, subGt.TypeArgs.Count); i++)
                    {
                        typeMap[cls.TypeParams[i].Name] = subGt.TypeArgs[i];
                    }

                    // Instantiate the parent type with the substitution
                    SSharpType instantiatedParent = InstantiateType(ResolveType(cls.ExtendsType), typeMap);

                    // Now check if the instantiated parent is a subtype of super
                    return IsSubtype(instantiatedParent, super);
                }
                return false;
            }
            if (subGt.TypeArgs.Count != superGt.TypeArgs.Count) return false;

            if (subGt.Name.StartsWith("Tuple"))
            {
                for (int i = 0; i < subGt.TypeArgs.Count; i++)
                {
                    if (!IsSubtype(subGt.TypeArgs[i], superGt.TypeArgs[i])) return false;
                }
                return true;
            }

            List<TypeParam>? declaredParams = null;
            if (_traits.TryGetValue(subGt.Name, out var traitDecl))
            {
                declaredParams = traitDecl.TypeParams;
            }
            else if (_classes.TryGetValue(subGt.Name, out var classDecl))
            {
                declaredParams = classDecl.TypeParams;
            }

            for (int i = 0; i < subGt.TypeArgs.Count; i++)
            {
                var variance = (declaredParams != null && i < declaredParams.Count) 
                    ? declaredParams[i].Variance 
                    : Variance.Invariant;

                switch (variance)
                {
                    case Variance.Covariant:
                        if (subGt.TypeArgs[i] == SSharpType.Any && (subGt.Name is "Option" or "List" or "Some" or "None" or "Cons" or "Nil" or "Either" or "Left" or "Right"))
                        {
                            // None / Nil / Left / Right with Any element type acts as bottom type for covariant structures
                            continue;
                        }
                        if (!IsSubtype(subGt.TypeArgs[i], superGt.TypeArgs[i])) return false;
                        break;
                    case Variance.Contravariant:
                        if (!IsSubtype(superGt.TypeArgs[i], subGt.TypeArgs[i])) return false;
                        break;
                    case Variance.Invariant:
                        if (!IsSubtype(subGt.TypeArgs[i], superGt.TypeArgs[i]) || !IsSubtype(superGt.TypeArgs[i], subGt.TypeArgs[i])) return false;
                        break;
                }
            }
            return true;
        }

        // GenericType sub <: PrimitiveType super: check if the base name matches (e.g. class Foo[+A] extends Bar)
        if (sub is GenericType subGt2 && super is PrimitiveType superPt2)
        {
            if (_classes.TryGetValue(subGt2.Name, out var cls2) && cls2.ExtendsType != null)
            {
                var typeMap = new System.Collections.Generic.Dictionary<string, SSharpType>();
                for (int i = 0; i < Math.Min(cls2.TypeParams.Count, subGt2.TypeArgs.Count); i++)
                {
                    typeMap[cls2.TypeParams[i].Name] = subGt2.TypeArgs[i];
                }
                SSharpType instantiatedParent = InstantiateType(ResolveType(cls2.ExtendsType), typeMap);
                return IsSubtype(instantiatedParent, super);
            }
        }

        // FunctionType structural equality
        if (sub is FunctionType subFt && super is FunctionType superFt)
        {
            if (subFt.ParamTypes.Count != superFt.ParamTypes.Count) return false;
            for (int i = 0; i < subFt.ParamTypes.Count; i++)
            {
                // contravariant in params
                if (!IsSubtype(superFt.ParamTypes[i], subFt.ParamTypes[i])) return false;
            }
            return IsSubtype(subFt.ReturnType, superFt.ReturnType);
        }

        return false;
    }

    private SSharpType FindCommonSupertype(SSharpType a, SSharpType b)
    {
        if (a == b) return a;
        if (IsSubtype(a, b)) return b;
        if (IsSubtype(b, a)) return a;

        if (a is GenericType gtA && b is GenericType gtB && gtA.Name == gtB.Name && gtA.TypeArgs.Count == gtB.TypeArgs.Count)
        {
            if (gtA.Name is "Option" or "List" or "Some" or "Cons" or "Nil" or "None" or "Either" or "Left" or "Right")
            {
                string targetName = (gtA.Name is "Some" or "None") ? "Option" : (gtA.Name is "Cons" or "Nil" ? "List" : (gtA.Name is "Left" or "Right" ? "Either" : gtA.Name));
                var commonArgs = new List<SSharpType>();
                for (int i = 0; i < gtA.TypeArgs.Count; i++)
                {
                    if (gtA.TypeArgs[i] == SSharpType.Any && gtB.TypeArgs[i] != SSharpType.Any)
                        commonArgs.Add(gtB.TypeArgs[i]);
                    else if (gtB.TypeArgs[i] == SSharpType.Any && gtA.TypeArgs[i] != SSharpType.Any)
                        commonArgs.Add(gtA.TypeArgs[i]);
                    else
                        commonArgs.Add(FindCommonSupertype(gtA.TypeArgs[i], gtB.TypeArgs[i]));
                }
                return new GenericType(targetName, commonArgs);
            }
        }

        // Left[L, R1] and Right[L2, R] unify to Either[L, R]
        if (a is GenericType g1 && b is GenericType g2 &&
            ((g1.Name == "Left" && g2.Name == "Right") || (g1.Name == "Right" && g2.Name == "Left") ||
             (g1.Name == "Either" && (g2.Name == "Left" || g2.Name == "Right")) ||
             (g2.Name == "Either" && (g1.Name == "Left" || g1.Name == "Right"))))
        {
            var leftSide = g1.Name == "Left" ? g1 : (g2.Name == "Left" ? g2 : (g1.Name == "Either" ? g1 : g2));
            var rightSide = g1.Name == "Right" ? g1 : (g2.Name == "Right" ? g2 : (g2.Name == "Either" ? g2 : g1));

            var lType = leftSide.TypeArgs.Count > 0 && leftSide.TypeArgs[0] != SSharpType.Any 
                ? leftSide.TypeArgs[0] 
                : (rightSide.TypeArgs.Count > 0 ? rightSide.TypeArgs[0] : SSharpType.Any);

            var rType = rightSide.TypeArgs.Count > 1 && rightSide.TypeArgs[1] != SSharpType.Any 
                ? rightSide.TypeArgs[1] 
                : (leftSide.TypeArgs.Count > 1 ? leftSide.TypeArgs[1] : (rightSide.TypeArgs.Count == 1 ? rightSide.TypeArgs[0] : SSharpType.Any));

            return new GenericType("Either", new List<SSharpType> { lType, rType });
        }

        if (a is PrimitiveType ptA && _classes.TryGetValue(ptA.Name, out var clsA) && clsA.ExtendsType != null)
        {
            return FindCommonSupertype(ResolveType(clsA.ExtendsType), b);
        }

        if (b is PrimitiveType ptB && _classes.TryGetValue(ptB.Name, out var clsB) && clsB.ExtendsType != null)
        {
            return FindCommonSupertype(a, ResolveType(clsB.ExtendsType));
        }

        return SSharpType.Any;
    }

    private void SpecializeNilOrNone(Expr expr, SSharpType targetType)
    {
        if (targetType is GenericType gt && gt.TypeArgs.Count > 0 && gt.TypeArgs[0] != SSharpType.Any)
        {
            if (expr is IdentifierExpr id && (id.Name == "Nil" || id.Name == "None"))
            {
                ResolvedTypes[id] = targetType;
            }
            else if (expr is BlockExpr block && block.FinalExpr != null)
            {
                SpecializeNilOrNone(block.FinalExpr, targetType);
            }
            else if (expr is MatchExpr match)
            {
                foreach (var c in match.Cases)
                {
                    SpecializeNilOrNone(c.Body, targetType);
                }
            }
            else if (expr is IfExpr ifExpr)
            {
                SpecializeNilOrNone(ifExpr.ThenBranch, targetType);
                SpecializeNilOrNone(ifExpr.ElseBranch, targetType);
            }
            else if (expr is CallExpr call && call.Callee is IdentifierExpr calleeId)
            {
                if (calleeId.Name == "Left" || calleeId.Name == "Right")
                {
                    ResolvedTypes[call] = targetType;
                }
            }
        }
    }

    /// <summary>
    /// Unifies an expected pattern type with an actual type, populating the type substitutions map.
    /// </summary>
    private bool MatchType(SSharpType expectedPattern, SSharpType actual, System.Collections.Generic.Dictionary<string, SSharpType> typeSubst)
    {
        if (expectedPattern == SSharpType.Any || actual == SSharpType.Any) return true;
        if (expectedPattern is ByNameType bt) expectedPattern = bt.UnderType;
        if (actual is ByNameType ba) actual = ba.UnderType;

        // If expectedPattern is a type variable (e.g. single uppercase letter "A", "B", "T", etc.)
        if (expectedPattern is PrimitiveType pt && pt.Name.Length == 1 && char.IsUpper(pt.Name[0]))
        {
            if (typeSubst.TryGetValue(pt.Name, out var existing))
            {
                return IsSubtype(actual, existing) || IsSubtype(existing, actual);
            }
            typeSubst[pt.Name] = actual;
            return true;
        }

        if (expectedPattern is FunctionType expFt && actual is FunctionType actFt)
        {
            if (expFt.ParamTypes.Count != actFt.ParamTypes.Count) return false;
            for (int i = 0; i < expFt.ParamTypes.Count; i++)
            {
                if (!MatchType(expFt.ParamTypes[i], actFt.ParamTypes[i], typeSubst)) return false;
            }
            return MatchType(expFt.ReturnType, actFt.ReturnType, typeSubst);
        }

        if (expectedPattern is GenericType expGt && actual is GenericType actGt)
        {
            if (expGt.Name != actGt.Name || expGt.TypeArgs.Count != actGt.TypeArgs.Count) return false;
            for (int i = 0; i < expGt.TypeArgs.Count; i++)
            {
                if (!MatchType(expGt.TypeArgs[i], actGt.TypeArgs[i], typeSubst)) return false;
            }
            return true;
        }

        if (expectedPattern.Equals(actual)) return true;
        return IsSubtype(actual, expectedPattern);
    }

    /// <summary>
    /// Substitutes type variables in a type using the provided map.
    /// </summary>
    private SSharpType InstantiateType(SSharpType type, System.Collections.Generic.Dictionary<string, SSharpType> typeMap)
    {
        return type switch
        {
            PrimitiveType pt when typeMap.TryGetValue(pt.Name, out var mapped) => mapped,
            PrimitiveType pt => pt,
            GenericType gt => new GenericType(gt.Name, gt.TypeArgs.ConvertAll(a => InstantiateType(a, typeMap))),
            FunctionType ft => new FunctionType(
                ft.ParamTypes.ConvertAll(p => InstantiateType(p, typeMap)),
                InstantiateType(ft.ReturnType, typeMap)),
            ByNameType bt => new ByNameType(InstantiateType(bt.UnderType, typeMap)),
            _ => type
        };
    }

    // -------------------------------------------------------------------------
    // Variance position validation
    // -------------------------------------------------------------------------

    private enum TypePosition { Covariant, Contravariant, Invariant }

    /// <summary>
    /// For traits: validate that type params declared +T only appear in covariant
    /// positions and -T only in contravariant positions within the trait's member
    /// type annotations (constructor params for this simplified validator).
    /// </summary>
    private void ValidateVariancePositions(List<TypeParam> typeParams, int line, int col)
    {
        // For traits in SSharp v1 there are no member bodies to validate,
        // so this is a forward hook for future members.
        // Variance positions are checked at class level (see below).
    }

    /// <summary>
    /// Validates that the type parameters of a class are used consistently with
    /// their declared variance in constructor parameters and the extends type.
    /// </summary>
    private void ValidateClassVariancePositions(ClassDecl cls)
    {
        if (cls.TypeParams.Count == 0) return;

        // Build a lookup: param name -> variance
        var variances = new System.Collections.Generic.Dictionary<string, Variance>();
        foreach (var tp in cls.TypeParams)
        {
            variances[tp.Name] = tp.Variance;
        }

        // Constructor parameters are in invariant/contravariant position for covariant params.
        // A covariant type param (+T) MUST NOT appear as a constructor parameter type
        // (because constructors are effectively function arguments = contravariant position).
        // Exception: read-only case class fields are covariant-safe (like Scala val fields).
        // SSharp case classes are immutable records, so field positions are covariant-safe.
        // We do validate function-typed fields though.
        foreach (var param in cls.ConstructorParams)
        {
            ValidateTypeNodePosition(param.Type, TypePosition.Covariant, variances, cls.Line, cls.Column);
        }
    }

    /// <summary>
    /// Recursively checks that type variable occurrences in a TypeNode respect
    /// their declared variance given the current position.
    /// </summary>
    private void ValidateTypeNodePosition(
        TypeNode node,
        TypePosition position,
        System.Collections.Generic.Dictionary<string, Variance> variances,
        int line, int col)
    {
        // Check if this node directly names a type parameter
        if (variances.TryGetValue(node.Name, out var declared))
        {
            switch (position)
            {
                case TypePosition.Covariant:
                    if (declared == Variance.Contravariant)
                    {
                        Error(line, col,
                            $"Type parameter '{node.Name}' is declared contravariant (-{node.Name}) " +
                            $"but appears in covariant position (e.g. field/return type).");
                    }
                    break;
                case TypePosition.Contravariant:
                    if (declared == Variance.Covariant)
                    {
                        Error(line, col,
                            $"Type parameter '{node.Name}' is declared covariant (+{node.Name}) " +
                            $"but appears in contravariant position (e.g. function parameter type).");
                    }
                    break;
                case TypePosition.Invariant:
                    if (declared != Variance.Invariant)
                    {
                        Error(line, col,
                            $"Type parameter '{node.Name}' is declared variant ({(declared == Variance.Covariant ? "+" : "-")}{node.Name}) " +
                            $"but appears in invariant position (e.g. mutable field or both-sided use).");
                    }
                    break;
            }
        }

        // Recurse into type arguments with flipped/combined positions
        // Look up declared variance of the generic type to determine argument positions
        List<TypeParam>? declaredParams = null;
        if (_traits.TryGetValue(node.Name, out var traitDecl))
            declaredParams = traitDecl.TypeParams;
        else if (_classes.TryGetValue(node.Name, out var classDecl))
            declaredParams = classDecl.TypeParams;

        for (int i = 0; i < node.TypeArgs.Count; i++)
        {
            var argVariance = (declaredParams != null && i < declaredParams.Count)
                ? declaredParams[i].Variance
                : Variance.Invariant;

            TypePosition childPosition = CombinePosition(position, argVariance);
            ValidateTypeNodePosition(node.TypeArgs[i], childPosition, variances, line, col);
        }

        // If the node is a lazy/function type, the parameter of the function is contravariant
        if (node.IsLazy)
        {
            // => T means "function returning T", so T is in covariant position within the function
            // (it's already handled above as the node itself)
        }
    }

    /// <summary>
    /// Combines the outer position with the variance of a type argument to determine
    /// the effective position of type variables within that argument.
    /// </summary>
    private static TypePosition CombinePosition(TypePosition outer, Variance argVariance)
    {
        return (outer, argVariance) switch
        {
            (TypePosition.Covariant,     Variance.Covariant)     => TypePosition.Covariant,
            (TypePosition.Covariant,     Variance.Contravariant) => TypePosition.Contravariant,
            (TypePosition.Covariant,     Variance.Invariant)     => TypePosition.Invariant,
            (TypePosition.Contravariant, Variance.Covariant)     => TypePosition.Contravariant,
            (TypePosition.Contravariant, Variance.Contravariant) => TypePosition.Covariant,
            (TypePosition.Contravariant, Variance.Invariant)     => TypePosition.Invariant,
            _                                                    => TypePosition.Invariant
        };
    }

    private void ValidateTailCalls(Expr expr, string funName, bool inTailPosition, ref int recursiveCallCount)
    {
        switch (expr)
        {
            case LiteralExpr:
            case UnitExpr:
            case IdentifierExpr:
                break;

            case BinaryExpr bin:
                ValidateTailCalls(bin.Lhs, funName, false, ref recursiveCallCount);
                ValidateTailCalls(bin.Rhs, funName, false, ref recursiveCallCount);
                break;

            case UnaryExpr unary:
                ValidateTailCalls(unary.Expr, funName, false, ref recursiveCallCount);
                break;

            case BlockExpr block:
                foreach (var elem in block.Elements)
                {
                    if (elem is Expr e)
                    {
                        ValidateTailCalls(e, funName, false, ref recursiveCallCount);
                    }
                    else if (elem is ValDecl valD)
                    {
                        ValidateTailCalls(valD.Value, funName, false, ref recursiveCallCount);
                    }
                    else if (elem is FunDecl funD)
                    {
                        ValidateTailCalls(funD.Body, funName, false, ref recursiveCallCount);
                    }
                }
                if (block.FinalExpr != null)
                {
                    ValidateTailCalls(block.FinalExpr, funName, inTailPosition, ref recursiveCallCount);
                }
                break;

            case IfExpr ifExpr:
                ValidateTailCalls(ifExpr.Condition, funName, false, ref recursiveCallCount);
                ValidateTailCalls(ifExpr.ThenBranch, funName, inTailPosition, ref recursiveCallCount);
                ValidateTailCalls(ifExpr.ElseBranch, funName, inTailPosition, ref recursiveCallCount);
                break;

            case MatchExpr matchExpr:
                ValidateTailCalls(matchExpr.Expression, funName, false, ref recursiveCallCount);
                foreach (var c in matchExpr.Cases)
                {
                    ValidateTailCalls(c.Body, funName, inTailPosition, ref recursiveCallCount);
                }
                break;

            case ForExpr forExpr:
                foreach (var en in forExpr.Enumerators)
                {
                    if (en is ForGenerator gen) ValidateTailCalls(gen.Source, funName, false, ref recursiveCallCount);
                    else if (en is ForFilter filt) ValidateTailCalls(filt.Condition, funName, false, ref recursiveCallCount);
                }
                ValidateTailCalls(forExpr.YieldExpr, funName, false, ref recursiveCallCount);
                break;

            case CallExpr call:
                if (IsRecursiveCall(call, funName))
                {
                    recursiveCallCount++;
                    if (!inTailPosition)
                    {
                        Error(call.Line, call.Column, $"Recursive call to '{funName}' is not in tail position.");
                    }
                }
                else
                {
                    ValidateTailCalls(call.Callee, funName, false, ref recursiveCallCount);
                }

                foreach (var arg in call.Arguments)
                {
                    ValidateTailCalls(arg, funName, false, ref recursiveCallCount);
                }
                break;

            case LambdaExpr lambda:
                ValidateTailCalls(lambda.Body, funName, false, ref recursiveCallCount);
                break;

            case MemberAccessExpr memberAccess:
                ValidateTailCalls(memberAccess.Receiver, funName, false, ref recursiveCallCount);
                if (memberAccess.Arguments != null)
                {
                    foreach (var arg in memberAccess.Arguments)
                    {
                        ValidateTailCalls(arg, funName, false, ref recursiveCallCount);
                    }
                }
                break;
        }
    }

    private bool IsRecursiveCall(CallExpr call, string funName)
    {
        if (call.Callee is IdentifierExpr id && id.Name == funName)
        {
            return true;
        }
        if (call.Callee is CallExpr innerCall)
        {
            return IsRecursiveCall(innerCall, funName);
        }
        return false;
    }
}
