using System;
using System.Collections.Generic;

namespace SSharp.Compiler;

public class Parser
{
    private readonly List<Token> _tokens;
    private int _current = 0;

    public List<string> Errors { get; } = new();

    private enum Precedence
    {
        None,
        Assignment,  // =
        Pipe,        // |>
        Match,       // match
        Equality,    // == !=
        Comparison,  // < <= > >=
        Cons,        // ::
        Term,        // + -
        Factor,      // * / %
        Unary,       // ! - (prefix)
        Call         // ( [
    }

    public Parser(List<Token> tokens)
    {
        _tokens = tokens;
    }

    private void Error(Token token, string message)
    {
        if (token.Type == TokenType.EOF)
        {
            Errors.Add($"[{token.Line}:{token.Column}] Error at end: {message}");
        }
        else
        {
            Errors.Add($"[{token.Line}:{token.Column}] Error at '{token.Lexeme}': {message}");
        }
    }

    public Program ParseProgram()
    {
        var decls = new List<Decl>();
        while (!IsAtEnd())
        {
            try
            {
                var decl = ParseDecl();
                if (decl != null)
                {
                    decls.Add(decl);
                }
            }
            catch (Exception)
            {
                Synchronize();
            }
        }
        return new Program(decls);
    }

    private Decl ParseDecl()
    {
        if (Match(TokenType.Import)) return ParseImportDecl();
        if (Check(TokenType.Sealed))
        {
            Token sealedToken = Advance();
            if (Match(TokenType.Trait)) return ParseTraitDecl(sealedToken);
            if (Match(TokenType.Class)) return ParseClassDecl(sealedToken, isCase: false);
            Error(sealedToken, "Expected 'trait' or 'class' after 'sealed'.");
            throw new Exception("Parse error");
        }
        if (Match(TokenType.Trait)) return ParseTraitDecl(null);
        if (Check(TokenType.Class)) return ParseClassDecl(null, isCase: false);
        if (Match(TokenType.Case))
        {
            Token caseToken = Previous();
            if (Match(TokenType.Class))
            {
                return ParseClassDecl(caseToken, isCase: true);
            }
            if (Check(TokenType.Identifier) && Peek().Lexeme == "object")
            {
                Advance(); // Consume identifier 'object'
                Token objName = Consume(TokenType.Identifier, "Expected object name.");
                TypeNode? extendsType = null;
                if (Match(TokenType.Extends))
                {
                    extendsType = ParseType();
                }
                Match(TokenType.Semicolon);
                return new ClassDecl(objName.Lexeme, new List<TypeParam>(), new List<Param>(), extendsType, IsCase: true, caseToken.Line, caseToken.Column);
            }
            Error(caseToken, "Expected 'class' or 'object' after 'case'.");
            throw new Exception("Parse error");
        }
        bool isTailRec = false;
        if (Match(TokenType.At))
        {
            Token annot = Consume(TokenType.Identifier, "Expected annotation name after '@'.");
            if (annot.Lexeme == "tailrec")
            {
                isTailRec = true;
            }
            else
            {
                Error(annot, $"Unknown annotation '@{annot.Lexeme}'.");
            }
        }

        if (Match(TokenType.Data)) return ParseDataDecl();
        if (Match(TokenType.TypeAlias)) return ParseTypeAliasDecl();
        if (Match(TokenType.Def)) return ParseFunDecl(isTailRec);
        if (isTailRec)
        {
            Error(Previous(), "Annotation '@tailrec' can only be applied to functions.");
            throw new Exception("Parse error");
        }
        bool isLazy = false;
        if (Match(TokenType.Lazy))
        {
            Consume(TokenType.Val, "Expected 'val' after 'lazy'.");
            isLazy = true;
        }
        if (isLazy) return ParseValDecl(isLazy: true);
        if (Match(TokenType.Val)) return ParseValDecl(isLazy: false);

        // Top level expression
        Expr expr = ParseExpression();
        Match(TokenType.Semicolon);
        return new ExprDecl(expr);
    }

    private Decl ParseImportDecl()
    {
        Token path = Consume(TokenType.StringLiteral, "Expected string literal after 'import'.");
        Match(TokenType.Semicolon);
        return new ImportDecl((string)path.Value!);
    }

