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

    let private assertRange line startColumn endColumn (span: SourceSpan) =
        Assert.Equal(
            {
                Start = { Line = line; Column = startColumn }
                End = { Line = line; Column = endColumn }
                Length = endColumn - startColumn
            },
            span
        )

    [<Theory>]
    [<InlineData("", "MQ201", 19, 19)>]
    [<InlineData(" return 1", "MQ200", 20, 26)>]
    let ``Syntax errors in a source call name the missing opening parenthesis`` (suffix, code, first, last) =
        let diagnostic = expectSingleError ("for $s in elements" + suffix)

        Assert.Equal(DiagnosticCode code, diagnostic.Code)
        Assert.EndsWith("Expected '('.", diagnostic.Message)
        assertRange 1 first last (Option.get diagnostic.Span)

    [<Theory>]
    [<InlineData("for $s in elements('Student')/item return 1", 1, 30)>]
    [<InlineData("for $s in elements('Student')\r\nfor $x in children($s)[1] return 1", 2, 23)>]
    let ``Rejects XPath after a source call at the first path token`` (query, line, column) =
        let diagnostic = expectSingleError query

        Assert.Equal(DiagnosticCodes.MQ202, diagnostic.Code)
        assertRange line column (column + 1) (Option.get diagnostic.Span)

    [<Fact>]
    let ``Parses a full query with declarations clauses and pagination`` () =
        let query =
            "  (: leading comment :)\r\n"
            + "declare variable $course external;\r\n"
            + "declare variable $minimum external;\r\n"
            + "for $d in elements('Department')\r\n"
            + "let $floor := $minimum + 1\r\n"
            + "for $s in descendants($d, 'Student')\r\n"
            + "where $s.Course = $course\r\n"
            + "order by $s.Rating descending, $s.Name ascending, $s.Id\r\n"
            + "return { name: $s.Name, extra: { score: $s.Rating, }, }\r\n"
            + "limit 5 offset 2 (: trailing comment :)"

        let ast = expectAst query

        match ast.Prolog with
        | [ VariableName "course", first; VariableName "minimum", second ] ->
            assertRange 2 1 35 first
            assertRange 3 1 36 second
        | other -> failwithf "Unexpected prolog: %A" other

        match ast.Clauses with
        | [ ForClause(VariableName "d", RootElements(ElementType "Department", _), _)
            LetClause(VariableName "floor",
                      Binary(BinaryOperator.Add, Variable(VariableName "minimum", _), Literal(IntegerValue 1L, _), _),
                      letSpan)
            ForClause(VariableName "s", Step(VariableName "d", Axis.Descendants, Some "Student", sourceSpan), clauseSpan) ] ->
            assertRange 5 1 27 letSpan
            assertRange 6 11 37 sourceSpan
            assertRange 6 1 37 clauseSpan
        | other -> failwithf "Unexpected clauses: %A" other

        match ast.Where with
        | Some(Binary(BinaryOperator.Equal,
                      Property(_, PropertyName "Course", _),
                      Variable(VariableName "course", _),
                      span)) -> assertRange 7 7 26 span
        | other -> failwithf "Unexpected predicate: %A" other

        match ast.OrderBy with
        | [ {
                Expression = Property(_, PropertyName "Rating", _)
                Descending = true
                Span = ratingSpan
            }
            {
                Expression = Property(_, PropertyName "Name", _)
                Descending = false
                Span = nameSpan
            }
            {
                Expression = Property(_, PropertyName "Id", _)
                Descending = false
                Span = idSpan
            } ] ->
            assertRange 8 10 30 ratingSpan
            assertRange 8 32 49 nameSpan
            assertRange 8 51 56 idSpan
        | other -> failwithf "Unexpected sort keys: %A" other

        match ast.Return with
        | ObjectProjection [ PropertyName "name", Property(_, PropertyName "Name", _)
                             PropertyName "extra",
                             ObjectLiteral([ PropertyName "score", Property(_, PropertyName "Rating", _) ], nestedSpan) ],
          projectionSpan ->
            assertRange 9 32 53 nestedSpan
            assertRange 9 1 56 projectionSpan
        | other -> failwithf "Unexpected projection: %A" other

        match ast.Limit, ast.Offset with
        | Some(5, limitSpan), Some(2, offsetSpan) ->
            assertRange 10 1 8 limitSpan
            assertRange 10 9 17 offsetSpan
        | other -> failwithf "Unexpected pagination: %A" other

        Assert.Equal({ Line = 2; Column = 1 }, ast.Span.Start)
        Assert.Equal({ Line = 10; Column = 17 }, ast.Span.End)
        let start = query.IndexOf("declare", System.StringComparison.Ordinal)
        let finish = query.IndexOf(" (: trailing", System.StringComparison.Ordinal)
        Assert.Equal(finish - start, ast.Span.Length)

    [<Theory>]
    [<InlineData("neighbors($s, 'ENROLLED_IN', out)", "Outgoing", "ENROLLED_IN")>]
    [<InlineData("neighbors($s, in)", "Incoming", null)>]
    [<InlineData("neighbors($s, 'ENROLLED_IN', any)", "AnyDirection", "ENROLLED_IN")>]
    [<InlineData("children($s)", "Children", null)>]
    [<InlineData("children($s, 'Student')", "Children", "Student")>]
    [<InlineData("descendants($s)", "Descendants", null)>]
    [<InlineData("descendants($s, 'Student')", "Descendants", "Student")>]
    let ``Parses navigation arguments and spans`` (source: string, direction: string, name: string | null) =
        let query = $"for $s in elements('Student')\nfor $t in {source}\nreturn $t.Id"
        let ast = expectAst query

        match ast.Clauses with
        | [ ForClause(_, RootElements _, _); ForClause(VariableName "t", Step(VariableName "s", axis, filter, span), _) ] ->
            Assert.Equal(direction, string axis)
            Assert.Equal(Option.ofObj name, filter)
            assertRange 2 11 (11 + source.Length) span
        | other -> failwithf "Unexpected navigation: %A" other

    [<Fact>]
    let ``Later for clauses also accept elements`` () =
        let ast =
            expectAst "for $s in elements('Student') for $d in elements('Discipline') return $d.Id"

        match ast.Clauses with
        | [ ForClause(VariableName "s", RootElements(ElementType "Student", _), _)
            ForClause(VariableName "d", RootElements(ElementType "Discipline", _), _) ] -> ()
        | other -> failwithf "Unexpected clauses: %A" other

    [<Fact>]
    let ``Expressions obey precedence through boolean numeric and member operators`` () =
        let query =
            "for $s in elements('Student')\nreturn not $x = $y and -$s.Score + 2 * 3 div 4 mod 2 >= 1 or false"

        let ast = expectAst query

        match fst ast.Return with
        | ValueProjection(Binary(BinaryOperator.Or,
                                 Binary(BinaryOperator.And,
                                        Unary(UnaryOperator.Not,
                                              Binary(BinaryOperator.Equal,
                                                     Variable(VariableName "x", _),
                                                     Variable(VariableName "y", _),
                                                     _),
                                              notSpan),
                                        comparison,
                                        _),
                                 Literal(BooleanValue false, _),
                                 span)) ->
            assertRange 2 8 19 notSpan
            assertRange 2 8 67 span

            match comparison with
            | Binary(BinaryOperator.GreaterOrEqual,
                     Binary(BinaryOperator.Add,
                            Unary(UnaryOperator.Negate,
                                  Property(Variable(VariableName "s", _), PropertyName "Score", _),
                                  _),
                            right,
                            _),
                     Literal(IntegerValue 1L, _),
                     _) ->
                match right with
                | Binary(BinaryOperator.Modulo,
                         Binary(BinaryOperator.Divide,
                                Binary(BinaryOperator.Multiply,
                                       Literal(IntegerValue 2L, _),
                                       Literal(IntegerValue 3L, _),
                                       _),
                                Literal(IntegerValue 4L, _),
                                _),
                         Literal(IntegerValue 2L, _),
                         _) -> ()
                | other -> failwithf "Unexpected multiplicative grouping: %A" other
            | other -> failwithf "Unexpected arithmetic grouping: %A" other
        | other -> failwithf "Unexpected boolean grouping: %A" other

    [<Fact>]
    let ``Function calls can be scalar aggregate projections and appear in expressions`` () =
        let ast =
            expectAst "for $s in elements('Student')\nreturn count($s) + custom() - sum($s.Rating)"

        match fst ast.Return with
        | ValueProjection(Binary(BinaryOperator.Subtract,
                                 Binary(BinaryOperator.Add,
                                        FunctionCall(FunctionName "count",
                                                     [ Variable(VariableName "s", _) ],
                                                     functionSpan),
                                        FunctionCall(FunctionName "custom", [], _),
                                        _),
                                 FunctionCall(FunctionName "sum", [ Property(_, PropertyName "Rating", _) ], _),
                                 _)) -> assertRange 2 8 17 functionSpan
        | other -> failwithf "Unexpected projection: %A" other

    [<Theory>]
    [<InlineData("group by $s.Course\nreturn 1", 1, 6)>]
    [<InlineData("return if ($s.Course = 2) then 1 else 2", 8, 10)>]
    [<InlineData("return some $x in $s satisfies true", 8, 12)>]
    [<InlineData("return every $x in $s satisfies true", 8, 13)>]
    [<InlineData("return $s.Course cast as xs:integer", 18, 22)>]
    [<InlineData("return $s.Course instance of xs:integer", 18, 26)>]
    [<InlineData("return typeswitch ($s.Course) default return 1", 8, 18)>]
    [<InlineData("return 1 eq 2", 10, 12)>]
    [<InlineData("return 1 ne 2", 10, 12)>]
    [<InlineData("return 1 lt 2", 10, 12)>]
    [<InlineData("return 1 le 2", 10, 12)>]
    [<InlineData("return 1 gt 2", 10, 12)>]
    [<InlineData("return 1 ge 2", 10, 12)>]
    [<InlineData("return 1 to 5", 10, 12)>]
    [<InlineData("return @attr", 8, 9)>]
    [<InlineData("return $s/@attr", 10, 11)>]
    [<InlineData("return $s[1]", 10, 11)>]
    [<InlineData("return child::item", 8, 13)>]
    [<InlineData("return section/title", 8, 15)>]
    [<InlineData("return <node/>", 8, 9)>]
    [<InlineData("return <return/>", 8, 9)>]
    [<InlineData("return element foo { 'text' }", 8, 15)>]
    [<InlineData("return attribute ns:return { 'value' }", 8, 17)>]
    [<InlineData("return processing-instruction target { 'value' }", 8, 18)>]
    [<InlineData("return (for $x in elements('Student') return $x.Id)", 9, 12)>]
    [<InlineData("for $p at $index in children($s) return 1", 8, 10)>]
    [<InlineData("for $p as xs:string in children($s) return 1", 8, 10)>]
    [<InlineData("for $p, $q in children($s) return 1", 7, 8)>]
    [<InlineData("for $p in children($s), $q in children($s) return 1", 23, 24)>]
    [<InlineData("for $p in $s/item return 1", 11, 13)>]
    let ``Reports unsupported constructs at the starting token`` (body, startColumn, endColumn) =
        let diagnostic = expectSingleError ("for $s in elements('Student')\r\n" + body)

        Assert.Equal(DiagnosticCodes.MQ202, diagnostic.Code)
        Assert.Contains("не поддерживается", diagnostic.Message)
        assertRange 2 startColumn endColumn (Option.get diagnostic.Span)

    [<Theory>]
    [<InlineData("import module namespace m = 'module';", 7)>]
    [<InlineData("declare function custom() { 1 };", 8)>]
    [<InlineData("module namespace m = 'module';", 7)>]
    [<InlineData("update insert $s into $d", 7)>]
    [<InlineData("insert node <node/> into $d", 7)>]
    [<InlineData("MATCH (n)-[:LINK]->(m) RETURN m", 6)>]
    [<InlineData("SELECT ?s WHERE { ?s ?p ?o }", 7)>]
    [<InlineData("element foo { 'text' }", 8)>]
    let ``Reports unsupported query forms before a FLWOR`` (query, endColumn) =
        let diagnostic = expectSingleError query
        Assert.Equal(DiagnosticCodes.MQ202, diagnostic.Code)
        assertRange 1 1 endColumn (Option.get diagnostic.Span)

    [<Fact>]
    let ``Unsupported words remain identifiers inside properties variables fields and calls`` () =
        let ast =
            expectAst (
                "for $eq in elements('Student') (: group by :) return { group: $eq.eq, at: as('update'), "
                + "conditional: if(1), variant: typeswitch(2), changes: update(3), if: 'if then else @attr' }"
            )

        match fst ast.Return with
        | ObjectProjection [ PropertyName "group", Property(Variable(VariableName "eq", _), PropertyName "eq", _)
                             PropertyName "at", FunctionCall(FunctionName "as", [ Literal(StringValue "update", _) ], _)
                             PropertyName "conditional",
                             FunctionCall(FunctionName "if", [ Literal(IntegerValue 1L, _) ], _)
                             PropertyName "variant",
                             FunctionCall(FunctionName "typeswitch", [ Literal(IntegerValue 2L, _) ], _)
                             PropertyName "changes",
                             FunctionCall(FunctionName "update", [ Literal(IntegerValue 3L, _) ], _)
                             PropertyName "if", Literal(StringValue "if then else @attr", _) ] -> ()
        | other -> failwithf "Unexpected projection: %A" other

    [<Theory>]
    [<InlineData("limit 2147483648", 7, 17)>]
    [<InlineData("limit 1.0", 7, 10)>]
    [<InlineData("limit 99999999999999999999999", 7, 30)>]
    [<InlineData("offset -2147483649", 8, 19)>]
    [<InlineData("offset -1.5", 8, 12)>]
    [<InlineData("offset 99999999999999999999999999999999.1", 8, 42)>]
    let ``Reports MQ308 for decimal and overflowing pagination with exact range`` (pagination, startColumn, endColumn) =
        let diagnostic =
            expectSingleError ("for $s in elements('Student')\nreturn 1\n" + pagination)

        Assert.Equal(DiagnosticCodes.MQ308, diagnostic.Code)
        assertRange 3 startColumn endColumn (Option.get diagnostic.Span)

    [<Fact>]
    let ``Preserves signed pagination boundaries for semantic validation`` () =
        let ast =
            expectAst "for $s in elements('Student')\nreturn 1\nlimit 2147483647 offset -2147483648"

        match ast.Limit, ast.Offset with
        | Some(2147483647, limitSpan), Some(-2147483648, offsetSpan) ->
            assertRange 3 1 17 limitSpan
            assertRange 3 18 36 offsetSpan
        | other -> failwithf "Unexpected pagination: %A" other

        let offsetOnly = expectAst "for $s in elements('Student') return 1 offset -1"
        Assert.Equal(None, offsetOnly.Limit)
        Assert.Equal(Some -1, Option.map fst offsetOnly.Offset)

    [<Theory>]
    [<InlineData("limit", "MQ201", 6, 6)>]
    [<InlineData("limit -", "MQ201", 8, 8)>]
    [<InlineData("offset 'one'", "MQ200", 8, 13)>]
    [<InlineData("offset 1 limit 2", "MQ200", 10, 15)>]
    let ``Rejects missing nonnumeric or out of order pagination`` (pagination, code, startColumn, endColumn) =
        let diagnostic =
            expectSingleError ("for $s in elements('Student')\nreturn 1\n" + pagination)

        Assert.Equal(DiagnosticCode code, diagnostic.Code)
        assertRange 3 startColumn endColumn (Option.get diagnostic.Span)

    [<Fact>]
    let ``Overflowing expression literal retains MQ103`` () =
        let diagnostic =
            expectSingleError "for $s in elements('Student')\nreturn 9223372036854775808"

        Assert.Equal(DiagnosticCodes.MQ103, diagnostic.Code)
        assertRange 2 8 27 (Option.get diagnostic.Span)

    [<Fact>]
    let ``Rejects a navigation source in the first for`` () =
        let diagnostic = expectSingleError "for $s in children($d) return 1"
        Assert.Equal(DiagnosticCodes.MQ200, diagnostic.Code)
        assertRange 1 11 19 (Option.get diagnostic.Span)

    [<Fact>]
    let ``Deeply nested parentheses do not exhaust the process stack`` () =
        let depth = 9800

        let query =
            $"for $s in elements('Student') return {System.String('(', depth)}1{System.String(')', depth)}"

        match Parser.parse query with
        | Ok parsed ->
            match fst parsed.Return with
            | ValueProjection(Literal(IntegerValue 1L, _)) -> ()
            | other -> failwithf "Unexpected projection: %A" other
        | Error [ diagnostic ] -> Assert.Equal(DiagnosticCodes.MQ203, diagnostic.Code)
        | Error other -> failwithf "Unexpected diagnostics: %A" other
