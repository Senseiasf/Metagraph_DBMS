namespace MetaQuery.Syntax.Tests

open FluentAssertions
open MetaQuery.Core
open MetaQuery.Syntax
open Xunit

module LexerTests =
    let private expectTokens input =
        match Lexer.tokenize input with
        | Ok tokens -> tokens
        | Error diagnostics -> failwithf "Expected tokens, got diagnostics: %A" diagnostics

    let private expectSingleError input =
        match Lexer.tokenize input with
        | Ok tokens -> failwithf "Expected lexical error, got tokens: %A" tokens
        | Error [ diagnostic ] -> diagnostic
        | Error diagnostics -> failwithf "Expected single diagnostic, got: %A" diagnostics

    [<Fact>]
    let ``Tokenizes all lowercase keywords and treats capitalized forms as identifiers`` () =
        let query =
            "for let in where order by return elements neighbors children descendants out any "
            + "declare variable external ascending descending true false null div mod and or not limit offset "
            + "For RETURN True"

        let kinds = expectTokens query |> List.map (fun t -> t.Kind)

        let expected =
            [
                TokenKind.For
                TokenKind.Let
                TokenKind.In
                TokenKind.Where
                TokenKind.Order
                TokenKind.By
                TokenKind.Return
                TokenKind.Elements
                TokenKind.Neighbors
                TokenKind.Children
                TokenKind.Descendants
                TokenKind.Out
                TokenKind.Any
                TokenKind.Declare
                TokenKind.Variable
                TokenKind.External
                TokenKind.Ascending
                TokenKind.Descending
                TokenKind.True
                TokenKind.False
                TokenKind.Null
                TokenKind.Div
                TokenKind.Mod
                TokenKind.And
                TokenKind.Or
                TokenKind.Not
                TokenKind.Limit
                TokenKind.Offset
                TokenKind.Identifier "For"
                TokenKind.Identifier "RETURN"
                TokenKind.Identifier "True"
                TokenKind.Eof
            ]

        Assert.Equal<TokenKind list>(expected, kinds)

    [<Fact>]
    let ``Tokenizes variables, Unicode identifiers, numbers, operators, and delimiters`` () =
        let query =
            "$студент _Имя1 := 42 + 4.5 - 1 * 2 != 0 <= 10 >= 5 < 6 > 3 ( ) { } , ; : ."

        let tokens = expectTokens query
        let kinds = tokens |> List.map (fun t -> t.Kind)

        let expected =
            [
                TokenKind.VariableRef "студент"
                TokenKind.Identifier "_Имя1"
                TokenKind.Assign
                TokenKind.IntLiteral 42L
                TokenKind.Plus
                TokenKind.DecimalLiteral 4.5m
                TokenKind.Minus
                TokenKind.IntLiteral 1L
                TokenKind.Star
                TokenKind.IntLiteral 2L
                TokenKind.NotEqual
                TokenKind.IntLiteral 0L
                TokenKind.LessOrEqual
                TokenKind.IntLiteral 10L
                TokenKind.GreaterOrEqual
                TokenKind.IntLiteral 5L
                TokenKind.Less
                TokenKind.IntLiteral 6L
                TokenKind.Greater
                TokenKind.IntLiteral 3L
                TokenKind.LParen
                TokenKind.RParen
                TokenKind.LBrace
                TokenKind.RBrace
                TokenKind.Comma
                TokenKind.Semicolon
                TokenKind.Colon
                TokenKind.Dot
                TokenKind.Eof
            ]

        Assert.Equal<TokenKind list>(expected, kinds)

        tokens.[0].Span.Start.Should().Be({ Line = 1; Column = 1 }) |> ignore
        tokens.[0].Span.End.Should().Be({ Line = 1; Column = 9 }) |> ignore
        tokens.[0].Span.Length.Should().Be(8) |> ignore

    [<Fact>]
    let ``Tokenizes double-quoted and single-quoted strings with escapes`` () =
        let query = "\"a\\\"b\\n\\t\\\\\" 'c\\'d\\n\\t\\\\'"
        let kinds = expectTokens query |> List.map (fun t -> t.Kind)

        let expected =
            [
                TokenKind.StringLiteral "a\"b\n\t\\"
                TokenKind.StringLiteral "c'd\n\t\\"
                TokenKind.Eof
            ]

        Assert.Equal<TokenKind list>(expected, kinds)

    [<Fact>]
    let ``Skips nested comments and preserves UTF-16 line and column coordinates`` () =
        let query = "for (: outer (: inner :)\nstill comment :) $s"
        let tokens = expectTokens query

        tokens.[0].Kind.Should().Be(TokenKind.For) |> ignore
        tokens.[0].Span.Start.Should().Be({ Line = 1; Column = 1 }) |> ignore
        tokens.[1].Kind.Should().Be(TokenKind.VariableRef "s") |> ignore
        tokens.[1].Span.Start.Should().Be({ Line = 2; Column = 18 }) |> ignore
        tokens.[1].Span.End.Should().Be({ Line = 2; Column = 20 }) |> ignore
        tokens.[1].Span.Length.Should().Be(2) |> ignore

    [<Fact>]
    let ``Returns MQ100 with position for unterminated string literal`` () =
        let diagnostic = expectSingleError "for $s in elements(\"Student)"

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ100) |> ignore
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 1; Column = 20 }
                        End = { Line = 1; Column = 29 }
                        Length = 9
                    }
            )
        |> ignore

    [<Fact>]
    let ``Returns MQ100 for invalid escape sequence inside string`` () =
        let diagnostic = expectSingleError "'hello\\xworld'"

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ100) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 1; Column = 7 }
                        End = { Line = 1; Column = 9 }
                        Length = 2
                    }
            )
        |> ignore

    [<Fact>]
    let ``Returns MQ101 with exact position for unexpected character or bare dollar`` () =
        let diagAt = expectSingleError "for $s\n@invalid"
        diagAt.Code.Should().Be(DiagnosticCodes.MQ101) |> ignore

        diagAt.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 2; Column = 1 }
                        End = { Line = 2; Column = 2 }
                        Length = 1
                    }
            )
        |> ignore

        let diagDollar = expectSingleError "for $ in elements(\"Student\")"
        diagDollar.Code.Should().Be(DiagnosticCodes.MQ101) |> ignore

        diagDollar.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 1; Column = 5 }
                        End = { Line = 1; Column = 6 }
                        Length = 1
                    }
            )
        |> ignore

    [<Theory>]
    [<InlineData("(:𐐀:) 😀", "MQ101", 8, 10)>]
    [<InlineData("'a\\😀'", "MQ100", 3, 6)>]
    let ``Reports the entire supplementary character in lexical errors`` (input, code, first, last) =
        let diagnostic = expectSingleError ("\r\n" + input)

        Assert.Equal(DiagnosticCode code, diagnostic.Code)

        Assert.Equal(
            Some
                {
                    Start = { Line = 2; Column = first }
                    End = { Line = 2; Column = last }
                    Length = last - first
                },
            diagnostic.Span
        )

    [<Fact>]
    let ``Tokenizes supplementary Unicode letters with UTF-16 spans`` () =
        let tokens = expectTokens "$𐐀2 𐐀"

        match tokens with
        | variable :: name :: _ ->
            Assert.Equal(TokenKind.VariableRef "𐐀2", variable.Kind)
            Assert.Equal(TokenKind.Identifier "𐐀", name.Kind)

            Assert.Equal(
                {
                    Start = { Line = 1; Column = 1 }
                    End = { Line = 1; Column = 5 }
                    Length = 4
                },
                variable.Span
            )
        | _ -> failwith "Expected a variable and an identifier."

    [<Fact>]
    let ``Rejects a reserved variable name at the whole token`` () =
        let diagnostic = expectSingleError "$return"
        Assert.Equal(DiagnosticCodes.MQ101, diagnostic.Code)

        Assert.Equal(
            Some
                {
                    Start = { Line = 1; Column = 1 }
                    End = { Line = 1; Column = 8 }
                    Length = 7
                },
            diagnostic.Span
        )

    [<Fact>]
    let ``Keeps the property dot separate from numeric literals`` () =
        let kinds = expectTokens "1.Id 1.5. (: comment :) Id" |> List.map _.Kind

        Assert.Equal<TokenKind list>(
            [
                TokenKind.IntLiteral 1L
                TokenKind.Dot
                TokenKind.Identifier "Id"
                TokenKind.DecimalLiteral 1.5m
                TokenKind.Dot
                TokenKind.Identifier "Id"
                TokenKind.Eof
            ],
            kinds
        )

    [<Fact>]
    let ``Escape across CRLF has a valid half-open range`` () =
        let diagnostic = expectSingleError ("'a" + "\\" + "\r\n" + "'")
        Assert.Equal(DiagnosticCodes.MQ100, diagnostic.Code)

        Assert.Equal(
            Some
                {
                    Start = { Line = 1; Column = 3 }
                    End = { Line = 2; Column = 1 }
                    Length = 3
                },
            diagnostic.Span
        )

    [<Fact>]
    let ``Returns MQ102 for unterminated nested comment`` () =
        let diagnostic = expectSingleError "for (: outer (: inner :) $s"

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ102) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 1; Column = 5 }
                        End = { Line = 1; Column = 28 }
                        Length = 23
                    }
            )
        |> ignore

    [<Theory>]
    [<InlineData("99999999999999999999999999", 1, 1, 26)>]
    [<InlineData("12.", 1, 1, 3)>]
    [<InlineData("12.3.4", 1, 1, 6)>]
    [<InlineData("12abc", 1, 1, 5)>]
    [<InlineData("12٤", 1, 1, 3)>]
    [<InlineData("1.2𐒠", 1, 1, 5)>]
    let ``Returns MQ103 for invalid or overflowing numeric literals``
        (input: string, line: int, col: int, length: int)
        =
        let diagnostic = expectSingleError input

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ103) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = line; Column = col }
                        End = { Line = line; Column = col + length }
                        Length = length
                    }
            )
        |> ignore