    private Decl ParseTypeAliasDecl()
    {
        Token name = Consume(TokenType.Identifier, "Expected type alias name after 'type'.");
        List<TypeParam> typeParams = ParseTypeParams();
        Consume(TokenType.Assign, "Expected '=' after type alias name.");
        TypeNode target = ParseType();
        Match(TokenType.Semicolon);
        return new TypeAliasDecl(name.Lexeme, typeParams, target, name.Line, name.Column);
    }

    private Decl ParseDataDecl()
    {
        Token name = Consume(TokenType.Identifier, "Expected data type name after 'data'.");
        List<TypeParam> typeParams = ParseTypeParams();
        Consume(TokenType.Assign, "Expected '=' after data type name.");

        var constructors = new List<DataConstructor>();
        do
        {
            Token ctorName = Consume(TokenType.Identifier, "Expected constructor name.");
            var @params = new List<Param>();

            if (Match(TokenType.LParen))
            {
                if (!Check(TokenType.RParen))
                {
                    do
                    {
                        Token paramName = Consume(TokenType.Identifier, "Expected parameter name.");
                        Consume(TokenType.Colon, "Expected ':' after parameter name.");
                        TypeNode paramType = ParseType();
                        @params.Add(new Param(paramName.Lexeme, paramType, paramName.Line, paramName.Column));
                    } while (Match(TokenType.Comma));
                }
                Consume(TokenType.RParen, "Expected ')' after constructor parameters.");
            }

            constructors.Add(new DataConstructor(ctorName.Lexeme, @params, ctorName.Line, ctorName.Column));
        } while (Match(TokenType.Bar));

        Match(TokenType.Semicolon);
        return new DataDecl(name.Lexeme, typeParams, constructors, name.Line, name.Column);
    }


    private List<TypeParam> ParseTypeParams()
    {
        var typeParams = new List<TypeParam>();
        if (Match(TokenType.LBracket))
        {
            do
            {
                Variance variance = Variance.Invariant;
                if (Match(TokenType.Plus))
                {
                    variance = Variance.Covariant;
                }
                else if (Match(TokenType.Minus))
                {
                    variance = Variance.Contravariant;
                }
                Token tp = Consume(TokenType.Identifier, "Expected type parameter name.");
                typeParams.Add(new TypeParam(tp.Lexeme, variance));
            } while (Match(TokenType.Comma));
            Consume(TokenType.RBracket, "Expected ']' after type parameters.");
        }
        return typeParams;
    }

    private Decl ParseTraitDecl(Token? sealedToken)
    {
        Token name = Consume(TokenType.Identifier, "Expected trait name.");
        var typeParams = ParseTypeParams();
        Match(TokenType.Semicolon);
        int line = sealedToken?.Line ?? name.Line;
        int col = sealedToken?.Column ?? name.Column;
        return new TraitDecl(name.Lexeme, typeParams, line, col);
    }

    private Decl ParseClassDecl(Token? caseOrSealedToken, bool isCase)
    {
        Token name = Consume(TokenType.Identifier, "Expected class name.");
        var typeParams = ParseTypeParams();

        var constructorParams = new List<Param>();
        if (Match(TokenType.LParen))
        {
            if (!Check(TokenType.RParen))
            {
                do
                {
                    Token paramName = Consume(TokenType.Identifier, "Expected parameter name.");
                    Consume(TokenType.Colon, "Expected ':' after parameter name.");
                    TypeNode paramType = ParseType();
                    constructorParams.Add(new Param(paramName.Lexeme, paramType, paramName.Line, paramName.Column));
                } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RParen, "Expected ')' after constructor parameters.");
        }

        TypeNode? extendsType = null;
        if (Match(TokenType.Extends))
        {
            extendsType = ParseType();
        }

        Match(TokenType.Semicolon);
        int line = caseOrSealedToken?.Line ?? name.Line;
        int col = caseOrSealedToken?.Column ?? name.Column;
        return new ClassDecl(name.Lexeme, typeParams, constructorParams, extendsType, isCase, line, col);
    }

