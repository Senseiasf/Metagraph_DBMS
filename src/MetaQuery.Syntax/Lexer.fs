namespace MetaQuery.Syntax

open System
open System.Globalization
open System.Text
open MetaQuery.Core

[<RequireQualifiedAccess>]
module Lexer =
    let private keywords =
        Map.ofList
            [ "for", TokenKind.For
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
              "offset", TokenKind.Offset ]

    let internal isKeyword (value: string) = Map.containsKey value keywords

    let internal isIdentStart (c: char) = Char.IsLetter c || c = '_'

    let internal isIdentPart (c: char) = Char.IsLetterOrDigit c || c = '_'

    let private isAsciiDigit (c: char) = c >= '0' && c <= '9'

    let private diagnostic code message span =
        { Code = code
          Severity = DiagnosticSeverity.Error
          Message = message
          Span = Some span }

    let private makeSpan startPos endPos length =
        { Start = startPos
          End = endPos
          Length = length }

    let tokenize (input: string) : Result<Token list, Diagnostic list> =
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
                        Ok({ Kind = TokenKind.StringLiteral(sb.ToString()); Span = span }, endIdx, line, col + 1)
                    elif c = '\r' || c = '\n' then
                        let endPos = { Line = line; Column = col }
                        let span = makeSpan startPos endPos (idx - startIdx)
                        Error(diagnostic DiagnosticCodes.MQ100 "Unterminated string literal." span)
                    elif c = '\\' then
                        if idx + 1 >= len then
                            let endPos = { Line = line; Column = col + 1 }
                            let span = makeSpan startPos endPos (idx + 1 - startIdx)
                            Error(diagnostic DiagnosticCodes.MQ100 "Unterminated escape sequence in string literal." span)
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
                            | _ ->
                                let errStart = { Line = line; Column = col }
                                let errEnd = { Line = line; Column = col + 2 }
                                let span = makeSpan errStart errEnd 2
                                Error(diagnostic DiagnosticCodes.MQ100 $"Invalid escape sequence '\\{escaped}'." span)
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

            let rec consumeInvalidTail idx =
                if idx < len && (isIdentPart text.[idx] || text.[idx] = '.') then
                    consumeInvalidTail (idx + 1)
                else
                    idx

            let intEnd = consumeDigits startIdx

            if intEnd < len && text.[intEnd] = '.' then
                if intEnd + 1 < len && isAsciiDigit text.[intEnd + 1] then
                    let fracEnd = consumeDigits (intEnd + 1)

                    if fracEnd < len && (text.[fracEnd] = '.' || isIdentStart text.[fracEnd]) then
                        let badEnd = consumeInvalidTail fracEnd
                        let length = badEnd - startIdx
                        let span = makeSpan startPos { Line = startLine; Column = startCol + length } length
                        Error(diagnostic DiagnosticCodes.MQ103 "Invalid numeric literal." span)
                    else
                        let length = fracEnd - startIdx
                        let raw = text.Substring(startIdx, length)
                        let span = makeSpan startPos { Line = startLine; Column = startCol + length } length

                        match Decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
                        | true, value -> Ok({ Kind = TokenKind.DecimalLiteral value; Span = span }, fracEnd, startLine, startCol + length)
                        | false, _ -> Error(diagnostic DiagnosticCodes.MQ103 $"Decimal literal '{raw}' is out of range." span)
                else
                    let badEnd = consumeInvalidTail (intEnd + 1)
                    let length = badEnd - startIdx
                    let span = makeSpan startPos { Line = startLine; Column = startCol + length } length
                    Error(diagnostic DiagnosticCodes.MQ103 "Invalid numeric literal." span)
            elif intEnd < len && isIdentStart text.[intEnd] then
                let badEnd = consumeInvalidTail intEnd
                let length = badEnd - startIdx
                let span = makeSpan startPos { Line = startLine; Column = startCol + length } length
                Error(diagnostic DiagnosticCodes.MQ103 "Invalid numeric literal." span)
            else
                let length = intEnd - startIdx
                let raw = text.Substring(startIdx, length)
                let span = makeSpan startPos { Line = startLine; Column = startCol + length } length

                match Int64.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Ok({ Kind = TokenKind.IntLiteral value; Span = span }, intEnd, startLine, startCol + length)
                | false, _ -> Error(diagnostic DiagnosticCodes.MQ103 $"Integer literal '{raw}' is out of range." span)

        let readIdent (startIdx: int) =
            let rec loop idx =
                if idx < len && isIdentPart text.[idx] then
                    loop (idx + 1)
                else
                    idx

            loop startIdx

        let rec scan idx line col acc =
            if idx >= len then
                let pos = { Line = line; Column = col }
                let eofToken = { Kind = TokenKind.Eof; Span = makeSpan pos pos 0 }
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
                    if idx + 1 < len && isIdentStart text.[idx + 1] then
                        let endIdx = readIdent (idx + 1)
                        let length = endIdx - idx
                        let name = text.Substring(idx + 1, length - 1)
                        let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + length } length
                        scan endIdx line (col + length) ({ Kind = TokenKind.VariableRef name; Span = span } :: acc)
                    else
                        let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + 1 } 1
                        Error [ diagnostic DiagnosticCodes.MQ101 "Invalid variable name after '$'." span ]
                elif isIdentStart c then
                    let endIdx = readIdent idx
                    let length = endIdx - idx
                    let raw = text.Substring(idx, length)
                    let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + length } length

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
                        let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + 2 } 2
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
                            | _ -> None

                        match oneCharKind with
                        | Some kind ->
                            let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + 1 } 1
                            scan (idx + 1) line (col + 1) ({ Kind = kind; Span = span } :: acc)
                        | None ->
                            let span = makeSpan { Line = line; Column = col } { Line = line; Column = col + 1 } 1
                            Error [ diagnostic DiagnosticCodes.MQ101 $"Unexpected character '{c}'." span ]

        scan 0 1 1 []
