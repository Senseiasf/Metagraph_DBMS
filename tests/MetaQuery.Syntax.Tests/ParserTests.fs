namespace MetaQuery.Syntax.Tests

open FluentAssertions
open MetaQuery.Core
open MetaQuery.Syntax
open Xunit

module ParserTests =
    let private expectAst input =
        match Parser.parse input with
        | Ok ast -> ast
        | Error diagnostics -> failwithf "Expected AST, got diagnostics: %A" diagnostics

    let private expectSingleError input =
        match Parser.parse input with
        | Ok ast -> failwithf "Expected parse error, got AST: %A" ast
        | Error [ diagnostic ] -> diagnostic
        | Error diagnostics -> failwithf "Expected single diagnostic, got: %A" diagnostics

    [<Fact>]
    let ``Parses students-course query into expected QueryAst`` () =
        let query =
            "for $s in elements(\"Student\")\n"
            + "where $s.Course = 2\n"
            + "return { id: $s.Id, name: $s.Name }"

        let ast = expectAst query

        Assert.Empty(ast.Prolog)
        Assert.Empty(ast.OrderBy)
        ast.Limit.Should().Be(None) |> ignore
        ast.Offset.Should().Be(None) |> ignore

        match ast.Clauses with
        | [ ForClause(VariableName "s", RootElements(ElementType "Student", sourceSpan), clauseSpan) ] ->
            clauseSpan.Start.Should().Be({ Line = 1; Column = 1 }) |> ignore
            clauseSpan.End.Should().Be({ Line = 1; Column = 30 }) |> ignore
            sourceSpan.Start.Should().Be({ Line = 1; Column = 11 }) |> ignore
            sourceSpan.End.Should().Be({ Line = 1; Column = 30 }) |> ignore
        | other -> failwithf "Unexpected clauses: %A" other

        match ast.Where with
        | Some(Binary(BinaryOperator.Equal,
                      Property(Variable(VariableName "s", varSpan), PropertyName "Course", propSpan),
                      Literal(IntegerValue 2L, litSpan),
                      _)) ->
            varSpan
                .Should()
                .Be(
                    {
                        Start = { Line = 2; Column = 7 }
                        End = { Line = 2; Column = 9 }
                        Length = 2
                    }
                )
            |> ignore

            propSpan
                .Should()
                .Be(
                    {
                        Start = { Line = 2; Column = 7 }
                        End = { Line = 2; Column = 16 }
                        Length = 9
                    }
                )
            |> ignore

            litSpan
                .Should()
                .Be(
                    {
                        Start = { Line = 2; Column = 19 }
                        End = { Line = 2; Column = 20 }
                        Length = 1
                    }
                )
            |> ignore
        | other -> failwithf "Unexpected where clause: %A" other

        match fst ast.Return with
        | ObjectProjection [ PropertyName "id", Property(Variable(VariableName "s", _), PropertyName "Id", _)
                             PropertyName "name", Property(Variable(VariableName "s", _), PropertyName "Name", _) ] ->
            ()
        | other -> failwithf "Unexpected return projection: %A" other

    [<Fact>]
    let ``Produces exact 2:7-2:9 span for variable in unknown-variable query`` () =
        let query =
            "for $s in elements(\"Student\")\n"
            + "where $c.Course = 2\n"
            + "return { id: $s.Id, name: $s.Name }"

        let ast = expectAst query

        match ast.Where with
        | Some(Binary(BinaryOperator.Equal,
                      Property(Variable(VariableName "c", varSpan), PropertyName "Course", _),
                      Literal(IntegerValue 2L, _),
                      _)) ->
            varSpan
                .Should()
                .Be(
                    {
                        Start = { Line = 2; Column = 7 }
                        End = { Line = 2; Column = 9 }
                        Length = 2
                    }
                )
            |> ignore
        | other -> failwithf "Unexpected where clause: %A" other

    [<Fact>]
    let ``Parses query without where, with comments, single quotes, and trailing comma`` () =
        let query =
            "(: leading (: nested :) comment :)\n"
            + "for $s in elements('Student')\n"
            + "return { id: $s.Id, ok: true, rating: 4.5, empty: null, }"

        let ast = expectAst query

        ast.Where.Should().Be(None) |> ignore

        match fst ast.Return with
        | ObjectProjection [ PropertyName "id", Property(Variable(VariableName "s", _), PropertyName "Id", _)
                             PropertyName "ok", Literal(BooleanValue true, _)
                             PropertyName "rating", Literal(DecimalValue 4.5m, _)
                             PropertyName "empty", Literal(NullValue, _) ] -> ()
        | other -> failwithf "Unexpected return projection: %A" other

    [<Fact>]
    let ``Parses not-equal comparison and parenthesized expressions`` () =
        let query =
            "for $s in elements(\"Student\")\n"
            + "where ($s.Name != \"Петров\")\n"
            + "return { name: $s.Name }"

        let ast = expectAst query

        match ast.Where with
        | Some(Binary(BinaryOperator.NotEqual,
                      Property(Variable(VariableName "s", _), PropertyName "Name", _),
                      Literal(StringValue "Петров", _),
                      _)) -> ()
        | other -> failwithf "Unexpected where clause: %A" other

    [<Fact>]
    let ``Parses supplementary Unicode names in bindings and fields`` () =
        let ast = expectAst "for $𐐀2 in elements('Student') return { 𐐀: $𐐀2.Id }"

        match ast.Clauses, fst ast.Return with
        | [ ForClause(VariableName "𐐀2", _, _) ],
          ObjectProjection [ PropertyName "𐐀", Property(Variable(VariableName "𐐀2", _), PropertyName "Id", _) ] -> ()
        | _ -> failwithf "Unexpected AST: %A" ast

    [<Fact>]
    let ``Composite span includes parentheses and CRLF`` () =
        let ast =
            expectAst "for $s in elements('Student')\r\nwhere ($s\r\n).Id = ('s-1')\r\nreturn { id: $s.Id }"

        match ast.Where with
        | Some(Binary(_, Property(Variable(_, variableSpan), _, propertySpan), _, comparisonSpan)) ->
            Assert.Equal(
                {
                    Start = { Line = 2; Column = 8 }
                    End = { Line = 2; Column = 10 }
                    Length = 2
                },
                variableSpan
            )

            Assert.Equal(
                {
                    Start = { Line = 2; Column = 7 }
                    End = { Line = 3; Column = 5 }
                    Length = 9
                },
                propertySpan
            )

            Assert.Equal(
                {
                    Start = { Line = 2; Column = 7 }
                    End = { Line = 3; Column = 15 }
                    Length = 19
                },
                comparisonSpan
            )
        | other -> failwithf "Unexpected filter: %A" other

    [<Fact>]
    let ``Rejects trailing tokens after return with MQ200 and exact token span`` () =
        let query = "for $s in elements(\"Student\")\n" + "return { id: $s.Id } extra"

        let diagnostic = expectSingleError query

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ200) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 2; Column = 22 }
                        End = { Line = 2; Column = 27 }
                        Length = 5
                    }
            )
        |> ignore

    [<Fact>]
    let ``Rejects empty object projection with MQ200`` () =
        let query = "for $s in elements(\"Student\") return {}"
        let diagnostic = expectSingleError query

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ200) |> ignore

    [<Fact>]
    let ``Rejects chained non-associative comparison with MQ200`` () =
        let query =
            "for $s in elements(\"Student\")\n"
            + "where $s.Course = 2 = 3\n"
            + "return { id: $s.Id }"

        let diagnostic = expectSingleError query

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ200) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 2; Column = 21 }
                        End = { Line = 2; Column = 22 }
                        Length = 1
                    }
            )
        |> ignore

    [<Theory>]
    [<InlineData("")>]
    [<InlineData("   (: only comment :)  ")>]
    [<InlineData("for $s in elements(\"Student\") where $s.Course =")>]
    let ``Rejects empty or truncated query with MQ201`` (query: string) =
        let diagnostic = expectSingleError query

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ201) |> ignore

    [<Fact>]
    let ``Propagates lexical errors through Parser.parse`` () =
        let diagnostic =
            expectSingleError "for $s in elements(\"Student\") where $s.Course = @ return { id: $s.Id }"

        diagnostic.Code.Should().Be(DiagnosticCodes.MQ101) |> ignore

        diagnostic.Span
            .Should()
            .Be(
                Some
                    {
                        Start = { Line = 1; Column = 49 }
                        End = { Line = 1; Column = 50 }
                        Length = 1
                    }
            )
        |> ignore