    private Decl ParseFunDecl(bool isTailRec = false)
    {
        Token name = Consume(TokenType.Identifier, "Expected function name.");
        var typeParams = ParseTypeParams();

        var @params = new List<Param>();
        do
        {
            Consume(TokenType.LParen, "Expected '(' before parameter list.");
            if (!Check(TokenType.RParen))
            {
                do
                {
                    Token paramName = Consume(TokenType.Identifier, "Expected parameter name.");
                    Consume(TokenType.Colon, "Expected ':' after parameter name.");
                    TypeNode paramType = ParseType();
                    @params.Add(new Param(paramName.Lexeme, paramType, paramName.Line, paramName.Column));
                } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RParen, "Expected ')' after parameter list.");
        } while (Check(TokenType.LParen));

        TypeNode? returnType = null;
        if (Match(TokenType.Colon))
        {
            returnType = ParseType();
        }

        Consume(TokenType.Assign, "Expected '=' before function body.");
        Expr body = ParseExpression();
        Match(TokenType.Semicolon);

        return new FunDecl(name.Lexeme, typeParams, @params, returnType, body, name.Line, name.Column, isTailRec);
    }

    private Decl ParseValDecl(bool isLazy = false)
    {
        Token name = Consume(TokenType.Identifier, "Expected value name.");
        TypeNode? type = null;
        if (Match(TokenType.Colon))
        {
            type = ParseType();
        }
        Consume(TokenType.Assign, "Expected '=' after value name.");
        Expr value = ParseExpression();
        Match(TokenType.Semicolon);

        return new ValDecl(name.Lexeme, type, value, name.Line, name.Column, isLazy);
    }

    private TypeNode ParseType()
    {
        bool isLazy = false;
        if (Match(TokenType.Arrow) || Match(TokenType.ArrowThin))
        {
            isLazy = true;
        }

        TypeNode baseType;
        if (Match(TokenType.LParen))
        {
            var types = new List<TypeNode>();
            if (!Check(TokenType.RParen))
            {
                do
                {
                    types.Add(ParseType());
                } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RParen, "Expected ')' after type list.");

            if (types.Count == 0)
            {
                baseType = new TypeNode("Unit", new List<TypeNode>(), isLazy);
            }
            else if (types.Count == 1 && Peek().Type != TokenType.Arrow)
            {
                baseType = isLazy ? types[0] with { IsLazy = true } : types[0];
            }
            else if (Peek().Type == TokenType.Arrow)
            {
                Advance(); // consume '=>'
                TypeNode retType = ParseType();
                var funArgs = new List<TypeNode>(types) { retType };
                return new TypeNode("Fun", funArgs, isLazy);
            }
            else
            {
                baseType = new TypeNode($"Tuple{types.Count}", types, isLazy);
            }
        }
        else
        {
            Token name = Consume(TokenType.Identifier, "Expected type name.");
            var typeArgs = new List<TypeNode>();
            if (Match(TokenType.LBracket))
            {
                do
                {
                    typeArgs.Add(ParseType());
                } while (Match(TokenType.Comma));
                Consume(TokenType.RBracket, "Expected ']' after type arguments.");
            }
            baseType = new TypeNode(name.Lexeme, typeArgs, isLazy);
        }

        // Support function types: A => B
        if (!isLazy && Match(TokenType.Arrow))
        {
            TypeNode returnType = ParseType();
            return new TypeNode("Fun", new List<TypeNode> { baseType, returnType });
        }
        return baseType;
    }

    private Expr ParseExpression(Precedence precedence = Precedence.None)
    {
        Token token = Advance();
        Expr expr = ParsePrefix(token);

        while (precedence < GetPrecedence(Peek().Type))
        {
            token = Advance();
            expr = ParseInfix(expr, token);
        }

        return expr;
    }

