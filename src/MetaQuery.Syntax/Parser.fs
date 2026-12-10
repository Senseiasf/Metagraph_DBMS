namespace MetaQuery.Syntax

open System
open System.Collections.Generic
open System.Runtime.CompilerServices
open FParsec
open MetaQuery.Core

[<RequireQualifiedAccess>]
module Parser =
    type private TokenParser<'T> = Parser<'T, Diagnostic option>

    let private buildLineIndex (text: string) =
        let starts = ResizeArray<int>()
        starts.Add(0)

        for index = 0 to text.Length - 1 do
            if
                text[index] = '\n'
                || (text[index] = '\r' && (index + 1 = text.Length || text[index + 1] <> '\n'))
            then
                starts.Add(index + 1)

        starts.ToArray()

    let private positionOffset (lineStarts: int array) (position: SourcePosition) =
        lineStarts[position.Line - 1] + position.Column - 1

    let private createSpan lineStarts (first: SourceSpan) (last: SourceSpan) =
        {
            Start = first.Start
            End = last.End
            Length = positionOffset lineStarts last.End - positionOffset lineStarts first.Start
        }

    let private diagnostic code span message =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = Some span
        }

    let private index: TokenParser<int> =
        getPosition |>> fun position -> int position.Index

    let private buildParser input (tokens: Token array) : TokenParser<QueryAst> =
        let lineStarts = buildLineIndex input
        let spanThrough = createSpan lineStarts

        let kindAt i =
            if i < tokens.Length then tokens[i].Kind else TokenKind.Eof

        let consume label select : TokenParser<_> =
            fun stream ->
                let token = tokens[int stream.Index]

                match select token.Kind with
                | Some value ->
                    stream.Skip()
                    Reply(value)
                | None -> Reply(ReplyStatus.Error, expected label)

        let token kind label =
            consume label (fun actual -> if actual = kind then Some() else None)

        let spanned (parser: TokenParser<_>) =
            pipe3 index parser index (fun first result next ->
                result, spanThrough tokens[first].Span tokens[next - 1].Span)

        let failWith code span message =
            setUserState (Some(diagnostic code span message)) >>. failFatally message

        let rejectUnsupported detect =
            index
            >>= fun position ->
                match detect position with
                | Some construct ->
                    failWith
                        DiagnosticCodes.MQ202
                        tokens[position].Span
                        $"Конструкция «{construct}» не поддерживается в MetaQuery v0.1."
                | None -> preturn ()

        let isWord word position =
            kindAt position = TokenKind.Identifier word

        let closingParentheses =
            lazy
                let closing = Array.create tokens.Length -1
                let openPositions = Stack<int>()

                for position = 0 to tokens.Length - 1 do
                    match kindAt position with
                    | TokenKind.LParen -> openPositions.Push(position)
                    | TokenKind.RParen when openPositions.Count > 0 -> closing[openPositions.Pop()] <- position
                    | _ -> ()

                closing

        let callFollowedBy words position =
            let closing = closingParentheses.Value[position + 1]
            closing >= 0 && List.exists (fun word -> isWord word (closing + 1)) words

        let isVariable position =
            match kindAt position with
            | TokenKind.VariableRef _ -> true
            | _ -> false

        let isXPath position =
            match kindAt position, kindAt (position + 1) with
            | TokenKind.UnsupportedSymbol('@' | '/' | '['), _
            | TokenKind.Dot, (TokenKind.Dot | TokenKind.UnsupportedSymbol '/')
            | TokenKind.Identifier _, TokenKind.UnsupportedSymbol('/' | '[') -> true
            | TokenKind.Identifier _, TokenKind.Colon -> kindAt (position + 2) = TokenKind.Colon
            | _ -> false

        let rejectXPath =
            rejectUnsupported (fun position -> if isXPath position then Some "XPath" else None)

        let rejectXPathSource =
            rejectUnsupported (fun position ->
                if isXPath position || (isVariable position && isXPath (position + 1)) then
                    Some "XPath"
                else
                    None)

        let startsXmlName nameStart =
            Lexer.identifierEnd input nameStart > nameStart

        let isXmlNameAfter position =
            positionOffset lineStarts tokens[position].Span.End |> startsXmlName

        let isXmlNameAt position =
            kindAt position <> TokenKind.Eof
            && (positionOffset lineStarts tokens[position].Span.Start |> startsXmlName)

        let isComputedXmlConstructor position =
            let namedContent namePosition =
                kindAt namePosition = TokenKind.LBrace
                || (isXmlNameAt namePosition
                    && (kindAt (namePosition + 1) = TokenKind.LBrace
                        || (kindAt (namePosition + 1) = TokenKind.Colon
                            && isXmlNameAt (namePosition + 2)
                            && kindAt (namePosition + 3) = TokenKind.LBrace)))

            match kindAt position with
            | TokenKind.Identifier("element" | "attribute") -> namedContent (position + 1)
            | TokenKind.Identifier("document" | "text" | "comment") -> kindAt (position + 1) = TokenKind.LBrace
            | TokenKind.Identifier "processing" when
                kindAt (position + 1) = TokenKind.Minus && isWord "instruction" (position + 2)
                ->
                namedContent (position + 3)
            | _ -> false

        let rejectGroupBy =
            rejectUnsupported (fun position ->
                if isWord "group" position && kindAt (position + 1) = TokenKind.By then
                    Some "group by"
                else
                    None)

        let rejectTypedBinding =
            rejectUnsupported (fun position -> if isWord "as" position then Some "as xs:тип" else None)

        let rejectForPosition =
            rejectUnsupported (fun position ->
                if isWord "at" position && isVariable (position + 1) then
                    Some "at"
                else
                    None)

        let rejectMultiBinding =
            rejectUnsupported (fun position ->
                if kindAt position = TokenKind.Comma && isVariable (position + 1) then
                    Some "несколько переменных в одном for"
                else
                    None)

        let rejectQueryStart =
            rejectUnsupported (fun position ->
                match kindAt position, kindAt (position + 1) with
                | TokenKind.Declare, TokenKind.Identifier("function" | "namespace") ->
                    Some "declare function/namespace"
                | TokenKind.Identifier "import", TokenKind.Identifier "module" -> Some "import module"
                | TokenKind.Identifier "module", TokenKind.Identifier "namespace" -> Some "module namespace"
                | TokenKind.Less, _ when isXmlNameAfter position -> Some "XML-конструктор"
                | _ when isComputedXmlConstructor position -> Some "XML-конструктор"
                | _ when isXPath position -> Some "XPath"
                | TokenKind.Identifier word, _ ->
                    match word.ToLowerInvariant() with
                    | "insert"
                    | "delete"
                    | "replace"
                    | "rename"
                    | "copy"
                    | "update" -> Some "обновление данных"
                    | "match"
                    | "optional"
                    | "unwind"
                    | "create"
                    | "merge"
                    | "detach"
                    | "remove"
                    | "set"
                    | "with" -> Some "Cypher"
                    | "select"
                    | "ask"
                    | "describe"
                    | "construct"
                    | "prefix"
                    | "base" -> Some "SPARQL"
                    | _ -> None
                | _ -> None)

        let rejectExpressionStart =
            rejectUnsupported (fun position ->
                match kindAt position, kindAt (position + 1) with
                | TokenKind.Identifier("some" | "every" as word), TokenKind.VariableRef _ -> Some word
                | TokenKind.Identifier "if", TokenKind.LParen when callFollowedBy [ "then" ] position -> Some "if"
                | TokenKind.Identifier("typeswitch" | "switch" as word), TokenKind.LParen when
                    callFollowedBy [ "case"; "default" ] position
                    ->
                    Some word
                | TokenKind.Identifier("insert" | "delete" | "replace" | "rename" | "copy" | "update" as word), next when
                    next <> TokenKind.LParen
                    ->
                    Some word
                | TokenKind.For, _
                | TokenKind.Let, _ -> Some "вложенный FLWOR"
                | TokenKind.Less, _ when isXmlNameAfter position -> Some "XML-конструктор"
                | _ when isComputedXmlConstructor position -> Some "XML-конструктор"
                | _ when isXPath position -> Some "XPath"
                | _ -> None)

        let rejectExpressionContinuation =
            rejectUnsupported (fun position ->
                match kindAt position, kindAt (position + 1) with
                | TokenKind.Identifier("eq" | "ne" | "lt" | "le" | "gt" | "ge" | "to" as word), _ -> Some word
                | TokenKind.Identifier("cast" | "castable"), TokenKind.Identifier "as" -> Some "cast as"
                | TokenKind.Identifier "instance", TokenKind.Identifier "of" -> Some "instance of"
                | TokenKind.Identifier "treat", TokenKind.Identifier "as" -> Some "treat as"
                | _ when isXPath position -> Some "XPath"
                | _ -> None)

        let variable =
            consume "variable" (function
                | TokenKind.VariableRef name -> Some(VariableName name)
                | _ -> None)

        let identifier =
            consume "identifier" (function
                | TokenKind.Identifier name -> Some name
                | _ -> None)

        let stringLiteral =
            consume "string literal" (function
                | TokenKind.StringLiteral value -> Some value
                | _ -> None)

        let literalValue =
            consume "literal" (function
                | TokenKind.IntLiteral value -> Some(IntegerValue value)
                | TokenKind.DecimalLiteral value -> Some(DecimalValue value)
                | TokenKind.StringLiteral value -> Some(StringValue value)
                | TokenKind.True -> Some(BooleanValue true)
                | TokenKind.False -> Some(BooleanValue false)
                | TokenKind.Null -> Some NullValue
                | _ -> None)

        let comma = token TokenKind.Comma ","
        let lparen = token TokenKind.LParen "("
        let rparen = token TokenKind.RParen ")"
        let lbrace = token TokenKind.LBrace "{"
        let rbrace = token TokenKind.RBrace "}"
        let minus = token TokenKind.Minus "-"

        let expr, exprRef =
            createParserForwardedToRef<Expression * SourceSpan, Diagnostic option>()

        let field =
            pipe2 (identifier .>> token TokenKind.Colon ":") expr (fun name (value, _) -> PropertyName name, value)

        let objectLiteral = between lbrace rbrace (sepEndBy1 field comma)

        let functionCall =
            pipe2 identifier (between lparen rparen (sepBy (expr |>> fst) comma)) (fun name arguments ->
                FunctionName name, arguments)

        let primary =
            let rejectOutOfRangeLiteral =
                index
                >>= fun position ->
                    match kindAt position with
                    | TokenKind.OutOfRangeNumber raw ->
                        failWith DiagnosticCodes.MQ103 tokens[position].Span $"Numeric literal '{raw}' is out of range."
                    | _ -> preturn ()

            rejectExpressionStart
            >>. rejectOutOfRangeLiteral
            >>. choice
                    [
                        spanned literalValue |>> fun (value, span) -> Literal(value, span), span
                        spanned variable |>> fun (name, span) -> Variable(name, span), span
                        spanned functionCall
                        |>> fun ((name, args), span) -> FunctionCall(name, args, span), span
                        spanned objectLiteral
                        |>> fun (fields, span) -> ObjectLiteral(fields, span), span
                        spanned (between lparen rparen expr) |>> fun ((value, _), span) -> value, span
                    ]

        let postfix =
            let propertyAccess = token TokenKind.Dot "." >>. rejectXPath >>. spanned identifier

            pipe2 primary (many propertyAccess) (fun value properties ->
                (value, properties)
                ||> List.fold (fun (target, targetSpan) (name, nameSpan) ->
                    let span = spanThrough targetSpan nameSpan
                    Property(target, PropertyName name, span), span))

        let negate =
            spanned (minus >>. postfix)
            |>> fun ((operand, _), span) -> Unary(UnaryOperator.Negate, operand, span), span

        let unary = negate <|> postfix

        let binary operator (left, leftSpan) (right, rightSpan) =
            let span = spanThrough leftSpan rightSpan
            Binary(operator, left, right, span), span

        let binaryOperator label operators =
            consume label (fun kind ->
                operators
                |> List.tryPick (fun (tokenKind, operator) -> if kind = tokenKind then Some operator else None))

        let multiplication =
            binaryOperator
                "multiplicative operator"
                [
                    TokenKind.Star, BinaryOperator.Multiply
                    TokenKind.Div, BinaryOperator.Divide
                    TokenKind.Mod, BinaryOperator.Modulo
                ]

        let addition =
            binaryOperator
                "additive operator"
                [ TokenKind.Plus, BinaryOperator.Add; TokenKind.Minus, BinaryOperator.Subtract ]

        let comparisonOperator =
            binaryOperator
                "comparison operator"
                [
                    TokenKind.Equal, BinaryOperator.Equal
                    TokenKind.NotEqual, BinaryOperator.NotEqual
                    TokenKind.Less, BinaryOperator.Less
                    TokenKind.LessOrEqual, BinaryOperator.LessOrEqual
                    TokenKind.Greater, BinaryOperator.Greater
                    TokenKind.GreaterOrEqual, BinaryOperator.GreaterOrEqual
                ]

        let multiplicative = chainl1 unary (multiplication |>> binary)
        let additive = chainl1 multiplicative (addition |>> binary)

        let comparison =
            pipe2 additive (opt (comparisonOperator .>>. additive)) (fun left right ->
                match right with
                | Some(operator, right) -> binary operator left right
                | None -> left)
            .>> rejectExpressionContinuation

        let notExpression =
            pipe2 (many (spanned (token TokenKind.Not "not"))) comparison (fun prefixes value ->
                (prefixes, value)
                ||> List.foldBack (fun ((), startSpan) (operand, operandSpan) ->
                    let span = spanThrough startSpan operandSpan
                    Unary(UnaryOperator.Not, operand, span), span))

        let conjunction =
            chainl1 notExpression (token TokenKind.And "and" >>% binary BinaryOperator.And)

        let disjunction =
            chainl1 conjunction (token TokenKind.Or "or" >>% binary BinaryOperator.Or)

        exprRef.Value <-
            fun stream ->
                // User input can exhaust FParsec's recursive stack before semantic AST validation runs.
                if RuntimeHelpers.TryEnsureSufficientExecutionStack() then
                    disjunction stream
                else
                    failWith
                        DiagnosticCodes.MQ203
                        tokens[int stream.Index].Span
                        "Недостаточно стека для разбора вложенного выражения."
                        stream

        let direction =
            consume "direction (out, in, any)" (function
                | TokenKind.Out -> Some Axis.Outgoing
                | TokenKind.In -> Some Axis.Incoming
                | TokenKind.Any -> Some Axis.AnyDirection
                | _ -> None)

        let elements =
            spanned (token TokenKind.Elements "elements" >>. between lparen rparen stringLiteral)
            |>> fun (elementType, span) -> RootElements(ElementType elementType, span)

        let hierarchy kind keyword axis =
            let args = variable .>>. opt (comma >>. stringLiteral)

            spanned (token kind keyword >>. between lparen rparen args)
            |>> fun ((origin, elementType), span) -> Step(origin, axis, elementType, span)

        let neighbors =
            let args =
                pipe3 (variable .>> comma) (opt (stringLiteral .>> comma)) direction (fun a b c -> a, b, c)

            spanned (token TokenKind.Neighbors "neighbors" >>. between lparen rparen args)
            |>> fun ((origin, relationType, axis), span) -> Step(origin, axis, relationType, span)

        let source =
            choice
                [
                    elements
                    neighbors
                    hierarchy TokenKind.Children "children" Axis.Children
                    hierarchy TokenKind.Descendants "descendants" Axis.Descendants
                ]

        let forClause sourceParser =
            let binding =
                variable .>> rejectForPosition .>> rejectTypedBinding .>> rejectMultiBinding

            spanned (
                token TokenKind.For "for" >>. binding .>> token TokenKind.In "in"
                .>>. sourceParser
            )
            .>> rejectMultiBinding
            .>> rejectXPath
            |>> fun ((name, source), span) -> ForClause(name, source, span)

        let letClause =
            let binding = variable .>> rejectTypedBinding .>> token TokenKind.Assign ":="

            spanned (token TokenKind.Let "let" >>. binding .>>. expr)
            |>> fun ((name, (expression, _)), span) -> LetClause(name, expression, span)

        let declaration =
            spanned (
                token TokenKind.Declare "declare"
                >>. token TokenKind.Variable "variable"
                >>. variable
                .>> rejectTypedBinding
                .>> token TokenKind.External "external"
                .>> token TokenKind.Semicolon ";"
            )

        let orderItem =
            let descending =
                (token TokenKind.Ascending "ascending" >>% false)
                <|> (token TokenKind.Descending "descending" >>% true)

            spanned (expr .>>. opt descending)
            |>> fun (((expression, _), direction), span) ->
                {
                    Expression = expression
                    Descending = defaultArg direction false
                    Span = span
                }

        let orderBy =
            token TokenKind.Order "order"
            >>. token TokenKind.By "by"
            >>. sepBy1 orderItem comma

        let projection =
            spanned (token TokenKind.Return "return" >>. expr)
            |>> fun ((expression, syntaxSpan), span) ->
                let result =
                    match expression with
                    | ObjectLiteral(fields, objectSpan) when syntaxSpan.Start = objectSpan.Start ->
                        ObjectProjection fields
                    | _ -> ValueProjection expression

                result, span

        let page kind keyword =
            let number =
                consume "numeric literal" (function
                    | TokenKind.IntLiteral value -> Some(Some value)
                    | TokenKind.DecimalLiteral _
                    | TokenKind.OutOfRangeNumber _ -> Some None
                    | _ -> None)

            let integer =
                spanned (opt minus .>>. number)
                >>= fun ((sign, parsed), span) ->
                    match parsed with
                    | Some value ->
                        let value = if Option.isSome sign then -value else value

                        if int64 Int32.MinValue <= value && value <= int64 Int32.MaxValue then
                            preturn (int value)
                        else
                            failWith
                                DiagnosticCodes.MQ308
                                span
                                $"После {keyword} ожидается целое число в диапазоне Int32."
                    | None ->
                        failWith DiagnosticCodes.MQ308 span $"После {keyword} ожидается целое число в диапазоне Int32."

            spanned (token kind keyword >>. integer)

        let body =
            pipe5
                (rejectQueryStart >>. many (declaration .>> rejectQueryStart))
                (forClause (rejectXPathSource >>. elements)
                 .>>. many (forClause (rejectXPathSource >>. source) <|> letClause))
                (opt (token TokenKind.Where "where" >>. (expr |>> fst)) .>> rejectGroupBy)
                (opt orderBy .>> rejectGroupBy)
                (projection
                 .>>. opt (page TokenKind.Limit "limit")
                 .>>. opt (page TokenKind.Offset "offset"))
                (fun prolog (first, rest) where order ((projection, limit), offset) ->
                    prolog, first :: rest, where, order, projection, limit, offset)

        (spanned body .>> eof)
        |>> fun ((prolog, clauses, where, order, projection, limit, offset), span) ->
            {
                Prolog = prolog
                Clauses = clauses
                Where = where
                OrderBy = defaultArg order []
                Return = projection
                Limit = limit
                Offset = offset
                Span = span
            }

    let parse (input: string) : Result<QueryAst, Diagnostic list> =
        match Lexer.tokenizeForParser input with
        | Result.Error diagnostics -> Result.Error diagnostics
        | Result.Ok tokens ->
            let tokens = List.toArray tokens
            let parser = buildParser input tokens
            // FParsec advances one character per token. The lexer supplies the original UTF-16 spans.
            let stream = String(' ', tokens.Length - 1)

            match runParserOnString parser None "query" stream with
            | Success(ast, _, _) -> Result.Ok ast
            | Failure(_, _, Some error) -> Result.Error [ error ]
            | Failure(_, parserError, None) ->
                let token = tokens[int parserError.Position.Index]

                let syntaxError code message =
                    let labels =
                        ErrorMessageList.ToSortedArray parserError.Messages
                        |> Array.choose (function
                            | Expected label -> Some $"'{label}'"
                            | _ -> None)

                    if Array.isEmpty labels then
                        code, message
                    else
                        let alternatives = String.concat " or " labels
                        code, $"{message} Expected {alternatives}."

                let code, message =
                    match token.Kind with
                    | TokenKind.Eof -> syntaxError DiagnosticCodes.MQ201 "Unexpected end of query."
                    | TokenKind.UnsupportedSymbol symbol -> DiagnosticCodes.MQ101, $"Unexpected character '{symbol}'."
                    | TokenKind.OutOfRangeNumber raw ->
                        DiagnosticCodes.MQ103, $"Numeric literal '{raw}' is out of range."
                    | _ -> syntaxError DiagnosticCodes.MQ200 "Unexpected token."

                Result.Error [ diagnostic code token.Span message ]
