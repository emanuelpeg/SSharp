using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SSharp.Compiler;

public class CodeGenerator
{
    private readonly Dictionary<Expr, SSharpType> _resolvedTypes;
    private readonly HashSet<string> _caseObjects = new();
    private readonly Dictionary<string, ClassDecl> _classDecls = new();
    private readonly Stack<HashSet<string>> _lazyParamsStack = new();

    private bool IsLazyParam(string name)
    {
        foreach (var set in _lazyParamsStack)
        {
            if (set.Contains(name)) return true;
        }
        return false;
    }

    private readonly Stack<HashSet<string>> _lazyVarsStack = new();

    private bool IsLocalLazyVal(string name)
    {
        foreach (var set in _lazyVarsStack)
        {
            if (set.Contains(name)) return true;
        }
        return false;
    }

    private string GetValTypeStr(ValDecl val)
    {
        if (val.Type != null)
        {
            return MapTypeNode(val.Type);
        }
        else if (_resolvedTypes.TryGetValue(val.Value, out var t))
        {
            return MapType(t);
        }
        else
        {
            return "object";
        }
    }

    public CodeGenerator(Dictionary<Expr, SSharpType> resolvedTypes)
    {
        _resolvedTypes = resolvedTypes;
    }

    /// <summary>
    /// Type alias map populated during the first pass of Generate().
    /// Used by MapTypeNode to expand aliases transparently (type erasure).
    /// </summary>
    private readonly Dictionary<string, TypeAliasDecl> _typeAliases = new();
    private readonly Dictionary<string, FunDecl> _topLevelFuns = new();

    /// <summary>
    /// Expands a TypeNode through any registered type aliases, returning the canonical TypeNode.
    /// </summary>
    private TypeNode ExpandAlias(TypeNode node)
    {
        if (!_typeAliases.TryGetValue(node.Name, out var alias))
            return node;

        TypeNode target = alias.Target;
        if (alias.TypeParams.Count > 0 && node.TypeArgs.Count == alias.TypeParams.Count)
        {
            var subst = new Dictionary<string, TypeNode>();
            for (int i = 0; i < alias.TypeParams.Count; i++)
                subst[alias.TypeParams[i].Name] = node.TypeArgs[i];
            target = SubstituteTypeNode(target, subst);
        }
        // Recursively expand in case the target itself is an alias
        return ExpandAlias(target);
    }

    private static TypeNode SubstituteTypeNode(TypeNode node, Dictionary<string, TypeNode> subst)
    {
        if (node.TypeArgs.Count == 0 && subst.TryGetValue(node.Name, out var replacement))
            return node.IsLazy ? replacement with { IsLazy = true } : replacement;
        var newArgs = node.TypeArgs.ConvertAll(arg => SubstituteTypeNode(arg, subst));
        return node with { TypeArgs = newArgs };
    }