    private Expr ParsePrefix(Token token)
    {
        switch (token.Type)
        {
            case TokenType.IntLiteral:
            case TokenType.DoubleLiteral:
            case TokenType.StringLiteral:
            case TokenType.True:
            case TokenType.False:
                return new LiteralExpr(token.Value, token.Type, token.Line, token.Column);

            case TokenType.LParen:
                if (IsLambdaAhead())
                {
                    return ParseLambdaExpr(token);
                }
                if (Match(TokenType.RParen))
                {
                    return new UnitExpr(token.Line, token.Column);
                }
                Expr expr = ParseExpression();
                if (Match(TokenType.Comma))
                {
                    var elements = new List<Expr> { expr };
                    do
                    {
                        elements.Add(ParseExpression());
                    } while (Match(TokenType.Comma));
                    Consume(TokenType.RParen, "Expected ')' after tuple elements.");
                    return new TupleExpr(elements, token.Line, token.Column);
                }
                Consume(TokenType.RParen, "Expected ')' after expression.");
                return expr;

            case TokenType.LBrace:
                return ParseBlockExpr(token);

            case TokenType.If:
                return ParseIfExpr(token);

            case TokenType.For:
                return ParseForExpr(token);

            case TokenType.Identifier:
                if (Peek().Type == TokenType.Arrow)
                {
                    var param = new Param(token.Lexeme, new TypeNode("Any"), token.Line, token.Column);
                    Consume(TokenType.Arrow, "Expected '=>' after lambda parameter.");
                    Expr body = ParseExpression();
                    return new LambdaExpr(new List<Param> { param }, body, token.Line, token.Column);
                }
                return new IdentifierExpr(token.Lexeme, token.Line, token.Column);

            case TokenType.Minus:
            case TokenType.Bang:
                Expr right = ParseExpression(Precedence.Unary);
                return new UnaryExpr(token, right);

            default:
                Error(token, $"Unexpected token '{token.Lexeme}' in expression.");
                return new UnitExpr(token.Line, token.Column);
        }
    }

    private Expr ParseInfix(Expr left, Token op)
    {
        switch (op.Type)
        {
            case TokenType.Plus:
            case TokenType.Minus:
            case TokenType.Asterisk:
            case TokenType.Slash:
            case TokenType.Percent:
            case TokenType.Equals:
            case TokenType.NotEquals:
            case TokenType.LessThan:
            case TokenType.LessOrEqual:
            case TokenType.GreaterThan:
            case TokenType.GreaterOrEqual:
            case TokenType.ColonColon:
                Precedence prec = GetPrecedence(op.Type);
                Expr right = ParseExpression(op.Type == TokenType.ColonColon ? prec - 1 : prec);
                return new BinaryExpr(left, op, right);

            case TokenType.LParen:
                return ParseCallExpr(left, op);

            case TokenType.LBracket:
                return ParseGenericCallExpr(left, op);

            case TokenType.Match:
                return ParseMatchExpr(left, op);

            case TokenType.Pipe:
                Precedence pipePrec = GetPrecedence(op.Type);
                Expr rightPipe = ParseExpression(pipePrec);
                return DesugarPipe(left, rightPipe, op);

            case TokenType.Dot:
                return ParseMemberAccessExpr(left, op);

            default:
                throw new Exception($"Unimplemented infix operator: {op.Type}");
        }
    }

    private Expr DesugarPipe(Expr left, Expr right, Token op)
    {
        if (right is CallExpr call)
        {
            var newArgs = new List<Expr>(call.Arguments) { left };
            return new CallExpr(call.Callee, newArgs, call.TypeArgs, op.Line, op.Column);
        }
        return new CallExpr(right, new List<Expr> { left }, new List<TypeNode>(), op.Line, op.Column);
    }

    private Expr ParseCallExpr(Expr callee, Token lParen)
    {
        var args = new List<Expr>();
        if (!Check(TokenType.RParen))
        {
            do
            {
                args.Add(ParseExpression());
            } while (Match(TokenType.Comma));
        }
        Consume(TokenType.RParen, "Expected ')' after call arguments.");
        return new CallExpr(callee, args, new List<TypeNode>(), lParen.Line, lParen.Column);
    }

    private Expr ParseGenericCallExpr(Expr callee, Token lBracket)
    {
        var typeArgs = new List<TypeNode>();
        do
        {
            typeArgs.Add(ParseType());
        } while (Match(TokenType.Comma));
        Consume(TokenType.RBracket, "Expected ']' after generic type arguments.");

        Consume(TokenType.LParen, "Expected '(' after generic type arguments for function call.");
        var args = new List<Expr>();
        if (!Check(TokenType.RParen))
        {
            do
            {
                args.Add(ParseExpression());
            } while (Match(TokenType.Comma));
        }
        Consume(TokenType.RParen, "Expected ')' after call arguments.");
        return new CallExpr(callee, args, typeArgs, lBracket.Line, lBracket.Column);
    }

