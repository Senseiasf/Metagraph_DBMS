namespace MetaQuery.Syntax

open System
open System.Globalization
open System.Text
open MetaQuery.Core

[<RequireQualifiedAccess>]
module Lexer =
    let private keywords =
        Map.ofList
            [
                "for", TokenKind.For
                "let", TokenKind.Let
                "in", TokenKind.In
                "where", TokenKind.Where
                "order", TokenKind.Order
                "by", TokenKind.By
                "return", TokenKind.Return
                "elements", TokenKind.Elements
                "neighbors", TokenKind.Neighbors
                "children", TokenKind.Children
                "descendants", TokenKind.Descendants
                "out", TokenKind.Out
                "any", TokenKind.Any
                "declare", TokenKind.Declare
                "variable", TokenKind.Variable
                "external", TokenKind.External
                "ascending", TokenKind.Ascending
                "descending", TokenKind.Descending
                "true", TokenKind.True
                "false", TokenKind.False
                "null", TokenKind.Null
                "div", TokenKind.Div
                "mod", TokenKind.Mod
                "and", TokenKind.And
                "or", TokenKind.Or
                "not", TokenKind.Not
                "limit", TokenKind.Limit
                "offset", TokenKind.Offset
            ]

    let internal isKeyword (value: string) = Map.containsKey value keywords

    let private identifierLength accepts (text: string) index =
        if index >= text.Length then
            0
        else
            match Rune.TryGetRuneAt(text, index) with
            | true, rune when rune.Value = int '_' || accepts rune -> rune.Utf16SequenceLength
            | _ -> 0

    let internal identifierPartLength = identifierLength Rune.IsLetterOrDigit

    let internal identifierEnd text start =
        let rec advance index =
            match identifierPartLength text index with
            | 0 -> index
            | length -> advance (index + length)

        match identifierLength Rune.IsLetter text start with
        | 0 -> start
        | length -> advance (start + length)

    let private diagnosticCharacter (text: string) index =
        match Rune.TryGetRuneAt(text, index) with
        | true, rune -> rune.ToString()
        | false, _ -> Rune.ReplacementChar.ToString()

    let private isAsciiDigit (c: char) = c >= '0' && c <= '9'

    let private diagnostic code message span =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = Some span
        }

    let private makeSpan startPos endPos length =
        {
            Start = startPos
            End = endPos
            Length = length
        }

    let private scanTokens forParser (input: string) : Result<Token list, Diagnostic list> =
        let text = input
        let len = text.Length

        let rec advanceChar (idx: int) (line: int) (col: int) =
            let c = text.[idx]

            if c = '\r' then
                if idx + 1 < len && text.[idx + 1] = '\n' then
                    idx + 2, line + 1, 1
                else
                    idx + 1, line + 1, 1
            elif c = '\n' then
                idx + 1, line + 1, 1
            else
                idx + 1, line, col + 1

        let skipComment (startIdx: int) (startLine: int) (startCol: int) =
            let startPos = { Line = startLine; Column = startCol }

            let rec loop idx line col depth =
                if depth = 0 then
                    Ok(idx, line, col)
                elif idx >= len then
                    let endPos = { Line = line; Column = col }
                    let span = makeSpan startPos endPos (idx - startIdx)
                    Error(diagnostic DiagnosticCodes.MQ102 "Unterminated comment." span)
                elif text.[idx] = '(' && idx + 1 < len && text.[idx + 1] = ':' then
                    loop (idx + 2) line (col + 2) (depth + 1)
                elif text.[idx] = ':' && idx + 1 < len && text.[idx + 1] = ')' then
                    loop (idx + 2) line (col + 2) (depth - 1)
                else
                    let nextIdx, nextLine, nextCol = advanceChar idx line col
                    loop nextIdx nextLine nextCol depth

            loop (startIdx + 2) startLine (startCol + 2) 1

        let readString (startIdx: int) (startLine: int) (startCol: int) =
            let quote = text.[startIdx]
            let startPos = { Line = startLine; Column = startCol }
            let sb = StringBuilder()

            let rec loop idx line col =
                if idx >= len then
                    let endPos = { Line = line; Column = col }
                    let span = makeSpan startPos endPos (idx - startIdx)
                    Error(diagnostic DiagnosticCodes.MQ100 "Unterminated string literal." span)
                else
                    let c = text.[idx]

                    if c = quote then
                        let endIdx = idx + 1
                        let endPos = { Line = line; Column = col + 1 }
                        let span = makeSpan startPos endPos (endIdx - startIdx)

                        Ok(
                            {
                                Kind = TokenKind.StringLiteral(sb.ToString())
                                Span = span
                            },
                            endIdx,
                            line,
                            col + 1
                        )
                    elif c = '\r' || c = '\n' then
                        let endPos = { Line = line; Column = col }
                        let span = makeSpan startPos endPos (idx - startIdx)
                        Error(diagnostic DiagnosticCodes.MQ100 "Unterminated string literal." span)
                    elif c = '\\' then
                        if idx + 1 >= len then
                            let endPos = { Line = line; Column = col + 1 }
                            let span = makeSpan startPos endPos (idx + 1 - startIdx)

                            Error(
                                diagnostic DiagnosticCodes.MQ100 "Unterminated escape sequence in string literal." span
                            )
                        else
                            let escaped = text.[idx + 1]

                            match escaped with
                            | '"' ->
                                sb.Append('"') |> ignore
                                loop (idx + 2) line (col + 2)
                            | '\'' ->
                                sb.Append('\'') |> ignore
                                loop (idx + 2) line (col + 2)
                            | '\\' ->
                                sb.Append('\\') |> ignore
                                loop (idx + 2) line (col + 2)
                            | 'n' ->
                                sb.Append('\n') |> ignore
                                loop (idx + 2) line (col + 2)
                            | 't' ->
                                sb.Append('\t') |> ignore
                                loop (idx + 2) line (col + 2)
                            | '\r'
                            | '\n' ->
                                let errStart = { Line = line; Column = col }
                                let endIndex, endLine, endColumn = advanceChar (idx + 1) line (col + 1)
                                let span = makeSpan errStart { Line = endLine; Column = endColumn } (endIndex - idx)
                                Error(diagnostic DiagnosticCodes.MQ100 "Unterminated string literal." span)
                            | _ ->
                                let character = diagnosticCharacter text (idx + 1)
                                let length = 1 + character.Length
                                let errStart = { Line = line; Column = col }
                                let errEnd = { Line = line; Column = col + length }
                                let span = makeSpan errStart errEnd length
                                Error(diagnostic DiagnosticCodes.MQ100 $"Invalid escape sequence '\\{character}'." span)
                    else
                        sb.Append(c) |> ignore
                        loop (idx + 1) line (col + 1)

            loop (startIdx + 1) startLine (startCol + 1)

        let readNumber (startIdx: int) (startLine: int) (startCol: int) =
            let startPos = { Line = startLine; Column = startCol }

            let rec consumeDigits idx =
                if idx < len && isAsciiDigit text.[idx] then
                    consumeDigits (idx + 1)
                else
                    idx

            let rec consumeInvalidTail index =
                if index < len && text[index] = '.' then
                    consumeInvalidTail (index + 1)
                else
                    match identifierPartLength text index with
                    | 0 -> index
                    | length -> consumeInvalidTail (index + length)

            let intEnd = consumeDigits startIdx
            let isDot index = index < len && text[index] = '.'
            let isDecimal = isDot intEnd && intEnd + 1 < len && isAsciiDigit text[intEnd + 1]
            let numberEnd = if isDecimal then consumeDigits (intEnd + 1) else intEnd

            let spanAt endIndex =
                let length = endIndex - startIdx

                makeSpan
                    startPos
                    {
                        Line = startLine
                        Column = startCol + length
                    }
                    length

            let rec startsProperty index line column =
                if index >= len then
                    false
                elif Char.IsWhiteSpace(text[index]) then
                    let next, nextLine, nextColumn = advanceChar index line column
                    startsProperty next nextLine nextColumn
                elif text[index] = '(' && index + 1 < len && text[index + 1] = ':' then
                    match skipComment index line column with
                    | Ok(next, nextLine, nextColumn) -> startsProperty next nextLine nextColumn
                    | Error _ -> true // Leave the malformed comment for the main scanner to diagnose.
                else
                    identifierLength Rune.IsLetter text index > 0

            let malformed =
                identifierPartLength text numberEnd > 0
                || (isDot numberEnd
                    && not (startsProperty (numberEnd + 1) startLine (startCol + numberEnd - startIdx + 1)))

            if malformed then
                let span = spanAt (consumeInvalidTail numberEnd)
                Error(diagnostic DiagnosticCodes.MQ103 "Invalid numeric literal." span)
            else
                let span = spanAt numberEnd
                let raw = text.Substring(startIdx, span.Length)

                let parsed =
                    if isDecimal then
                        match Decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
                        | true, value -> Ok(TokenKind.DecimalLiteral value)
                        | false, _ when forParser -> Ok(TokenKind.OutOfRangeNumber raw)
                        | _ -> Error $"Decimal literal '{raw}' is out of range."
                    else
                        match Int64.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value -> Ok(TokenKind.IntLiteral value)
                        | false, _ when forParser -> Ok(TokenKind.OutOfRangeNumber raw)
                        | _ -> Error $"Integer literal '{raw}' is out of range."

                match parsed with
                | Ok kind -> Ok({ Kind = kind; Span = span }, numberEnd, startLine, span.End.Column)
                | Error message -> Error(diagnostic DiagnosticCodes.MQ103 message span)

        let rec scan idx line col acc =
            if idx >= len then
                let pos = { Line = line; Column = col }

                let eofToken =
                    {
                        Kind = TokenKind.Eof
                        Span = makeSpan pos pos 0
                    }

                Ok(List.rev (eofToken :: acc))
            else
                let c = text.[idx]

                if Char.IsWhiteSpace c then
                    let nextIdx, nextLine, nextCol = advanceChar idx line col
                    scan nextIdx nextLine nextCol acc
                elif c = '(' && idx + 1 < len && text.[idx + 1] = ':' then
                    match skipComment idx line col with
                    | Ok(nextIdx, nextLine, nextCol) -> scan nextIdx nextLine nextCol acc
                    | Error err -> Error [ err ]
                elif c = '"' || c = '\'' then
                    match readString idx line col with
                    | Ok(token, nextIdx, nextLine, nextCol) -> scan nextIdx nextLine nextCol (token :: acc)
                    | Error err -> Error [ err ]
                elif isAsciiDigit c then
                    match readNumber idx line col with
                    | Ok(token, nextIdx, nextLine, nextCol) -> scan nextIdx nextLine nextCol (token :: acc)
                    | Error err -> Error [ err ]
                elif c = '$' then
                    let endIdx = identifierEnd text (idx + 1)

                    if endIdx > idx + 1 then
                        let length = endIdx - idx
                        let name = text.Substring(idx + 1, length - 1)

                        let span =
                            makeSpan { Line = line; Column = col } { Line = line; Column = col + length } length

                        if isKeyword name then
                            Error
                                [
                                    diagnostic DiagnosticCodes.MQ101 $"Keyword '{name}' cannot be a variable name." span
                                ]
                        else
                            scan
                                endIdx
                                line
                                (col + length)
                                ({
                                    Kind = TokenKind.VariableRef name
                                    Span = span
                                 }
                                 :: acc)
                    else
                        let span =
                            makeSpan { Line = line; Column = col } { Line = line; Column = col + 1 } 1

                        Error [ diagnostic DiagnosticCodes.MQ101 "Invalid variable name after '$'." span ]
                elif identifierLength Rune.IsLetter text idx > 0 then
                    let endIdx = identifierEnd text idx
                    let length = endIdx - idx
                    let raw = text.Substring(idx, length)

                    let span =
                        makeSpan { Line = line; Column = col } { Line = line; Column = col + length } length

                    let kind =
                        match Map.tryFind raw keywords with
                        | Some kw -> kw
                        | None -> TokenKind.Identifier raw

                    scan endIdx line (col + length) ({ Kind = kind; Span = span } :: acc)
                else
                    let twoCharKind =
                        if idx + 1 < len then
                            match c, text.[idx + 1] with
                            | ':', '=' -> Some TokenKind.Assign
                            | '!', '=' -> Some TokenKind.NotEqual
                            | '<', '=' -> Some TokenKind.LessOrEqual
                            | '>', '=' -> Some TokenKind.GreaterOrEqual
                            | _ -> None
                        else
                            None

                    match twoCharKind with
                    | Some kind ->
                        let span =
                            makeSpan { Line = line; Column = col } { Line = line; Column = col + 2 } 2

                        scan (idx + 2) line (col + 2) ({ Kind = kind; Span = span } :: acc)
                    | None ->
                        let oneCharKind =
                            match c with
                            | '=' -> Some TokenKind.Equal
                            | '<' -> Some TokenKind.Less
                            | '>' -> Some TokenKind.Greater
                            | '+' -> Some TokenKind.Plus
                            | '-' -> Some TokenKind.Minus
                            | '*' -> Some TokenKind.Star
                            | '(' -> Some TokenKind.LParen
                            | ')' -> Some TokenKind.RParen
                            | '{' -> Some TokenKind.LBrace
                            | '}' -> Some TokenKind.RBrace
                            | ',' -> Some TokenKind.Comma
                            | ';' -> Some TokenKind.Semicolon
                            | ':' -> Some TokenKind.Colon
                            | '.' -> Some TokenKind.Dot
                            | '@' when
                                forParser
                                && (identifierEnd text (idx + 1) > idx + 1 || (idx + 1 < len && text[idx + 1] = '*'))
                                ->
                                Some(TokenKind.UnsupportedSymbol c)
                            | '/'
                            | '['
                            | ']'
                            | '?'
                            | '|' when forParser -> Some(TokenKind.UnsupportedSymbol c)
                            | _ -> None

                        match oneCharKind with
                        | Some kind ->
                            let span =
                                makeSpan { Line = line; Column = col } { Line = line; Column = col + 1 } 1

                            scan (idx + 1) line (col + 1) ({ Kind = kind; Span = span } :: acc)
                        | None ->
                            let character = diagnosticCharacter text idx
                            let length = character.Length

                            let span =
                                makeSpan { Line = line; Column = col } { Line = line; Column = col + length } length

                            Error [ diagnostic DiagnosticCodes.MQ101 $"Unexpected character '{character}'." span ]

        scan 0 1 1 []

    let tokenize input = scanTokens false input

    let internal tokenizeForParser input = scanTokens true input