    public string Generate(Program program)
    {
        // First pass: identify case objects, record class declarations, and register type aliases
        foreach (var decl in program.Decls)
        {
            if (decl is ClassDecl cls)
            {
                _classDecls[cls.Name] = cls;
                if (cls.IsCase && cls.ConstructorParams.Count == 0)
                {
                    _caseObjects.Add(cls.Name);
                }
            }
            else if (decl is TypeAliasDecl alias)
            {
                _typeAliases[alias.Name] = alias;
            }
            else if (decl is DataDecl data)
            {
                var extendsNode = new TypeNode(data.Name, data.TypeParams.ConvertAll(tp => new TypeNode(tp.Name)));
                foreach (var ctor in data.Constructors)
                {
                    var ctorCls = new ClassDecl(ctor.Name, data.TypeParams, ctor.Params, extendsNode, IsCase: true, ctor.Line, ctor.Column);
                    _classDecls[ctorCls.Name] = ctorCls;
                    if (ctorCls.ConstructorParams.Count == 0)
                    {
                        _caseObjects.Add(ctorCls.Name);
                    }
                }
            }
            else if (decl is FunDecl fun)
            {
                _topLevelFuns[fun.Name] = fun;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using SSharp.Runtime;");
        sb.AppendLine("using static SSharp.Runtime.Predef;");
        sb.AppendLine();
        sb.AppendLine("namespace SSharp.Generated;");
        sb.AppendLine();

        // 1. Generate traits, classes and native ADTs
        foreach (var decl in program.Decls)
        {
            if (decl is TraitDecl or ClassDecl or DataDecl)
            {
                sb.AppendLine(GenerateDecl(decl, indent: 0));
                sb.AppendLine();
            }
        }

        // 2. Generate Program class for top-level functions, values, and entry point
        sb.AppendLine("public static class Program");
        sb.AppendLine("{");

        // Generate factory methods for case classes and native ADT constructors
        foreach (var decl in program.Decls)
        {
            if (decl is ClassDecl cls && cls.IsCase && cls.ConstructorParams.Count > 0)
            {
                string tparams = cls.TypeParams.Count > 0 ? $"<{string.Join(", ", cls.TypeParams.Select(tp => tp.Name))}>" : "";
                string typeName = $"{cls.Name}{tparams}";
                string parameters = string.Join(", ", cls.ConstructorParams.Select(p => $"{MapTypeNode(p.Type)} {p.Name}"));
                string arguments = string.Join(", ", cls.ConstructorParams.Select(p => p.Name));
                sb.AppendLine($"    public static {typeName} {cls.Name}{tparams}({parameters}) => new {typeName}({arguments});");
            }
            else if (decl is DataDecl data)
            {
                string tparams = data.TypeParams.Count > 0 ? $"<{string.Join(", ", data.TypeParams.Select(tp => tp.Name))}>" : "";
                string baseType = $"{data.Name}{tparams}";

                foreach (var ctor in data.Constructors)
                {
                    if (ctor.Params.Count > 0)
                    {
                        string ctorTypeName = $"{ctor.Name}{tparams}";
                        string parameters = string.Join(", ", ctor.Params.Select(p => $"{MapTypeNode(p.Type)} {EscapeIdentifier(p.Name)}"));
                        string arguments = string.Join(", ", ctor.Params.Select(p => EscapeIdentifier(p.Name)));
                        sb.AppendLine($"    public static {ctorTypeName} {ctor.Name}{tparams}({parameters}) => new {ctorTypeName}({arguments});");

                        // Generate pure field selector functions: radius(shape), width(shape), etc.
                        foreach (var p in ctor.Params)
                        {
                            string fieldType = MapTypeNode(p.Type);
                            string paramName = EscapeIdentifier(p.Name);
                            sb.AppendLine($"    public static {fieldType} {paramName}{tparams}({baseType} obj) => obj is {ctorTypeName} c ? c.{paramName} : throw new System.InvalidOperationException(\"Field '{paramName}' does not exist on \" + obj.GetType().Name);");
                        }
                    }
                }
            }
        }

        if (program.Decls.Any(d => (d is ClassDecl cls && cls.IsCase && cls.ConstructorParams.Count > 0) || (d is DataDecl data && data.Constructors.Any(c => c.Params.Count > 0))))
        {
            sb.AppendLine();
        }

        // Generate top-level values and functions
        foreach (var decl in program.Decls)
        {
            if (decl is ValDecl or FunDecl)
            {
                sb.AppendLine(GenerateDecl(decl, indent: 4));
            }
        }

        // Generate entry point Main
        sb.AppendLine("    public static void Main(string[] args)");
        sb.AppendLine("    {");
        
        // Execute all top-level expressions
        foreach (var decl in program.Decls)
        {
            if (decl is ExprDecl exprDecl)
            {
                sb.AppendLine($"        {GenerateExpr(exprDecl.Expression)};");
            }
        }

        // Check if there is a top-level def main
        bool hasMain = program.Decls.Any(d => d is FunDecl f && f.Name == "main");
        if (hasMain)
        {
            sb.AppendLine("        main();");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        return sb.ToString();
    }

    private string GenerateDecl(Decl decl, int indent)
    {
        string spaces = new string(' ', indent);
        switch (decl)
        {
            case ImportDecl imp:
                return $"{spaces}using {imp.Path.Trim('\"')};";

            case TypeAliasDecl:
                // Type aliases are transparent — no C# code is emitted (type erasure).
                return string.Empty;

            case TraitDecl trait:
                {
                    string tparams;
                    if (trait.TypeParams.Count > 0)
                    {
                        var tparamStrs = trait.TypeParams.Select(tp => tp.Variance switch
                        {
                            Variance.Covariant     => $"out {tp.Name}",
                            Variance.Contravariant => $"in {tp.Name}",
                            _                      => tp.Name
                        });
                        tparams = $"<{string.Join(", ", tparamStrs)}>";
                    }
                    else
                    {
                        tparams = "";
                    }
                    return $"{spaces}public interface {trait.Name}{tparams} {{}}";
                }

            case DataDecl data:
                {
                    var sb = new StringBuilder();
                    string tparams;
                    if (data.TypeParams.Count > 0)
                    {
                        var tparamStrs = data.TypeParams.Select(tp => tp.Variance switch
                        {
                            Variance.Covariant     => $"out {tp.Name}",
                            Variance.Contravariant => $"in {tp.Name}",
                            _                      => tp.Name
                        });
                        tparams = $"<{string.Join(", ", tparamStrs)}>";
                    }
                    else
                    {
                        tparams = "";
                    }

                    // Base interface for the sum type
                    sb.AppendLine($"{spaces}public interface {data.Name}{tparams} {{}}");

                    // Base interface instantiation for record implementation (without out/in variance annotations)
                    string baseInterfaceUse = data.TypeParams.Count > 0
                        ? $"{data.Name}<{string.Join(", ", data.TypeParams.Select(tp => tp.Name))}>"
                        : data.Name;

                    string ctorTParams = data.TypeParams.Count > 0
                        ? $"<{string.Join(", ", data.TypeParams.Select(tp => tp.Name))}>"
                        : "";

                    foreach (var ctor in data.Constructors)
                    {
                        sb.AppendLine();
                        if (ctor.Params.Count == 0)
                        {
                            // Parameterless case object (e.g. Nil)
                            sb.AppendLine($"{spaces}public record {ctor.Name}{ctorTParams} : {baseInterfaceUse}");
                            sb.AppendLine($"{spaces}{{");
                            sb.AppendLine($"{spaces}    private {ctor.Name}() {{}}");
                            sb.AppendLine($"{spaces}    public static {ctor.Name}{ctorTParams} Instance {{ get; }} = new {ctor.Name}{ctorTParams}();");
                            sb.Append($"{spaces}}}");
                        }
                        else
                        {
                            // Case record (e.g. Circle(double radius))
                            string parameters = string.Join(", ", ctor.Params.Select(p => $"{MapTypeNode(p.Type)} {EscapeIdentifier(p.Name)}"));
                            sb.Append($"{spaces}public record {ctor.Name}{ctorTParams}({parameters}) : {baseInterfaceUse};");
                        }
                    }

                    return sb.ToString();
                }

            case ClassDecl cls:
                {
                    string tparams = cls.TypeParams.Count > 0 ? $"<{string.Join(", ", cls.TypeParams.Select(tp => tp.Name))}>" : "";
                    // Determine extends clause: for interfaces use ", IFace" syntax; records can implement interfaces
                    string extends = "";
                    if (cls.ExtendsType != null)
                    {
                        extends = $" : {MapTypeNode(cls.ExtendsType)}";
                    }

                    if (cls.IsCase && cls.ConstructorParams.Count == 0)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"{spaces}public record {cls.Name}{extends}");
                        sb.AppendLine($"{spaces}{{");
                        sb.AppendLine($"{spaces}    private {cls.Name}() {{}}");
                        sb.AppendLine($"{spaces}    public static {cls.Name} Instance {{ get; }} = new {cls.Name}();");
                        sb.Append($"{spaces}}}");
                        return sb.ToString();
                    }
                    else
                    {
                        string parameters = string.Join(", ", cls.ConstructorParams.Select(p => $"{MapTypeNode(p.Type)} {EscapeIdentifier(p.Name)}"));
                        return $"{spaces}public record {cls.Name}{tparams}({parameters}){extends};";
                    }
                }

            case ValDecl val:
                {
                    string typeStr = GetValTypeStr(val);

                    if (val.IsLazy)
                    {
                        if (indent == 4)
                        {
                            var sb = new StringBuilder();
                            sb.AppendLine($"{spaces}private static readonly System.Lazy<{typeStr}> _lazy_field_{EscapeIdentifier(val.Name)} = new System.Lazy<{typeStr}>(() => {GenerateExpr(val.Value)});");
                            sb.Append($"{spaces}public static {typeStr} {EscapeIdentifier(val.Name)} => _lazy_field_{EscapeIdentifier(val.Name)}.Value;");
                            return sb.ToString();
                        }
                        else
                        {
                            return $"{spaces}var {EscapeIdentifier(val.Name)} = new System.Lazy<{typeStr}>(() => {GenerateExpr(val.Value)});";
                        }
                    }
                    else
                    {
                        if (indent == 4)
                        {
                            return $"{spaces}public static readonly {typeStr} {EscapeIdentifier(val.Name)} = {GenerateExpr(val.Value)};";
                        }
                        else
                        {
                            return $"{spaces}var {val.Name} = {GenerateExpr(val.Value)};";
                        }
                    }
                }

            case FunDecl fun:
                {
                    string tparams = fun.TypeParams.Count > 0 ? $"<{string.Join(", ", fun.TypeParams.Select(tp => tp.Name))}>" : "";
                    string retType;
                    if (fun.ReturnType != null)
                    {
                        retType = MapTypeNode(fun.ReturnType);
                    }
                    else if (_resolvedTypes.TryGetValue(fun.Body, out var t))
                    {
                        retType = MapType(t);
                    }
                    else
                    {
                        retType = "object";
                    }

                    string parameters = string.Join(", ", fun.Params.Select(p => $"{MapTypeNode(p.Type)} {EscapeIdentifier(p.Name)}"));
                    
                    var lazyInThisFun = new HashSet<string>(
                        fun.Params.Where(p => p.Type.IsLazy).Select(p => p.Name)
                    );
                    _lazyParamsStack.Push(lazyInThisFun);

                    var localLazyVars = new HashSet<string>();
                    if (fun.Body is BlockExpr funBlock)
                    {
                        foreach (var elem in funBlock.Elements)
                        {
                            if (elem is ValDecl val && val.IsLazy)
                            {
                                localLazyVars.Add(val.Name);
                            }
                        }
                    }
                    _lazyVarsStack.Push(localLazyVars);

                    string generatedBody;
                    if (fun.IsTailRec)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"{spaces}public static {retType} {EscapeIdentifier(fun.Name)}{tparams}({parameters})");
                        sb.AppendLine($"{spaces}{{");
                        sb.AppendLine($"{spaces}    while (true)");
                        sb.AppendLine($"{spaces}    {{");
                        sb.Append(GenerateTailRecBody(fun.Body, fun.Name, fun.Params, retType, indent + 8));
                        sb.AppendLine();
                        sb.AppendLine($"{spaces}    }}");
                        sb.Append($"{spaces}}}");
                        generatedBody = sb.ToString();
                    }
                    else if (fun.Body is BlockExpr block)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"{spaces}public static {retType} {EscapeIdentifier(fun.Name)}{tparams}({parameters})");
                        sb.AppendLine($"{spaces}{{");
                        sb.Append(GenerateBlockBody(block, indent + 4, retType));
                        sb.AppendLine();
                        sb.Append($"{spaces}}}");
                        generatedBody = sb.ToString();
                    }
                    else
                    {
                        generatedBody = $"{spaces}public static {retType} {EscapeIdentifier(fun.Name)}{tparams}({parameters}) => {GenerateExpr(fun.Body)};";
                    }