    private Expr ParseMemberAccessExpr(Expr receiver, Token dotToken)
    {
        // If the token after '.' is not an identifier, or if it is an identifier but followed by another operator
        // or not part of a tuple index (_1.._8), check if it's function composition.
        // In SSharp, method calls on objects are prohibited. The only member access is tuple indices (_1.._8) or record fields.
        // However, in Haskell-style function composition: `f . g` or `f . g . h`, both LHS and RHS are function expressions.
        // If the next token is LParen (e.g. `f . (x => x + 1)`), it's definitely composition!
        if (Check(TokenType.LParen))
        {
            Expr rightExpr = ParseExpression(Precedence.Call);
            return new CallExpr(new IdentifierExpr("compose", dotToken.Line, dotToken.Column),
                new List<Expr> { receiver, rightExpr }, new List<TypeNode>(), dotToken.Line, dotToken.Column);
        }

        Token memberToken = Consume(TokenType.Identifier, "Expected member name or function expression after '.'.");
        string member = memberToken.Lexeme;

        // Check for generic type args: obj.method[T](args)
        var typeArgs = new List<TypeNode>();
        if (Match(TokenType.LBracket))
        {
            do
            {
                typeArgs.Add(ParseType());
            } while (Match(TokenType.Comma));
            Consume(TokenType.RBracket, "Expected ']' after generic type arguments.");
        }

        // Check if it is a method call (args) or property access
        if (Match(TokenType.LParen))
        {
            var callArgs = new List<Expr>();
            if (!Check(TokenType.RParen))
            {
                do
                {
                    callArgs.Add(ParseExpression());
                } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RParen, "Expected ')' after method arguments.");
            return new MemberAccessExpr(receiver, member, typeArgs, callArgs, dotToken.Line, dotToken.Column);
        }

        // If member is a tuple element index (_1, _2, etc.), return MemberAccessExpr
        if (member.Length == 2 && member[0] == '_' && member[1] >= '1' && member[1] <= '8')
        {
            return new MemberAccessExpr(receiver, member, typeArgs, null, dotToken.Line, dotToken.Column);
        }

        // Check if dot is followed by another infix operator or EOF, or if it's another dot or pipe
        // In functional SSharp, obj.field is only allowed on record/class types. But identifiers can also be functions!
        // We can parse it as a BinaryExpr with TokenType.Dot so TypeChecker can resolve whether receiver is a record/tuple or a function!
        // Or we can return a BinaryExpr(receiver, dotToken, new IdentifierExpr(member, memberToken.Line, memberToken.Column)).
        return new BinaryExpr(receiver, dotToken, new IdentifierExpr(member, memberToken.Line, memberToken.Column));
    }

    private Expr ParseMatchExpr(Expr expression, Token matchToken)
    {
        Consume(TokenType.LBrace, "Expected '{' after match.");
        var cases = new List<MatchCase>();
        while (!Check(TokenType.RBrace) && !IsAtEnd())
        {
            cases.Add(ParseMatchCase());
        }
        Consume(TokenType.RBrace, "Expected '}' at the end of match expression.");
        return new MatchExpr(expression, cases, matchToken.Line, matchToken.Column);
    }

    private MatchCase ParseMatchCase()
    {
        Token caseToken = Consume(TokenType.Case, "Expected 'case' in pattern match.");
        Pattern pattern = ParsePattern();

        // Optional guard: if <expression>
        Expr? guard = null;
        if (Match(TokenType.If))
        {
            guard = ParseExpression();
        }

        Consume(TokenType.Arrow, "Expected '=>' after case pattern.");
        Expr body = ParseExpression();
        Match(TokenType.Semicolon);
        return new MatchCase(pattern, guard, body, caseToken.Line, caseToken.Column);
    }

