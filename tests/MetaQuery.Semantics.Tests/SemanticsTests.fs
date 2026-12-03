namespace MetaQuery.Semantics.Tests

open MetaQuery.Core
open MetaQuery.Semantics
open Xunit

module SemanticsTests =
    let private span line startColumn endColumn =
        {
            Start = { Line = line; Column = startColumn }
            End = { Line = line; Column = endColumn }
            Length = endColumn - startColumn
        }

    let private student = VariableName "s"
    let private studentType = ElementType "Student"

    let private firstClause =
        ForClause(student, RootElements(studentType, span 1 11 30), span 1 1 30)

    let private courseFilter variable =
        let course =
            Property(Variable(variable, span 2 7 9), PropertyName "Course", span 2 7 16)

        Binary(BinaryOperator.Equal, course, Literal(IntegerValue 2L, span 2 19 20), span 2 7 20)

    let private projection =
        ObjectProjection
            [
                PropertyName "id", Property(Variable(student, span 3 14 16), PropertyName "Id", span 3 14 19)
                PropertyName "name", Property(Variable(student, span 3 27 29), PropertyName "Name", span 3 27 34)
            ]

    let private studentsCourse =
        {
            Prolog = []
            Clauses = [ firstClause ]
            Where = Some(courseFilter student)
            OrderBy = []
            Return = projection, span 3 8 36
            Limit = None
            Offset = None
            Span =
                {
                    Start = { Line = 1; Column = 1 }
                    End = { Line = 3; Column = 36 }
                    Length = 85
                }
        }

    let private validate query =
        match SemanticValidator.validate query with
        | Ok validated -> validated
        | Error diagnostics -> failwithf "Expected a validated query, got %A" diagnostics

    let private expectDiagnostic expectedCode expectedSpan query =
        match SemanticValidator.validate query with
        | Ok query -> Assert.Fail(sprintf "Expected a diagnostic, got %A" query)
        | Error diagnostics ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal<DiagnosticCode>(expectedCode, diagnostic.Code)
            Assert.Equal<DiagnosticSeverity>(DiagnosticSeverity.Error, diagnostic.Severity)
            Assert.Equal<SourceSpan option>(Some expectedSpan, diagnostic.Span)

    [<Fact>]
    let StudentsCourse_ValidatesAndPlansSourceFilterAndProject () =
        let validated = validate studentsCourse

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Filter(courseFilter student)
                PlanOperator.Project projection
            ]

        Assert.Equal<QueryAst>(studentsCourse, validated.Ast)

        Assert.Equal<Map<VariableName, VariableKind>>(
            Map.ofList [ student, VariableKind.ElementVar ],
            validated.VariableKinds
        )

        Assert.False validated.IsAggregate
        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)

    [<Fact>]
    let WithoutWhere_PlanHasNoFilter () =
        let validated = validate { studentsCourse with Where = None }

        let expected =
            [ PlanOperator.Source(student, studentType); PlanOperator.Project projection ]

        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)

    [<Fact>]
    let UnknownVariable_ReportsSpanOfVariableOnly () =
        let query =
            { studentsCourse with
                Where = Some(courseFilter (VariableName "c"))
            }

        expectDiagnostic DiagnosticCodes.MQ300 (span 2 7 9) query

    [<Fact>]
    let UnknownVariable_IsFoundInNestedProjection () =
        let missing = span 3 22 24
        let reference = Variable(VariableName "c", missing)
        let nested = ObjectLiteral([ PropertyName "id", reference ], span 3 16 26)
        let output = ObjectProjection [ PropertyName "item", nested ]

        let query =
            { studentsCourse with
                Return = output, span 3 8 28
            }

        expectDiagnostic DiagnosticCodes.MQ300 missing query

    [<Fact>]
    let DuplicateForBinding_ReportsSecondDeclaration () =
        let secondSpan = span 2 1 33

        let second =
            ForClause(student, RootElements(ElementType "Discipline", span 2 11 33), secondSpan)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; second ]
            }

        expectDiagnostic DiagnosticCodes.MQ301 secondSpan query

    [<Fact>]
    let LetBinding_IsNotInScopeInItsOwnExpression () =
        let name = VariableName "n"
        let reference = span 2 11 13
        let second = LetClause(name, Variable(name, reference), span 2 1 13)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; second ]
            }

        expectDiagnostic DiagnosticCodes.MQ300 reference query

    [<Fact>]
    let RootNavigation_ReportsInvalidFirstSource () =
        let sourceSpan = span 1 11 23
        let source = Step(VariableName "x", Axis.Children, None, sourceSpan)

        let query =
            { studentsCourse with
                Clauses = [ ForClause(student, source, span 1 1 23) ]
            }

        expectDiagnostic DiagnosticCodes.MQ200 sourceSpan query

    [<Fact>]
    let EmptyClauses_ReportsMissingRootSource () =
        let query = { studentsCourse with Clauses = [] }
        expectDiagnostic DiagnosticCodes.MQ200 query.Span query

    [<Fact>]
    let OrderBy_IsRejectedByStageOneValidation () =
        let sort =
            {
                Expression = Literal(IntegerValue 1L, span 3 10 11)
                Descending = false
                Span = span 3 10 11
            }

        let query =
            { studentsCourse with
                OrderBy = [ sort ]
            }

        match SemanticValidator.validate query with
        | Ok validated -> Assert.Fail(sprintf "Expected an unsupported-clause diagnostic, got %A" validated)
        | Error diagnostics -> Assert.Equal<DiagnosticCode>(DiagnosticCodes.MQ202, (Assert.Single diagnostics).Code)

    [<Fact>]
    let AggregateCall_IsRejectedByStageOneValidation () =
        let callSpan = span 3 17 26

        let call =
            FunctionCall(FunctionName "count", [ Variable(student, span 3 23 25) ], callSpan)

        let output = ObjectProjection [ PropertyName "total", call ]

        let query =
            { studentsCourse with
                Return = output, span 3 8 28
            }

        expectDiagnostic DiagnosticCodes.MQ202 callSpan query

    [<Fact>]
    let ArithmeticInsideEquality_IsRejectedAtTheArithmeticExpression () =
        let arithmeticSpan = span 2 7 12
        let one = Literal(IntegerValue 1L, span 2 7 8)
        let two = Literal(IntegerValue 2L, span 2 11 12)
        let arithmetic = Binary(BinaryOperator.Add, one, two, arithmeticSpan)
        let expected = Literal(IntegerValue 3L, span 2 15 16)
        let predicate = Binary(BinaryOperator.Equal, arithmetic, expected, span 2 7 16)

        let query =
            { studentsCourse with
                Where = Some predicate
            }

        expectDiagnostic DiagnosticCodes.MQ202 arithmeticSpan query