                    _lazyParamsStack.Pop();
                    _lazyVarsStack.Pop();
                    return generatedBody;
                }

            default:
                return "";
        }
    }

    private string GenerateLocalDecl(Decl decl, int indent)
    {
        string spaces = new string(' ', indent);
        switch (decl)
        {
            case ValDecl val:
                {
                    string typeStr = GetValTypeStr(val);
                    if (val.IsLazy)
                    {
                        return $"{spaces}var {EscapeIdentifier(val.Name)} = new System.Lazy<{typeStr}>(() => {GenerateExpr(val.Value)});";
                    }
                    else
                    {
                        return $"{spaces}var {EscapeIdentifier(val.Name)} = {GenerateExpr(val.Value)};";
                    }
                }

            case FunDecl fun:
                {
                    string retType;
                    if (fun.ReturnType != null)
                    {
                        retType = MapTypeNode(fun.ReturnType);
                    }
                    else if (_resolvedTypes.TryGetValue(fun.Body, out var t))
                    {
                        retType = MapType(t);
                    }
                    else
                    {
                        retType = "object";
                    }

                    string parameters = string.Join(", ", fun.Params.Select(p => $"{MapTypeNode(p.Type)} {p.Name}"));
                    
                    var lazyInThisFun = new HashSet<string>(
                        fun.Params.Where(p => p.Type.IsLazy).Select(p => p.Name)
                    );
                    _lazyParamsStack.Push(lazyInThisFun);

                    var localLazyVars = new HashSet<string>();
                    if (fun.Body is BlockExpr funBlock)
                    {
                        foreach (var elem in funBlock.Elements)
                        {
                            if (elem is ValDecl val && val.IsLazy)
                            {
                                localLazyVars.Add(val.Name);
                            }
                        }
                    }
                    _lazyVarsStack.Push(localLazyVars);

                    string generatedBody;
                    if (fun.IsTailRec)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"{spaces}{retType} {fun.Name}({parameters})");
                        sb.AppendLine($"{spaces}{{");
                        sb.AppendLine($"{spaces}    while (true)");
                        sb.AppendLine($"{spaces}    {{");
                        sb.Append(GenerateTailRecBody(fun.Body, fun.Name, fun.Params, retType, indent + 8));
                        sb.AppendLine();
                        sb.AppendLine($"{spaces}    }}");
                        sb.Append($"{spaces}}}");
                        generatedBody = sb.ToString();
                    }
                    else if (fun.Body is BlockExpr block)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"{spaces}{retType} {fun.Name}({parameters})");
                        sb.AppendLine($"{spaces}{{");
                        sb.Append(GenerateBlockBody(block, indent + 4, retType));
                        sb.AppendLine();
                        sb.Append($"{spaces}}}");
                        generatedBody = sb.ToString();
                    }
                    else
                    {
                        generatedBody = $"{spaces}{retType} {fun.Name}({parameters}) => {GenerateExpr(fun.Body)};";
                    }

                    _lazyParamsStack.Pop();
                    _lazyVarsStack.Pop();
                    return generatedBody;
                }
            default:
                return "";
        }
    }

    private string GenerateBlockBody(BlockExpr block, int indent, string retType)
    {
        string spaces = new string(' ', indent);
        var sb = new StringBuilder();
        
        foreach (var elem in block.Elements)
        {
            if (elem is Decl d)
            {
                sb.AppendLine(GenerateLocalDecl(d, indent));
            }
            else if (elem is Expr e)
            {
                sb.AppendLine($"{spaces}{GenerateExpr(e)};");
            }
        }

        if (block.FinalExpr != null)
        {
            sb.Append($"{spaces}return {GenerateExpr(block.FinalExpr)};");
        }
        else
        {
            sb.Append($"{spaces}return SSharp.Runtime.Unit.Instance;");
        }

        return sb.ToString();
    }

    private string GenerateBlockExpr(BlockExpr block)
    {
        string retType;
        if (_resolvedTypes.TryGetValue(block, out var t))
        {
            retType = MapType(t);
        }
        else
        {
            retType = "SSharp.Runtime.Unit";
        }

        var localLazyVars = new HashSet<string>();
        foreach (var elem in block.Elements)
        {
            if (elem is ValDecl val && val.IsLazy)
            {
                localLazyVars.Add(val.Name);
            }
        }
        _lazyVarsStack.Push(localLazyVars);

        var sb = new StringBuilder();
        sb.AppendLine($"new System.Func<{retType}>(() =>");
        sb.AppendLine("{");
        sb.Append(GenerateBlockBody(block, 4, retType));
        sb.AppendLine();
        sb.Append("})()");

        _lazyVarsStack.Pop();
        return sb.ToString();
    }

    private string GenerateExpr(Expr expr)
    {
        switch (expr)
        {
            case LiteralExpr lit:
                if (lit.Type == TokenType.StringLiteral)
                {
                    return EscapeString(lit.Value?.ToString() ?? "");
                }
                if (lit.Type == TokenType.DoubleLiteral)
                {
                    return Convert.ToString(lit.Value, System.Globalization.CultureInfo.InvariantCulture) + "d";
                }
                if (lit.Type == TokenType.True) return "true";
                if (lit.Type == TokenType.False) return "false";
                return lit.Value?.ToString() ?? "null";

            case UnitExpr:
                return "SSharp.Runtime.Unit.Instance";

            case TupleExpr tup:
                {
                    int arity = tup.Elements.Count;
                    var typeArgs = new List<string>();
                    if (_resolvedTypes.TryGetValue(tup, out var tupType) && tupType is GenericType gt && gt.TypeArgs.Count == arity)
                    {
                        typeArgs = gt.TypeArgs.Select(MapType).ToList();
                    }
                    var elemStrs = tup.Elements.Select(GenerateExpr);
                    if (typeArgs.Count == arity)
                    {
                        return $"new SSharp.Runtime.SSharpTuple{arity}<{string.Join(", ", typeArgs)}>({string.Join(", ", elemStrs)})";
                    }
                    else
                    {
                        return $"Tuple{arity}({string.Join(", ", elemStrs)})";
                    }
                }

            case IdentifierExpr id:
                if (IsLazyParam(id.Name))
                {
                    return $"{EscapeIdentifier(id.Name)}()";
                }
                if (IsLocalLazyVal(id.Name))
                {
                    return $"{EscapeIdentifier(id.Name)}.Value";
                }
                if (id.Name == "Nil")
                {
                    if (_resolvedTypes.TryGetValue(id, out var t) && t is GenericType gt && gt.TypeArgs.Count > 0)
                    {
                        return $"new SSharp.Runtime.Nil<{MapType(gt.TypeArgs[0])}>()";
                    }
                    return "new SSharp.Runtime.Nil<object>()";
                }
                if (id.Name == "None")
                {
                    if (_resolvedTypes.TryGetValue(id, out var t) && t is GenericType gt && gt.TypeArgs.Count > 0)
                    {
                        return $"new SSharp.Runtime.None<{MapType(gt.TypeArgs[0])}>()";
                    }
                    return "new SSharp.Runtime.None<object>()";
                }
                if (_caseObjects.Contains(id.Name))
                {
                    return $"{id.Name}.Instance";
                }
                // 'null' is a C# keyword and must not be escaped
                if (id.Name == "null")
                    return "null";

                if (_topLevelFuns.TryGetValue(id.Name, out var topFun))
                {
                    string retType = topFun.ReturnType != null ? MapTypeNode(topFun.ReturnType) : "object";
                    string delegateType = topFun.Params.Count == 0
                        ? $"System.Func<{retType}>"
                        : $"System.Func<{string.Join(", ", topFun.Params.Select(p => MapTypeNode(p.Type)))}, {retType}>";
                    return $"new {delegateType}({EscapeIdentifier(id.Name)})";
                }

                return EscapeIdentifier(id.Name);

            case BinaryExpr bin:
                if (bin.Op.Type == TokenType.ColonColon)
                {
                    return $"({GenerateExpr(bin.Rhs)}).Prepended({GenerateExpr(bin.Lhs)})";
                }
                if (bin.Op.Type == TokenType.Dot)
                {
                    if (_resolvedTypes.TryGetValue(bin, out var binType) && binType is FunctionType)
                    {
                        return $"compose({GenerateExpr(bin.Lhs)}, {GenerateExpr(bin.Rhs)})";
                    }
                    if (bin.Rhs is IdentifierExpr memberId)
                    {
                        return $"{GenerateExpr(bin.Lhs)}.{memberId.Name}";
                    }
                    return $"compose({GenerateExpr(bin.Lhs)}, {GenerateExpr(bin.Rhs)})";
                }
                return $"({GenerateExpr(bin.Lhs)} {bin.Op.Lexeme} {GenerateExpr(bin.Rhs)})";

            case UnaryExpr unary:
                return $"({unary.Op.Lexeme}{GenerateExpr(unary.Expr)})";

            case BlockExpr block:
                return GenerateBlockExpr(block);

            case IfExpr condExpr:
                return $"({GenerateExpr(condExpr.Condition)} ? {GenerateExpr(condExpr.ThenBranch)} : {GenerateExpr(condExpr.ElseBranch)})";

            case ForExpr forExpr:
                return GenerateForExpr(forExpr);

            case CallExpr call:
                {
                    string calleeStr;
                    if (call.Callee is IdentifierExpr topFunId && _topLevelFuns.ContainsKey(topFunId.Name))
                    {
                        calleeStr = EscapeIdentifier(topFunId.Name);
                    }
                    else
                    {
                        calleeStr = GenerateExpr(call.Callee);
                    }

                    // Handle SetFactory: Set(1, 2, 3) => Set<T>(1, 2, 3)
                    if (call.Callee is IdentifierExpr setId && setId.Name == "Set")
                    {
                        string setArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string elemType = "object";
                        if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var elemT))
                        {
                            elemType = MapType(elemT);
                        }
                        return $"Set<{elemType}>({setArgsStr})";
                    }

                    // Handle MapFactory: Map(Tuple2(k,v), ...) => Map<K,V>(Tuple2(k,v), ...)
                    if (call.Callee is IdentifierExpr mapId && mapId.Name == "Map")
                    {
                        string mapArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string keyType = "object";
                        string valType = "object";
                        if (call.Arguments.Count > 0 && call.Arguments[0] is CallExpr tupleCall &&
                            tupleCall.Callee is IdentifierExpr tupleId && tupleId.Name == "Tuple2" &&
                            tupleCall.Arguments.Count == 2)
                        {
                            if (_resolvedTypes.TryGetValue(tupleCall.Arguments[0], out var kt))
                            {
                                keyType = MapType(kt);
                            }
                            if (_resolvedTypes.TryGetValue(tupleCall.Arguments[1], out var vt))
                            {
                                valType = MapType(vt);
                            }
                        }
                        else if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var entryT)
                            && entryT is GenericType gt && gt.Name == "Tuple2" && gt.TypeArgs.Count == 2)
                        {
                            // Fallback using type parameters, stripping out A and B
                            keyType = MapType(gt.TypeArgs[0]);
                            valType = MapType(gt.TypeArgs[1]);
                            if (keyType == "A" || keyType == "B") keyType = "object";
                            if (valType == "A" || valType == "B") valType = "object";
                        }
                        return $"Map<{keyType}, {valType}>({mapArgsStr})";
                    }

                    // Handle OptionFactory: Option(value) => Option<T>(value)
                    if (call.Callee is IdentifierExpr optId && optId.Name == "Option")
                    {
                        string optArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string valType = "object";
                        if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var valT))
                        {
                            valType = MapType(valT);
                        }
                        return $"Option<{valType}>({optArgsStr})";
                    }

                    // Handle Some(value) => Some<T>(value)
                    if (call.Callee is IdentifierExpr someId && someId.Name == "Some")
                    {
                        string someArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string valType = "object";
                        if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var valT))
                        {
                            valType = MapType(valT);
                        }
                        return $"Some<{valType}>({someArgsStr})";
                    }

                    // Handle Left(value) => Left<L, R>(value)
                    if (call.Callee is IdentifierExpr leftId && leftId.Name == "Left")
                    {
                        string leftArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string lType = "object";
                        string rType = "object";
                        if (_resolvedTypes.TryGetValue(call, out var callT) && callT is GenericType gt && gt.Name == "Either" && gt.TypeArgs.Count == 2)
                        {
                            lType = MapType(gt.TypeArgs[0]);
                            rType = MapType(gt.TypeArgs[1]);
                        }
                        else if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var valT))
                        {
                            lType = MapType(valT);
                        }
                        return $"Left<{lType}, {rType}>({leftArgsStr})";
                    }

                    // Handle Right(value) => Right<L, R>(value)
                    if (call.Callee is IdentifierExpr rightId && rightId.Name == "Right")
                    {
                        string rightArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string lType = "object";
                        string rType = "object";
                        if (_resolvedTypes.TryGetValue(call, out var callT) && callT is GenericType gt && gt.Name == "Either" && gt.TypeArgs.Count == 2)
                        {
                            lType = MapType(gt.TypeArgs[0]);
                            rType = MapType(gt.TypeArgs[1]);
                        }
                        else if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var valT))
                        {
                            rType = MapType(valT);
                        }
                        return $"Right<{lType}, {rType}>({rightArgsStr})";
                    }

                    // Handle Cons(head, tail) => Cons<T>(head, tail)
                    if (call.Callee is IdentifierExpr consId && consId.Name == "Cons")
                    {
                        string consArgsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                        string elemType = "object";
                        if (call.Arguments.Count > 0 && _resolvedTypes.TryGetValue(call.Arguments[0], out var elemT))
                        {
                            elemType = MapType(elemT);
                        }
                        return $"Cons<{elemType}>({consArgsStr})";
                    }


                    if (_resolvedTypes.TryGetValue(call.Callee, out var calleeType) && calleeType is FunctionType funType)
                    {
                        int expectedCount = funType.ParamTypes.Count;
                        int actualCount = call.Arguments.Count;

                        var argsList = new List<string>();
                        for (int i = 0; i < actualCount; i++)
                        {
                            var arg = call.Arguments[i];
                            if (i < expectedCount && funType.ParamTypes[i] is ByNameType bt)
                            {
                                string underTypeStr = MapType(bt.UnderType);
                                argsList.Add($"new System.Func<{underTypeStr}>(() => {GenerateExpr(arg)})");
                            }
                            else
                            {
                                argsList.Add(GenerateExpr(arg));
                            }
                        }

                        if (actualCount < expectedCount)
                        {
                            var remainingTypes = funType.ParamTypes.GetRange(actualCount, expectedCount - actualCount);
                            var remainingNames = Enumerable.Range(0, remainingTypes.Count).Select(i => $"_p{i}").ToList();

                            string delegateType = remainingTypes.Count == 0 
                                ? $"System.Func<{MapType(funType.ReturnType)}>"
                                : $"System.Func<{string.Join(", ", remainingTypes.Select(MapType))}, {MapType(funType.ReturnType)}>";

                            var allArgs = new List<string>();
                            allArgs.AddRange(argsList);
                            allArgs.AddRange(remainingNames);

                            string typeArgsStr = call.TypeArgs.Count > 0 
                                ? $"<{string.Join(", ", call.TypeArgs.Select(MapTypeNode))}>"
                                : "";

                            return $"new {delegateType}(({string.Join(", ", remainingNames)}) => {calleeStr}{typeArgsStr}({string.Join(", ", allArgs)}))";
                        }

                        string typeArgsStr2 = call.TypeArgs.Count > 0 
                            ? $"<{string.Join(", ", call.TypeArgs.Select(MapTypeNode))}>"
                            : "";
                        return $"{calleeStr}{typeArgsStr2}({string.Join(", ", argsList)})";
                    }

                    string typeArgsStr3 = call.TypeArgs.Count > 0 
                        ? $"<{string.Join(", ", call.TypeArgs.Select(MapTypeNode))}>"
                        : "";
                    string argsStr = string.Join(", ", call.Arguments.Select(GenerateExpr));
                    return $"{calleeStr}{typeArgsStr3}({argsStr})";
                }

            case LambdaExpr lambda:
                {
                    string retTypeStr = "object";
                    var paramTypes = new List<string>();
                    if (_resolvedTypes.TryGetValue(lambda, out var t) && t is FunctionType ft)
                    {
                        retTypeStr = MapType(ft.ReturnType);
                        paramTypes = ft.ParamTypes.Select(MapType).ToList();
                    }
                    else
                    {
                        paramTypes = lambda.Params.Select(p => MapTypeNode(p.Type)).ToList();
                    }

                    string delegateType = paramTypes.Count == 0 
                        ? $"System.Func<{retTypeStr}>"
                        : $"System.Func<{string.Join(", ", paramTypes)}, {retTypeStr}>";

                    string paramNames = string.Join(", ", lambda.Params.Select(p => p.Name));
                    
                    if (lambda.Body is BlockExpr block)
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine($"new {delegateType}(({paramNames}) => {{");
                        sb.Append(GenerateBlockBody(block, 4, retTypeStr));
                        sb.AppendLine();
                        sb.Append("})");
                        return sb.ToString();
                    }
                    else
                    {
                        return $"new {delegateType}(({paramNames}) => {GenerateExpr(lambda.Body)})";
                    }
                }

            case MatchExpr match:
                return GenerateMatchExpr(match);

            case MemberAccessExpr memberAccess:
                {
                    string receiverStr = GenerateExpr(memberAccess.Receiver);
                    return $"{receiverStr}.{memberAccess.Member}";
                }

            default:
                throw new Exception($"Unknown expression type: {expr.GetType().Name}");
        }
    }

    private string GenerateMatchExpr(MatchExpr match)
    {
        SSharpType matchedType;
        if (!_resolvedTypes.TryGetValue(match.Expression, out matchedType!))
        {
            matchedType = SSharpType.Any;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"({GenerateExpr(match.Expression)}) switch");
        sb.AppendLine("{");
        
        // A guarded arm is never exhaustive by itself (even if the pattern is wildcard/identifier)
        bool lastIsExhaustive = match.Cases.Count > 0 &&
            match.Cases[^1].Guard == null &&
            match.Cases[^1].Pattern is WildcardPattern or IdentifierPattern;

        foreach (var c in match.Cases)
        {
            string patternStr = GeneratePattern(c.Pattern, matchedType);
            if (c.Guard != null)
            {
                sb.AppendLine($"    {patternStr} when ({GenerateExpr(c.Guard)}) => {GenerateExpr(c.Body)},");
            }
            else
            {
                sb.AppendLine($"    {patternStr} => {GenerateExpr(c.Body)},");
            }
        }

        if (!lastIsExhaustive)
        {
            sb.AppendLine("    _ => throw new System.InvalidOperationException(\"Pattern match failed\")");
        }
        sb.Append("}");
        return sb.ToString();
    }

    private string GenerateForExpr(ForExpr forExpr)
    {
        var stages = new List<(ForGenerator Gen, List<ForFilter> Filters)>();
        (ForGenerator Gen, List<ForFilter> Filters)? currentStage = null;

        foreach (var en in forExpr.Enumerators)
        {
            if (en is ForGenerator gen)
            {
                if (currentStage != null)
                {
                    stages.Add(currentStage.Value);
                }
                currentStage = (gen, new List<ForFilter>());
            }
            else if (en is ForFilter filter)
            {
                if (currentStage != null)
                {
                    currentStage.Value.Filters.Add(filter);
                }
            }
        }

        if (currentStage != null)
        {
            stages.Add(currentStage.Value);
        }

        if (stages.Count == 0)
        {
            return "new SSharp.Runtime.Nil<object>()";
        }

        string GetParamName(Pattern pat) => pat switch
        {
            IdentifierPattern id => EscapeIdentifier(id.Name),
            _ => "_t"
        };

        string GenerateStage(int index)
        {
            var stage = stages[index];
            string param = GetParamName(stage.Gen.Pattern);
            string source = GenerateExpr(stage.Gen.Source);

            foreach (var filt in stage.Filters)
            {
                if (stage.Gen.Pattern is IdentifierPattern)
                {
                    source = $"filter(({param}) => {GenerateExpr(filt.Condition)}, {source})";
                }
                else
                {
                    string patStr = GeneratePattern(stage.Gen.Pattern, SSharpType.Any);
                    source = $"filter(({param}) => ({param}) switch {{ {patStr} => {GenerateExpr(filt.Condition)}, _ => false }}, {source})";
                }
            }

            if (index == stages.Count - 1)
            {
                if (stage.Gen.Pattern is IdentifierPattern)
                {
                    return $"map(({param}) => {GenerateExpr(forExpr.YieldExpr)}, {source})";
                }
                else
                {
                    string patStr = GeneratePattern(stage.Gen.Pattern, SSharpType.Any);
                    return $"map(({param}) => ({param}) switch {{ {patStr} => {GenerateExpr(forExpr.YieldExpr)}, _ => throw new System.InvalidOperationException() }}, {source})";
                }
            }
            else
            {
                string nextBody = GenerateStage(index + 1);
                if (stage.Gen.Pattern is IdentifierPattern)
                {
                    return $"flatMap(({param}) => {nextBody}, {source})";
                }
                else
                {
                    string patStr = GeneratePattern(stage.Gen.Pattern, SSharpType.Any);
                    return $"flatMap(({param}) => ({param}) switch {{ {patStr} => {nextBody}, _ => throw new System.InvalidOperationException() }}, {source})";
                }
            }
        }

        return GenerateStage(0);
    }

    private string GeneratePattern(Pattern pattern, SSharpType matchedType)
    {
        switch (pattern)
        {
            case WildcardPattern:
                return "_";

            case LiteralPattern lit:
                if (lit.Type == TokenType.StringLiteral)
                {
                    return EscapeString(lit.Value?.ToString() ?? "");
                }
                if (lit.Type == TokenType.True) return "true";
                if (lit.Type == TokenType.False) return "false";
                return lit.Value?.ToString() ?? "null";

            case IdentifierPattern id:
                return $"var {id.Name}";

            case ConstructorPattern cons:
                {
                    if (_classDecls.TryGetValue(cons.Name, out var clsDecl))
                    {
                        var typeMap = new Dictionary<string, SSharpType>();
                        if (matchedType is GenericType gt && clsDecl.ExtendsType != null && clsDecl.ExtendsType.TypeArgs.Count > 0)
                        {
                            for (int i = 0; i < Math.Min(clsDecl.ExtendsType.TypeArgs.Count, gt.TypeArgs.Count); i++)
                            {
                                var extendsArg = clsDecl.ExtendsType.TypeArgs[i];
                                typeMap[extendsArg.Name] = gt.TypeArgs[i];
                            }
                        }

                        string typeName = clsDecl.Name;
                        if (clsDecl.TypeParams.Count > 0)
                        {
                            var typeArgs = new List<string>();
                            foreach (var tp in clsDecl.TypeParams)
                            {
                                if (typeMap.TryGetValue(tp.Name, out var t))
                                {
                                    typeArgs.Add(MapType(t));
                                }
                                else
                                {
                                    typeArgs.Add("object");
                                }
                            }
                            typeName += $"<{string.Join(", ", typeArgs)}>";
                        }

                        if (cons.SubPatterns.Count > 0)
                        {
                            var subPatternTypes = new List<SSharpType>();
                            for (int i = 0; i < clsDecl.ConstructorParams.Count; i++)
                            {
                                var paramDecl = clsDecl.ConstructorParams[i];
                                SSharpType resolvedParamType = ResolveType(paramDecl.Type);
                                resolvedParamType = ApplyTypeMap(resolvedParamType, typeMap);
                                subPatternTypes.Add(resolvedParamType);
                            }

                            var subPatternsStrs = new List<string>();
                            for (int i = 0; i < Math.Min(cons.SubPatterns.Count, subPatternTypes.Count); i++)
                            {
                                subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[i], subPatternTypes[i]));
                            }
                            return $"{typeName}({string.Join(", ", subPatternsStrs)})";
                        }
                        else
                        {
                            if (clsDecl.ConstructorParams.Count == 0)
                            {
                                return typeName;
                            }
                            else
                            {
                                return $"{typeName}()";
                            }
                        }
                    }
                    else
                    {
                        // Fallback for runtime library classes e.g. Cons, Nil, Some, None
                        if (cons.Name is "Nil" or "None")
                        {
                            string typeArgStr = "object";
                            if (matchedType is GenericType gt && gt.TypeArgs.Count > 0)
                            {
                                typeArgStr = MapType(gt.TypeArgs[0]);
                            }
                            return $"SSharp.Runtime.{cons.Name}<{typeArgStr}>";
                        }
                        if (cons.Name is "Cons" or "Some" or "Left" or "Right")
                        {
                            string typeArgStr = "object";
                            if (matchedType is GenericType gt && gt.TypeArgs.Count > 0)
                            {
                                typeArgStr = string.Join(", ", gt.TypeArgs.Select(MapType));
                            }
                            
                            var subPatternsStrs = new List<string>();
                            if (cons.Name == "Cons")
                            {
                                var headType = matchedType is GenericType gt2 && gt2.TypeArgs.Count > 0 ? gt2.TypeArgs[0] : SSharpType.Any;
                                var tailType = matchedType;
                                if (cons.SubPatterns.Count > 0) subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[0], headType));
                                if (cons.SubPatterns.Count > 1) subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[1], tailType));
                                return $"SSharp.Runtime.Cons<{MapType(headType)}>({string.Join(", ", subPatternsStrs)})";
                            }
                            else if (cons.Name == "Some")
                            {
                                var valType = matchedType is GenericType gt2 && gt2.TypeArgs.Count > 0 ? gt2.TypeArgs[0] : SSharpType.Any;
                                if (cons.SubPatterns.Count > 0) subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[0], valType));
                                return $"SSharp.Runtime.Some<{MapType(valType)}>({string.Join(", ", subPatternsStrs)})";
                            }
                            else if (cons.Name == "Left")
                            {
                                var valType = matchedType is GenericType gt2 && gt2.TypeArgs.Count > 0 ? gt2.TypeArgs[0] : SSharpType.Any;
                                if (cons.SubPatterns.Count > 0) subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[0], valType));
                                return $"SSharp.Runtime.Left<{typeArgStr}>({string.Join(", ", subPatternsStrs)})";
                            }
                            else if (cons.Name == "Right")
                            {
                                var valType = matchedType is GenericType gt2 && gt2.TypeArgs.Count > 1 ? gt2.TypeArgs[1] : (matchedType is GenericType gt1 && gt1.TypeArgs.Count == 1 ? gt1.TypeArgs[0] : SSharpType.Any);
                                if (cons.SubPatterns.Count > 0) subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[0], valType));
                                return $"SSharp.Runtime.Right<{typeArgStr}>({string.Join(", ", subPatternsStrs)})";
                            }

                            return $"SSharp.Runtime.{cons.Name}<{typeArgStr}>({string.Join(", ", subPatternsStrs)})";
                        }

                        if (cons.Name.StartsWith("Tuple"))
                        {
                            int arity = cons.SubPatterns.Count;
                            var typeArgs = new List<string>();
                            var elemTypes = new List<SSharpType>();
                            if (matchedType is GenericType gt && gt.Name == cons.Name && gt.TypeArgs.Count == arity)
                            {
                                for (int i = 0; i < arity; i++)
                                {
                                    typeArgs.Add(MapType(gt.TypeArgs[i]));
                                    elemTypes.Add(gt.TypeArgs[i]);
                                }
                            }
                            else
                            {
                                for (int i = 0; i < arity; i++)
                                {
                                    typeArgs.Add("object");
                                    elemTypes.Add(SSharpType.Any);
                                }
                            }

                            var subPatternsStrs = new List<string>();
                            for (int i = 0; i < arity; i++)
                            {
                                subPatternsStrs.Add(GeneratePattern(cons.SubPatterns[i], elemTypes[i]));
                            }
                            return $"SSharp.Runtime.SSharp{cons.Name}<{string.Join(", ", typeArgs)}>({string.Join(", ", subPatternsStrs)})";
                        }

                        return cons.Name;
                    }
                }

            case TuplePattern tupPat:
                {
                    int arity = tupPat.Elements.Count;
                    var typeArgs = new List<string>();
                    var elemTypes = new List<SSharpType>();
                    if (matchedType is GenericType gt && (gt.Name == $"Tuple{arity}" || gt.Name == "Tuple" + arity) && gt.TypeArgs.Count == arity)
                    {
                        for (int i = 0; i < arity; i++)
                        {
                            typeArgs.Add(MapType(gt.TypeArgs[i]));
                            elemTypes.Add(gt.TypeArgs[i]);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < arity; i++)
                        {
                            typeArgs.Add("object");
                            elemTypes.Add(SSharpType.Any);
                        }
                    }

                    var subPatternsStrs = new List<string>();
                    for (int i = 0; i < arity; i++)
                    {
                        subPatternsStrs.Add(GeneratePattern(tupPat.Elements[i], elemTypes[i]));
                    }
                    return $"SSharp.Runtime.SSharpTuple{arity}<{string.Join(", ", typeArgs)}>({string.Join(", ", subPatternsStrs)})";
                }

            case AsPattern asPat:
                {
                    // C# does not have a direct @-pattern. We use the form:
                    //   subPattern and var alias
                    // which is valid in C# 9+ switch expressions.
                    string subStr = GeneratePattern(asPat.SubPattern, matchedType);
                    return $"{subStr} and var {asPat.Name}";
                }

            default:
                return "_";
        }
    }


    private SSharpType ApplyTypeMap(SSharpType type, Dictionary<string, SSharpType> typeMap)
    {
        return type switch
        {
            PrimitiveType pt => typeMap.TryGetValue(pt.Name, out var mapped) ? mapped : pt,
            GenericType gt => new GenericType(gt.Name, gt.TypeArgs.Select(t => ApplyTypeMap(t, typeMap)).ToList()),
            FunctionType ft => new FunctionType(ft.ParamTypes.Select(t => ApplyTypeMap(t, typeMap)).ToList(), ApplyTypeMap(ft.ReturnType, typeMap)),
            _ => type
        };
    }

    private SSharpType ResolveType(TypeNode node)
    {
        if (node.Name == "Int") return SSharpType.Int;
        if (node.Name == "Double") return SSharpType.Double;
        if (node.Name == "String") return SSharpType.String;
        if (node.Name == "Boolean") return SSharpType.Boolean;
        if (node.Name == "Unit") return SSharpType.Unit;
        if (node.Name == "Any") return SSharpType.Any;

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

    private string MapType(SSharpType type)
    {
        return type switch
        {
            PrimitiveType pt => pt.Name switch
            {
                "Int" => "int",
                "Double" => "double",
                "String" => "string",
                "Boolean" => "bool",
                "Unit" => "SSharp.Runtime.Unit",
                "Any" => "object",
                _ => pt.Name
            },
            GenericType gt => gt.Name switch
            {
                "List" => $"SSharp.Runtime.SSharpList<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Option" => $"SSharp.Runtime.SSharpOption<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Some" => $"SSharp.Runtime.Some<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "None" => $"SSharp.Runtime.None<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Cons" => $"SSharp.Runtime.Cons<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Nil" => $"SSharp.Runtime.Nil<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Set" => $"SSharp.Runtime.SSharpSet<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Map" => $"SSharp.Runtime.SSharpMap<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Either" => $"SSharp.Runtime.SSharpEither<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Left" => $"SSharp.Runtime.Left<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Right" => $"SSharp.Runtime.Right<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                "Tuple2" or "Tuple3" or "Tuple4" or "Tuple5" or "Tuple6" or "Tuple7" or "Tuple8" => $"SSharp.Runtime.SSharp{gt.Name}<{string.Join(", ", gt.TypeArgs.Select(MapType))}>",
                _ => $"{gt.Name}<{string.Join(", ", gt.TypeArgs.Select(MapType))}>"
            },
            FunctionType ft => ft.ParamTypes.Count == 0 
                ? $"System.Func<{MapType(ft.ReturnType)}>"
                : $"System.Func<{string.Join(", ", ft.ParamTypes.Select(MapType))}, {MapType(ft.ReturnType)}>",
            ByNameType bt => $"System.Func<{MapType(bt.UnderType)}>",
            _ => "object"
        };
    }

    private string MapTypeNode(TypeNode? node)
    {
        if (node == null) return "object";
        if (node.IsLazy)
        {
            var nonLazy = node with { IsLazy = false };
            return $"System.Func<{MapTypeNode(nonLazy)}>";
        }
        // Transparently expand type aliases before mapping to C#
        node = ExpandAlias(node);
        return node.Name switch
        {
            "Int" => "int",
            "Double" => "double",
            "String" => "string",
            "Boolean" => "bool",
            "Unit" => "SSharp.Runtime.Unit",
            "Any" => "object",
            "List" => $"SSharp.Runtime.SSharpList<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Option" => $"SSharp.Runtime.SSharpOption<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Some" => $"SSharp.Runtime.Some<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "None" => $"SSharp.Runtime.None<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Cons" => $"SSharp.Runtime.Cons<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Nil" => $"SSharp.Runtime.Nil<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Set" => $"SSharp.Runtime.SSharpSet<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Map" => $"SSharp.Runtime.SSharpMap<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Either" => $"SSharp.Runtime.SSharpEither<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Left" => $"SSharp.Runtime.Left<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Right" => $"SSharp.Runtime.Right<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Tuple2" or "Tuple3" or "Tuple4" or "Tuple5" or "Tuple6" or "Tuple7" or "Tuple8" => $"SSharp.Runtime.SSharp{node.Name}<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>",
            "Fun" => node.TypeArgs.Count switch
            {
                0 => "System.Action",
                _ => $"System.Func<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>"
            },
            _ => node.TypeArgs.Count > 0
                ? $"{node.Name}<{string.Join(", ", node.TypeArgs.Select(MapTypeNode))}>"
                : node.Name
        };
    }


    // Helper to escape C# reserved keywords in generated identifiers
    private static readonly HashSet<string> CSharpKeywords = new HashSet<string>
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach",
        "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long",
        "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
        "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static",
        "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong",
        "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while"
    };

    private static string EscapeIdentifier(string name)
    {
        return CSharpKeywords.Contains(name) ? $"@{name}" : name;
    }

    private static string EscapeString(string s)
    {
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";
    }

    private string GenerateTailRecBody(Expr expr, string funName, List<Param> funParams, string retType, int indent)
    {
        string spaces = new string(' ', indent);
        switch (expr)
        {
            case BlockExpr block:
                {
                    var sb = new StringBuilder();
                    foreach (var elem in block.Elements)
                    {
                        if (elem is Decl d)
                        {
                            sb.AppendLine(GenerateLocalDecl(d, indent));
                        }
                        else if (elem is Expr e)
                        {
                            sb.AppendLine($"{spaces}{GenerateExpr(e)};");
                        }
                    }
                    if (block.FinalExpr != null)
                    {
                        sb.Append(GenerateTailRecBody(block.FinalExpr, funName, funParams, retType, indent));
                    }
                    else
                    {
                        sb.AppendLine($"{spaces}return SSharp.Runtime.Unit.Instance;");
                    }
                    return sb.ToString();
                }

            case IfExpr ifExpr:
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"{spaces}if ({GenerateExpr(ifExpr.Condition)})");
                    sb.AppendLine($"{spaces}{{");
                    sb.Append(GenerateTailRecBody(ifExpr.ThenBranch, funName, funParams, retType, indent + 4));
                    sb.AppendLine();
                    sb.AppendLine($"{spaces}}}");
                    sb.AppendLine($"{spaces}else");
                    sb.AppendLine($"{spaces}{{");
                    sb.Append(GenerateTailRecBody(ifExpr.ElseBranch, funName, funParams, retType, indent + 4));
                    sb.AppendLine();
                    sb.Append($"{spaces}}}");
                    return sb.ToString();
                }

            case MatchExpr matchExpr:
                {
                    SSharpType matchedType;
                    if (!_resolvedTypes.TryGetValue(matchExpr.Expression, out matchedType!))
                    {
                        matchedType = SSharpType.Any;
                    }

                    var sb = new StringBuilder();
                    sb.AppendLine($"{spaces}switch ({GenerateExpr(matchExpr.Expression)})");
                    sb.AppendLine($"{spaces}{{");
                    foreach (var c in matchExpr.Cases)
                    {
                        string patternStr = GeneratePattern(c.Pattern, matchedType);
                        if (c.Guard != null)
                        {
                            sb.AppendLine($"{spaces}    case {patternStr} when ({GenerateExpr(c.Guard)}):");
                        }
                        else
                        {
                            sb.AppendLine($"{spaces}    case {patternStr}:");
                        }
                        sb.AppendLine($"{spaces}        {{");
                        sb.Append(GenerateTailRecBody(c.Body, funName, funParams, retType, indent + 12));
                        sb.AppendLine();
                        sb.AppendLine($"{spaces}        }}");
                    }
                    sb.AppendLine($"{spaces}    default:");
                    sb.AppendLine($"{spaces}        throw new System.InvalidOperationException(\"Pattern match failed\");");
                    sb.Append($"{spaces}}}");
                    return sb.ToString();
                }


            case CallExpr call when IsRecursiveCall(call, funName):
                {
                    var sb = new StringBuilder();
                    var tempVars = new List<string>();
                    var flatArgs = new List<Expr>();
                    GetFlatArguments(call, flatArgs);

                    int count = Math.Min(flatArgs.Count, funParams.Count);

                    // 1. Evaluate arguments and store in temp variables
                    for (int i = 0; i < count; i++)
                    {
                        string tempName = $"_tailrec_temp_{funParams[i].Name}_{i}";
                        string paramType = MapTypeNode(funParams[i].Type);
                        string argExprStr;
                        if (funParams[i].Type.IsLazy)
                        {
                            string underTypeStr = MapTypeNode(funParams[i].Type with { IsLazy = false });
                            argExprStr = $"new System.Func<{underTypeStr}>(() => {GenerateExpr(flatArgs[i])})";
                        }
                        else
                        {
                            argExprStr = GenerateExpr(flatArgs[i]);
                        }
                        sb.AppendLine($"{spaces}{paramType} {tempName} = {argExprStr};");
                        tempVars.Add(tempName);
                    }

                    // 2. Assign temp variables to the actual parameters
                    for (int i = 0; i < count; i++)
                    {
                        sb.AppendLine($"{spaces}{EscapeIdentifier(funParams[i].Name)} = {tempVars[i]};");
                    }

                    // 3. continue the loop
                    sb.Append($"{spaces}continue;");
                    return sb.ToString();
                }

            default:
                return $"{spaces}return {GenerateExpr(expr)};";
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

    private void GetFlatArguments(CallExpr call, List<Expr> args)
    {
        if (call.Callee is CallExpr innerCall)
        {
            GetFlatArguments(innerCall, args);
        }
        args.AddRange(call.Arguments);
    }
}