    private Pattern ParsePrimaryPattern()
    {
        Token token = Advance();
        switch (token.Type)
        {
            case TokenType.Underscore:
                return new WildcardPattern(token.Line, token.Column);

            case TokenType.IntLiteral:
            case TokenType.DoubleLiteral:
            case TokenType.StringLiteral:
            case TokenType.True:
            case TokenType.False:
                return new LiteralPattern(token.Value, token.Type, token.Line, token.Column);

            case TokenType.Identifier:
                if (Match(TokenType.LParen))
                {
                    var subPatterns = new List<Pattern>();
                    if (!Check(TokenType.RParen))
                    {
                        do
                        {
                            subPatterns.Add(ParsePattern());
                        } while (Match(TokenType.Comma));
                    }
                    Consume(TokenType.RParen, "Expected ')' after constructor subpatterns.");
                    return new ConstructorPattern(token.Lexeme, subPatterns, token.Line, token.Column);
                }
                else
                {
                    if (char.IsUpper(token.Lexeme[0]))
                    {
                        return new ConstructorPattern(token.Lexeme, new List<Pattern>(), token.Line, token.Column);
                    }
                    else
                    {
                        // Could be: identifier  OR  identifier @ subPattern (as-pattern)
                        if (Match(TokenType.At))
                        {
                            Pattern subPattern = ParsePrimaryPattern();
                            return new AsPattern(token.Lexeme, subPattern, token.Line, token.Column);
                        }
                        return new IdentifierPattern(token.Lexeme, token.Line, token.Column);
                    }
                }

            case TokenType.LParen:
                {
                    var subPatterns = new List<Pattern>();
                    if (!Check(TokenType.RParen))
                    {
                        do
                        {
                            subPatterns.Add(ParsePattern());
                        } while (Match(TokenType.Comma));
                    }
                    Consume(TokenType.RParen, "Expected ')' after tuple pattern.");
                    if (subPatterns.Count == 1)
                    {
                        return subPatterns[0];
                    }
                    return new TuplePattern(subPatterns, token.Line, token.Column);
                }

            default:
                Error(token, "Expected pattern.");
                return new WildcardPattern(token.Line, token.Column);
        }
    }

    private Pattern ParsePattern()
    {
        Pattern pattern = ParsePrimaryPattern();

        while (Match(TokenType.ColonColon))
        {
            Token op = Previous();
            Pattern right = ParsePattern(); // Right-associative recursion
            pattern = new ConstructorPattern("Cons", new List<Pattern> { pattern, right }, op.Line, op.Column);
        }

        return pattern;
    }


    private Expr ParseBlockExpr(Token braceToken)
    {
        var elements = new List<ASTNode>();
        Expr? finalExpr = null;

        while (!Check(TokenType.RBrace) && !IsAtEnd())
        {
            if (Check(TokenType.Val) || Check(TokenType.Def) || Check(TokenType.At) || Check(TokenType.Lazy))
            {
                elements.Add(ParseDecl());
            }
            else
            {
                Expr expr = ParseExpression();
                if (Check(TokenType.RBrace))
                {
                    finalExpr = expr;
                }
                else
                {
                    elements.Add(expr);
                    Match(TokenType.Semicolon);
                }
            }
        }

        Consume(TokenType.RBrace, "Expected '}' at the end of block expression.");
        return new BlockExpr(elements, finalExpr, braceToken.Line, braceToken.Column);
    }

    private Expr ParseIfExpr(Token ifToken)
    {
        Consume(TokenType.LParen, "Expected '(' after 'if'.");
        Expr cond = ParseExpression();
        Consume(TokenType.RParen, "Expected ')' after 'if' condition.");
        Expr thenBranch = ParseExpression();
        Consume(TokenType.Else, "Expected 'else' after 'if' branch.");
        Expr elseBranch = ParseExpression();
        return new IfExpr(cond, thenBranch, elseBranch, ifToken.Line, ifToken.Column);
    }

