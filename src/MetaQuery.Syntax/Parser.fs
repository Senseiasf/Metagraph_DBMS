namespace MetaQuery.Syntax

open System
open System.Globalization
open FParsec
open MetaQuery.Core

[<RequireQualifiedAccess>]
module Parser =
    type private LineIndex = int[]

    let private buildLineIndex (text: string) : LineIndex =
        let starts = ResizeArray<int>()
        starts.Add(0)
        let mutable i = 0

        while i < text.Length do
            if text.[i] = '\r' then
                if i + 1 < text.Length && text.[i + 1] = '\n' then
                    i <- i + 2
                else
                    i <- i + 1

                starts.Add(i)
            elif text.[i] = '\n' then
                i <- i + 1
                starts.Add(i)
            else
                i <- i + 1

        starts.ToArray()

    let private offsetToPosition (lineStarts: LineIndex) (offset: int) : SourcePosition =
        let mutable lo = 0
        let mutable hi = lineStarts.Length - 1

        while lo < hi do
            let mid = lo + (hi - lo + 1) / 2

            if lineStarts.[mid] <= offset then
                lo <- mid
            else
                hi <- mid - 1

        {
            Line = lo + 1
            Column = offset - lineStarts.[lo] + 1
        }

    let private spanFromOffsets (lineStarts: LineIndex) (startOffset: int) (endOffset: int) : SourceSpan =
        {
            Start = offsetToPosition lineStarts startOffset
            End = offsetToPosition lineStarts endOffset
            Length = max 0 (endOffset - startOffset)
        }

    let private buildParser (text: string) (lineStarts: LineIndex) : Parser<QueryAst, unit> =
        let getOffset: Parser<int, unit> = getPosition |>> fun pos -> int pos.Index

        let pComment, pCommentRef = createParserForwardedToRef<unit, unit>()

        let pCommentBody =
            many (choice [ pComment; notFollowedBy (pstring ":)") >>. skipAnyChar ])
            |>> ignore

        pCommentRef.Value <- pstring "(:" >>. pCommentBody .>> pstring ":)"

        let ws: Parser<unit, unit> =
            skipMany (choice [ skipMany1 (satisfy Char.IsWhiteSpace); pComment ])

        let withSpan (p: Parser<'a, unit>) : Parser<'a * SourceSpan * int * int, unit> =
            pipe3 getOffset p getOffset (fun s value e -> value, spanFromOffsets lineStarts s e, s, e)
            .>> ws

        let symbol (s: string) = pstring s .>> ws

        let identifierBoundary =
            getOffset
            >>= fun offset ->
                if Lexer.identifierPartLength text offset = 0 then
                    preturn ()
                else
                    fail "expected an identifier boundary"

        let keyword (kw: string) =
            attempt (pstring kw .>> identifierBoundary) .>> ws

        let pRawIdent =
            getOffset
            >>= fun start ->
                let finish = Lexer.identifierEnd text start

                if finish = start then
                    fail "expected identifier"
                else
                    pstring (text.Substring(start, finish - start))

        let pIdent: Parser<string * SourceSpan, unit> =
            attempt (
                pipe3 getOffset pRawIdent getOffset (fun s name e -> name, spanFromOffsets lineStarts s e)
                >>= fun (name, span) ->
                    if Lexer.isKeyword name then
                        fail $"unexpected keyword '{name}'"
                    else
                        preturn (name, span)
            )
            .>> ws

        let pVariableToken: Parser<VariableName * SourceSpan * int * int, unit> =
            withSpan (pchar '$' >>. pRawIdent |>> VariableName)

        let pStringContent (quote: char) : Parser<string, unit> =
            let pEscape =
                pchar '\\'
                >>. choice
                        [
                            pchar '"' >>% "\""
                            pchar '\'' >>% "'"
                            pchar '\\' >>% "\\"
                            pchar 'n' >>% "\n"
                            pchar 't' >>% "\t"
                        ]

            let pNormal =
                many1Satisfy (fun c -> c <> quote && c <> '\\' && c <> '\r' && c <> '\n')

            between (pchar quote) (pchar quote) (manyStrings (choice [ pEscape; pNormal ]))

        let pStringLiteral: Parser<string * SourceSpan * int * int, unit> =
            withSpan (choice [ pStringContent '"'; pStringContent '\'' ])

        let pNumberLiteral: Parser<PropertyValue * SourceSpan * int * int, unit> =
            let pDigits = many1Satisfy (fun c -> c >= '0' && c <= '9')

            let pDecimal =
                attempt (
                    pipe3 pDigits (pchar '.') pDigits (fun a _ b -> a + "." + b)
                    >>= fun raw ->
                        match Decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
                        | true, value -> preturn (DecimalValue value)
                        | false, _ -> fail $"decimal literal '{raw}' is out of range"
                )

            let pInteger =
                pDigits
                >>= fun raw ->
                    match Int64.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value -> preturn (IntegerValue value)
                    | false, _ -> fail $"integer literal '{raw}' is out of range"

            withSpan (choice [ pDecimal; pInteger ])

        let pLiteralExpr: Parser<Expression * int, unit> =
            choice
                [
                    pStringLiteral
                    |>> fun (s, span, _, finish) -> Literal(StringValue s, span), finish
                    pNumberLiteral |>> fun (v, span, _, finish) -> Literal(v, span), finish
                    withSpan (attempt (pstring "true" .>> identifierBoundary))
                    |>> fun (_, span, _, finish) -> Literal(BooleanValue true, span), finish
                    withSpan (attempt (pstring "false" .>> identifierBoundary))
                    |>> fun (_, span, _, finish) -> Literal(BooleanValue false, span), finish
                    withSpan (attempt (pstring "null" .>> identifierBoundary))
                    |>> fun (_, span, _, finish) -> Literal(NullValue, span), finish
                ]

        let pExpr, pExprRef = createParserForwardedToRef<Expression, unit>()

        let pPrimary: Parser<Expression * int, unit> =
            choice
                [
                    pLiteralExpr
                    pVariableToken |>> fun (name, span, _, finish) -> Variable(name, span), finish
                    (symbol "(" >>. pExpr) .>>. (pchar ')' >>. getOffset .>> ws)
                ]

        let pPostfix: Parser<Expression * int, unit> =
            let pPropAccess = symbol "." >>. pIdent

            pipe3 getOffset pPrimary (many pPropAccess) (fun startOffset target props ->
                (target, props)
                ||> List.fold (fun (current, _) (name, span) ->
                    let finish = lineStarts[span.End.Line - 1] + span.End.Column - 1
                    Property(current, PropertyName name, spanFromOffsets lineStarts startOffset finish), finish))

        let pCompOp =
            choice
                [
                    attempt (pstring "!=") .>> ws >>% BinaryOperator.NotEqual
                    attempt (pchar '=' .>> notFollowedBy (pchar '=')) .>> ws
                    >>% BinaryOperator.Equal
                ]

        let pComparison: Parser<Expression, unit> =
            pipe3 getOffset pPostfix (opt (pCompOp .>>. pPostfix)) (fun startOffset (left, _) rhsOpt ->
                match rhsOpt with
                | None -> left
                | Some(op, (right, endOffset)) ->
                    let span = spanFromOffsets lineStarts startOffset endOffset
                    Binary(op, left, right, span))

        pExprRef.Value <- pComparison

        let pRootElements: Parser<Source, unit> =
            pipe5
                getOffset
                (keyword "elements")
                (symbol "(")
                (pStringLiteral .>>. (pchar ')' >>. getOffset .>> ws))
                (preturn ())
                (fun startOffset _ _ ((elementType, _, _, _), endOffset) _ ->
                    RootElements(ElementType elementType, spanFromOffsets lineStarts startOffset endOffset))

        let pForClause: Parser<Clause, unit> =
            pipe5
                getOffset
                (keyword "for")
                pVariableToken
                (keyword "in" >>. pRootElements)
                (preturn ())
                (fun startOffset _ (varName, _, _, _) source _ ->
                    let sourceSpan =
                        match source with
                        | RootElements(_, s)
                        | Step(_, _, _, s) -> s

                    let endOffset = lineStarts.[sourceSpan.End.Line - 1] + sourceSpan.End.Column - 1
                    let span = spanFromOffsets lineStarts startOffset endOffset
                    ForClause(varName, source, span))

        let pWhereClause: Parser<Expression, unit> = keyword "where" >>. pExpr

        let pField: Parser<PropertyName * Expression, unit> =
            pipe3 pIdent (symbol ":") pExpr (fun (name, _) _ expr -> PropertyName name, expr)

        let pObjectProjection: Parser<(PropertyName * Expression) list * int, unit> =
            symbol "{"
            >>. pipe2 (sepEndBy1 pField (symbol ",")) (pchar '}' >>. getOffset .>> ws) (fun fields endOffset ->
                fields, endOffset)

        let pReturnClause: Parser<Projection * SourceSpan, unit> =
            pipe3 getOffset (keyword "return") pObjectProjection (fun startOffset _ (fields, endOffset) ->
                ObjectProjection fields, spanFromOffsets lineStarts startOffset endOffset)

        pipe4
            (ws >>. getOffset)
            pForClause
            (opt pWhereClause)
            (pReturnClause .>> eof)
            (fun queryStart forClause whereOpt ((projection, returnSpan)) ->
                let queryEnd = lineStarts.[returnSpan.End.Line - 1] + returnSpan.End.Column - 1

                {
                    Prolog = []
                    Clauses = [ forClause ]
                    Where = whereOpt
                    OrderBy = []
                    Return = projection, returnSpan
                    Limit = None
                    Offset = None
                    Span = spanFromOffsets lineStarts queryStart queryEnd
                })

    let private findErrorSpan (lineStarts: LineIndex) (tokens: Token list) (textLength: int) (errorOffset: int) =
        let matchingToken =
            tokens
            |> List.tryFind (fun token ->
                let tokStart = lineStarts.[token.Span.Start.Line - 1] + token.Span.Start.Column - 1
                tokStart = errorOffset && token.Kind <> TokenKind.Eof)

        match matchingToken with
        | Some token -> token.Span
        | None ->
            if errorOffset >= textLength then
                let eofPos = offsetToPosition lineStarts textLength

                {
                    Start = eofPos
                    End = eofPos
                    Length = 0
                }
            else
                spanFromOffsets lineStarts errorOffset (errorOffset + 1)

    let parse (input: string) : Result<QueryAst, Diagnostic list> =
        let text = input

        match Lexer.tokenize text with
        | Result.Error diagnostics -> Result.Error diagnostics
        | Result.Ok tokens ->
            let lineStarts = buildLineIndex text
            let parser = buildParser text lineStarts

            match runParserOnString parser () "query" text with
            | Success(ast, _, _) -> Result.Ok ast
            | Failure(message, error, _) ->
                let errorOffset = int error.Position.Index

                let isEof =
                    errorOffset >= text.Length
                    || tokens
                       |> List.tryFind (fun (t: Token) ->
                           let tokStart = lineStarts.[t.Span.Start.Line - 1] + t.Span.Start.Column - 1
                           tokStart >= errorOffset)
                       |> Option.exists (fun (t: Token) -> t.Kind = TokenKind.Eof)

                let code =
                    if isEof then
                        DiagnosticCodes.MQ201
                    else
                        DiagnosticCodes.MQ200

                let span = findErrorSpan lineStarts tokens text.Length errorOffset

                Result.Error
                    [
                        {
                            Code = code
                            Severity = DiagnosticSeverity.Error
                            Message = message
                            Span = Some span
                        }
                    ]