    private Expr ParseForExpr(Token forToken)
    {
        bool isBrace = Match(TokenType.LBrace);
        if (!isBrace)
        {
            Consume(TokenType.LParen, "Expected '{' or '(' after 'for'.");
        }
        TokenType closeToken = isBrace ? TokenType.RBrace : TokenType.RParen;

        var enumerators = new List<ForEnumerator>();

        while (!Check(closeToken) && !IsAtEnd())
        {
            if (Match(TokenType.If))
            {
                Token ifTok = Previous();
                Expr cond;
                if (Check(TokenType.LParen) && !isBrace)
                {
                    Consume(TokenType.LParen, "Expected '(' before if condition.");
                    cond = ParseExpression();
                    Consume(TokenType.RParen, "Expected ')' after if condition.");
                }
                else
                {
                    cond = ParseExpression();
                }
                enumerators.Add(new ForFilter(cond, ifTok.Line, ifTok.Column));
            }
            else
            {
                Pattern pattern = ParsePattern();
                Token arrow = Consume(TokenType.LeftArrow, "Expected '<-' after pattern in for generator.");
                Expr source = ParseExpression();
                enumerators.Add(new ForGenerator(pattern, source, arrow.Line, arrow.Column));
            }

            Match(TokenType.Semicolon);
        }

        Consume(closeToken, $"Expected '{ (isBrace ? "}" : ")") }' after for enumerators.");
        Consume(TokenType.Yield, "Expected 'yield' in for comprehension.");
        Expr yieldExpr = ParseExpression();

        if (enumerators.Count == 0 || enumerators[0] is not ForGenerator)
        {
            Error(forToken, "A for-comprehension must begin with a generator (e.g. 'x <- xs').");
        }

        return new ForExpr(enumerators, yieldExpr, forToken.Line, forToken.Column);
    }

    private Expr ParseLambdaExpr(Token lParen)
    {
        var paramsList = new List<Param>();
        if (!Check(TokenType.RParen))
        {
            do
            {
                Token paramName = Consume(TokenType.Identifier, "Expected parameter name.");
                Consume(TokenType.Colon, "Expected ':' after parameter name.");
                TypeNode paramType = ParseType();
                paramsList.Add(new Param(paramName.Lexeme, paramType, paramName.Line, paramName.Column));
            } while (Match(TokenType.Comma));
        }
        Consume(TokenType.RParen, "Expected ')' after lambda parameter list.");
        Consume(TokenType.Arrow, "Expected '=>' after lambda parameters.");
        Expr body = ParseExpression();
        return new LambdaExpr(paramsList, body, lParen.Line, lParen.Column);
    }

    private bool IsLambdaAhead()
    {
        int depth = 1;
        int i = _current;
        while (i < _tokens.Count)
        {
            Token token = _tokens[i];
            if (token.Type == TokenType.LParen) depth++;
            else if (token.Type == TokenType.RParen) depth--;
            
            i++;
            if (depth == 0) break;
        }
        if (i < _tokens.Count)
        {
            return _tokens[i].Type == TokenType.Arrow;
        }
        return false;
    }

    private Precedence GetPrecedence(TokenType type)
    {
        return type switch
        {
            TokenType.Assign => Precedence.Assignment,
            TokenType.Pipe => Precedence.Pipe,
            TokenType.Match => Precedence.Match,
            TokenType.Equals or TokenType.NotEquals => Precedence.Equality,
            TokenType.LessThan or TokenType.LessOrEqual or TokenType.GreaterThan or TokenType.GreaterOrEqual => Precedence.Comparison,
            TokenType.ColonColon => Precedence.Cons,
            TokenType.Plus or TokenType.Minus => Precedence.Term,
            TokenType.Asterisk or TokenType.Slash or TokenType.Percent => Precedence.Factor,
            TokenType.LParen or TokenType.LBracket or TokenType.Dot => Precedence.Call,
            _ => Precedence.None
        };
    }

    private bool IsAtEnd() => Peek().Type == TokenType.EOF;

    private Token Peek() => _tokens[_current];

    private Token Previous() => _tokens[_current - 1];

    private Token Advance()
    {
        if (!IsAtEnd()) _current++;
        return Previous();
    }

    private bool Check(TokenType type)
    {
        if (IsAtEnd()) return false;
        return Peek().Type == type;
    }

    private bool Match(TokenType type)
    {
        if (Check(type))
        {
            Advance();
            return true;
        }
        return false;
    }

    private Token Consume(TokenType type, string message)
    {
        if (Check(type)) return Advance();

        Token token = Peek();
        Error(token, message);
        throw new Exception(message);
    }

    private void Synchronize()
    {
        Advance();

        while (!IsAtEnd())
        {
            if (Previous().Type == TokenType.Semicolon) return;

            switch (Peek().Type)
            {
                case TokenType.Import:
                case TokenType.Val:
                case TokenType.Def:
                case TokenType.If:
                case TokenType.Match:
                case TokenType.Trait:
                case TokenType.Class:
                case TokenType.Case:
                    return;
            }

            Advance();
        }
    }
}
